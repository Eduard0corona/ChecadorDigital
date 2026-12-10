using System.Diagnostics.Metrics;
using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// The daily cleanup of the exports whose files expired (05 §9.2 "Limpiezas": "exportaciones vencidas"; 05 §11.4: the file is kept 7 days; BLK-F1-029 part
/// 29i-3): for each completed export of its tenant whose <c>ExpiresAtUtc</c> passed, it deletes its files from the container <c>exports</c>
/// (<see cref="IExportBlobStore"/>) and then expires it (<see cref="ExpireExportCommand"/>), each export on its own.
/// </summary>
/// <remarks>
/// <para>
/// It runs inside its tenant (<c>TenantJobFilter</c>), so it only sees the exports of that tenant and only deletes under its prefix. The rows of
/// <c>rep.ExportFile</c> stay. A file already gone (the lifecycle policy of the container, or a run that deleted it and could not expire the export) is
/// not an error: the export is expired all the same, and the next run finishes what this one could not.
/// </para>
/// <para>
/// The lifecycle policy of the container deletes, the day after, whatever this cleanup leaves behind (a tenant out of operation, a failed run, the files of
/// a failed generation; infra/main.bicep). Nothing personal is logged: only counts and the type of an exception.
/// </para>
/// </remarks>
/// <param name="context">The context of the module, inside the tenant of the job.</param>
/// <param name="scopes">A scope per export: its deletions and its command.</param>
/// <param name="clock">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ExpiredExportsJob(ReportingDbContext context, IServiceScopeFactory scopes, IClock clock, ILogger<ExpiredExportsJob> logger)
{
    /// <summary>
    /// The most exports one run expires; the rest wait for the next day. The quota of <c>exports</c> (20 requests an hour per tenant) completes at most 480 a
    /// day.
    /// </summary>
    public const int MaxPerRun = 1000;

    private static readonly Counter<long> Expired = JornadaTelemetry.Meter.CreateCounter<long>(
        "exports.expired", description: "Exports whose files the daily cleanup deleted from the container and that it expired (05 §9.2).");

    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <remarks>Retried by Hangfire a few times: an export already expired is skipped, so running it again is harmless.</remarks>
    [AutomaticRetry(Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete, ExceptOn = [typeof(JobWithoutTenantException)])]
    public Task RunAsync(TenantId tenant, CancellationToken cancellationToken) => ExpireAsync(cancellationToken);

    /// <summary>Deletes the files of each completed export of the tenant whose files expired, and expires it.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>How many exports it expired.</returns>
    internal async Task<int> ExpireAsync(CancellationToken cancellationToken)
    {
        var now = ExportGenerations.Utc(clock.GetCurrentInstant());
        var completed = nameof(ExportJobStatus.Completed);
        var due = await context.ExportJobs.AsNoTracking()
            .Where(job => job.Status == completed && job.ExpiresAtUtc <= now)
            .OrderBy(static job => job.ExpiresAtUtc)
            .ThenBy(static job => job.Id)
            .Select(static job => job.Id)
            .Take(MaxPerRun)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var expired = 0;
        foreach (var export in due)
        {
            if (await ExpireAsync(export, cancellationToken).ConfigureAwait(false))
            {
                expired++;
            }
        }

        Expired.Add(expired);
        LogExpired(logger, expired, due.Count);
        return expired;
    }

    private async Task<bool> ExpireAsync(Guid export, CancellationToken cancellationToken)
    {
        var paths = await context.ExportFiles.AsNoTracking()
            .Where(file => file.ExportJobId == export)
            .Select(static file => file.BlobPath)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var store = scope.ServiceProvider.GetRequiredService<IExportBlobStore>();
            foreach (var path in paths)
            {
                await store.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
            }

            var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new ExpireExportCommand(export), cancellationToken).ConfigureAwait(false);
            return result.IsSuccess;
        }
    }

    [LoggerMessage(EventId = 2907, Level = LogLevel.Information, Message = "The cleanup of the exports expired {Expired} of the {Due} whose files expired.")]
    private static partial void LogExpired(ILogger logger, int expired, int due);
}

/// <summary>
/// The recurring job behind <see cref="ExpiredExportsJob"/> (05 §9.2: daily, queue <c>maintenance</c>): it enqueues one of them for each tenant in operation
/// (<see cref="ITenantDirectory.ListOperatingAsync"/>), with its tenant as the argument. It has no tenant of its own (<see cref="PlatformJobAttribute"/>)
/// and only reads identifiers of tenants.
/// </summary>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class ExpiredExportsFanOut(ITenantDirectory tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues an <see cref="ExpiredExportsJob"/> for each tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    /// <remarks>Retried by Hangfire a few times: enqueuing the job of a tenant twice only finds nothing the second time.</remarks>
    [AutomaticRetry(Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListOperatingAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<ExpiredExportsJob>(JornadaQueues.Maintenance, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}

/// <summary>
/// Registers <see cref="ExpiredExportsFanOut"/> as a recurring job of the worker when it starts (05 §9.2: daily, queue <c>maintenance</c>), at 03:41 in
/// Mexico City. Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ExpiredExportsSchedule(IRecurringJobManager jobs, ILogger<ExpiredExportsSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "expired-exports";

    /// <summary>Every day at 03:41.</summary>
    public const string Cron = "41 3 * * *";

    /// <summary>The zone of <see cref="Cron"/>.</summary>
    public const string TimeZone = "America/Mexico_City";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<ExpiredExportsFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Maintenance);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts, and the next start registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        EventId = 2908,
        Level = LogLevel.Error,
        Message = "The recurring cleanup of the exports could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
