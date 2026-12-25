using System.Diagnostics.Metrics;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// The adjudication of an abandoned upload that decides nothing (MINOR 5055889464 of PR #533; BLK-F1-009 part 9f-2b): a lock of the tenant that did not
/// come in time is a failure of <see cref="AbortImportUploadCommand"/>, so the abandonment ends as <see cref="ImportCleanupOutcome.AdjudicationUncertain"/>,
/// with its metric and its warning, and never as "nothing pending"; while a reservation that is truly not this request's stays
/// <see cref="ImportCleanupOutcome.NotAdjudicated"/>, without a warning.
/// </summary>
public sealed class ImportUploadCleanupTests
{
    [Fact]
    public async Task RF_ADM_007_an_adjudication_whose_lock_did_not_come_is_uncertain_with_its_metric_and_warning_and_touches_nothing()
    {
        using var metrics = new CleanupMetrics();
        var logs = new Logs();
        var store = new UntouchedStore();
        var cleanup = Cleanup(Result.Failure<bool>(ImportUploadRules.Lost()), logs);

        var outcome = await cleanup.AbandonAsync(store, Guid.NewGuid(), "irrelevant", upload: null, key: Guid.NewGuid(), keyStartedAtUtc: default);

        outcome.ShouldBe(ImportCleanupOutcome.AdjudicationUncertain);
        metrics.Statuses.ShouldBe(["adjudication_uncertain"]);
        logs.Warnings.ShouldHaveSingleItem().ShouldContain("AdjudicationUncertain");
        store.Calls.ShouldBe(0, "nothing destructive after an adjudication that decided nothing");
    }

    [Fact]
    public async Task RF_ADM_007_a_reservation_that_is_not_this_requests_is_not_adjudicated_without_a_warning()
    {
        using var metrics = new CleanupMetrics();
        var logs = new Logs();
        var store = new UntouchedStore();

        var outcome = await Cleanup(Result.Success(false), logs).AbandonAsync(store, Guid.NewGuid(), "irrelevant", upload: null, key: null, keyStartedAtUtc: default);

        outcome.ShouldBe(ImportCleanupOutcome.NotAdjudicated);
        metrics.Statuses.ShouldBe(["not_adjudicated"]);
        logs.Warnings.ShouldBeEmpty();
        store.Calls.ShouldBe(0);
    }

    private static ImportUploadCleanup Cleanup(Result<bool> adjudication, Logs logs)
    {
        var services = new ServiceCollection();
        services.AddScoped<IDispatcher>(_ => new AnsweringDispatcher(adjudication));
        var provider = services.BuildServiceProvider();
        return new ImportUploadCleanup(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, logs);
    }

    private sealed class AnsweringDispatcher(Result<bool> adjudication) : IDispatcher
    {
        public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken) =>
            command is AbortImportUploadCommand
                ? Task.FromResult((Result<TResult>)(object)adjudication)
                : throw new InvalidOperationException("Only the adjudication runs when it decides nothing.");

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No query.");
    }

    private sealed class UntouchedStore : IImportBlobStore
    {
        public int Calls { get; private set; }

        public string NewPath() => throw new InvalidOperationException();

        public IImportBlobUpload Start(string path) => throw new InvalidOperationException();

        public Task<byte[]?> ReadAsync(string path, long maxBytes, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<byte[]?>(null);
        }

        public Task DeleteAsync(string path, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class Logs : ILogger<ImportUploadCleanup>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }

    // The statuses of imports.upload_cleanup recorded while the test runs (the meter is static; xunit runs the tests of a class one at a time).
    private sealed class CleanupMetrics : IDisposable
    {
        private readonly MeterListener _listener = new();

        public CleanupMetrics()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == JornadaTelemetry.MeterName && instrument.Name == "imports.upload_cleanup")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<long>((_, _, tags, _) =>
            {
                foreach (var tag in tags)
                {
                    if (tag.Key == JornadaTelemetry.Tags.Status)
                    {
                        lock (Statuses)
                        {
                            Statuses.Add((string)tag.Value!);
                        }
                    }
                }
            });
            _listener.Start();
        }

        public List<string> Statuses { get; } = [];

        public void Dispose() => _listener.Dispose();
    }
}
