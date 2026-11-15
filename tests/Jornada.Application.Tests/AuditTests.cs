using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Shouldly;

namespace Jornada.Application.Tests;

public class AuditTests
{
    private const string Curp = "GAPA800101HDFRRN09";
    private const string Email = "ana.garcia@example.com";

    private sealed record AuditedCommand(string Curp, string Email) : ICommand<string>;

    private sealed record AuditedFailingCommand(string Curp, string Email) : ICommand<string>;

    private sealed record AuditedRejectedCommand(string Curp, string Email) : ICommand<string>;

    private sealed record AuditedThrowingCommand(string Curp, string Email) : ICommand<string>;

    private sealed record AuditedQuery(string Curp) : IQuery<string>;

    private sealed record LoggedCommand(string Curp, string Email) : ICommand<string>;

    private sealed record LoggedFailingCommand(string Curp, string Email) : ICommand<string>;

    private sealed record SinkFailureCommand(string Curp) : ICommand<string>;

    private sealed record CancelledAfterCommitCommand : ICommand<string>;

    [Fact]
    public async Task A_successful_command_is_audited_with_its_type_and_no_error_code()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<AuditedCommand, string>((_, _) => Task.FromResult<Result<string>>("ok")));

        await harness.Dispatcher.Send(new AuditedCommand(Curp, Email), TestContext.Current.CancellationToken);

        var entry = harness.Audit.Entries.ShouldHaveSingleItem();
        entry.CommandType.ShouldBe(typeof(AuditedCommand).FullName);
        entry.Succeeded.ShouldBeTrue();
        entry.ErrorCode.ShouldBeNull();
    }

    [Fact]
    public async Task A_failed_command_is_audited_with_the_stable_error_code_and_not_the_message()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<AuditedFailingCommand, string>((_, _) =>
                Task.FromResult<Result<string>>(Error.Conflict("AuditConflict", "El trabajador ana.garcia@example.com ya existe."))));

        await harness.Dispatcher.Send(new AuditedFailingCommand(Curp, Email), TestContext.Current.CancellationToken);

        var entry = harness.Audit.Entries.ShouldHaveSingleItem();
        entry.Succeeded.ShouldBeFalse();
        entry.ErrorCode.ShouldBe("AuditConflict");
        entry.ToString().ShouldNotContain("ya existe");
    }

    [Fact]
    public async Task A_rejected_command_is_audited_as_a_validation_failure()
    {
        using var harness = Harness.Create((services, _) => services
            .AddValidator<AuditedRejectedCommand>(_ => [Error.InvalidField("curp", "CurpInvalid", "La CURP no es válida.")])
            .AddCommandHandler<AuditedRejectedCommand, string>((_, _) => Task.FromResult<Result<string>>("unreachable")));

        await harness.Dispatcher.Send(new AuditedRejectedCommand(Curp, Email), TestContext.Current.CancellationToken);

        var entry = harness.Audit.Entries.ShouldHaveSingleItem();
        entry.Succeeded.ShouldBeFalse();
        entry.ErrorCode.ShouldBe(ErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task The_audit_entry_never_contains_the_content_of_the_command()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<AuditedCommand, string>((_, _) => Task.FromResult<Result<string>>("ok")));

        await harness.Dispatcher.Send(new AuditedCommand(Curp, Email), TestContext.Current.CancellationToken);

        var entry = harness.Audit.Entries.ShouldHaveSingleItem();
        entry.ToString().ShouldNotContain(Curp);
        entry.ToString().ShouldNotContain(Email);

        // The entry carries the type and the outcome, nothing else: a new property would be a new way to leak content.
        typeof(AuditEntry).GetProperties().Select(p => p.Name).Order().ShouldBe(["CommandType", "ErrorCode", "Succeeded"]);
    }

    [Fact]
    public async Task Queries_are_not_audited()
    {
        using var harness = Harness.Create((services, _) => services
            .AddQueryHandler<AuditedQuery, string>((_, _) => Task.FromResult<Result<string>>("rows")));

        await harness.Dispatcher.Query(new AuditedQuery(Curp), TestContext.Current.CancellationToken);

        harness.Audit.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_command_that_throws_is_not_audited_and_the_exception_propagates()
    {
        using var harness = Harness.Create((services, _) => services
            .AddCommandHandler<AuditedThrowingCommand, string>((_, _) => throw new InvalidOperationException("boom")));

        await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Send(new AuditedThrowingCommand(Curp, Email), TestContext.Current.CancellationToken));

        harness.Audit.Entries.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_default_sink_logs_only_the_command_type_and_the_outcome()
    {
        using var harness = Harness.Create(
            (services, _) =>
            {
                services.AddLogging(builder => builder.AddFakeLogging());
                services.AddCommandHandler<LoggedCommand, string>((_, _) => Task.FromResult<Result<string>>("ok"));
            },
            recordingAudit: false);

        await harness.Dispatcher.Send(new LoggedCommand(Curp, Email), TestContext.Current.CancellationToken);

        var logs = harness.Services.GetFakeLogCollector().GetSnapshot();
        var record = logs.ShouldHaveSingleItem();
        record.Message.ShouldContain(typeof(LoggedCommand).FullName!);
        record.Message.ShouldContain("succeeded");
        record.Message.ShouldNotContain(Curp);
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    public async Task The_default_sink_logs_the_error_code_of_a_failure_but_never_its_message_or_the_command_content()
    {
        using var harness = Harness.Create(
            (services, _) =>
            {
                services.AddLogging(builder => builder.AddFakeLogging());
                services.AddCommandHandler<LoggedFailingCommand, string>((_, _) =>
                    Task.FromResult<Result<string>>(Error.Conflict("LoggedConflict", "El correo ana.garcia@example.com ya existe.")));
            },
            recordingAudit: false);

        await harness.Dispatcher.Send(new LoggedFailingCommand(Curp, Email), TestContext.Current.CancellationToken);

        var record = harness.Services.GetFakeLogCollector().GetSnapshot().ShouldHaveSingleItem();
        record.Message.ShouldContain("LoggedConflict");
        record.Message.ShouldNotContain("ya existe");
        record.Message.ShouldNotContain(Curp);
        record.Message.ShouldNotContain(Email);
    }

    [Fact]
    public async Task An_exception_thrown_by_the_sink_is_not_swallowed()
    {
        using var harness = Harness.Create(
            (services, _) =>
            {
                services.AddLogging(); // the default sink, still registered underneath, needs ILogger to be constructible
                services.AddSingleton<IAuditSink, ThrowingSink>();
                services.AddCommandHandler<SinkFailureCommand, string>((_, _) => Task.FromResult<Result<string>>("ok"));
            },
            recordingAudit: false);

        await Should.ThrowAsync<InvalidOperationException>(
            () => harness.Dispatcher.Send(new SinkFailureCommand(Curp), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_request_cancelled_right_after_the_commit_still_writes_its_audit_entry()
    {
        // The audit entry is written after the transaction committed. If the caller disconnects (or a timeout fires) at that exact
        // instant, the state has already changed: losing the entry would leave a committed change with no audit trail. The sink
        // behaves like a real persisting one and honors the token it receives, so the old behavior (passing the request token)
        // makes it throw OperationCanceledException and the entry is lost.
        using var cts = new CancellationTokenSource();
        var sink = new CancellationHonoringSink();
        using var harness = Harness.Create(
            (services, _) =>
            {
                services.AddLogging(); // the default sink, still registered underneath, needs ILogger to be constructible
                services.AddScoped<IUnitOfWork>(_ => new CancelAfterCommitUnitOfWork(cts));
                services.AddSingleton<IAuditSink>(sink);
                services.AddCommandHandler<CancelledAfterCommitCommand, string>((_, _) => Task.FromResult<Result<string>>("committed"));
            },
            recordingUnitOfWork: false,
            recordingAudit: false);

        var result = await harness.Dispatcher.Send(new CancelledAfterCommitCommand(), cts.Token);

        cts.IsCancellationRequested.ShouldBeTrue("the test must really cancel the request after the commit");
        result.Value.ShouldBe("committed");
        var entry = sink.Entries.ShouldHaveSingleItem();
        entry.CommandType.ShouldBe(typeof(CancelledAfterCommitCommand).FullName);
        entry.Succeeded.ShouldBeTrue();
        sink.TokenSeen.CanBeCanceled.ShouldBeFalse("the sink must not be given a token that the caller can cancel");
    }

    private sealed class CancelAfterCommitUnitOfWork(CancellationTokenSource request) : IUnitOfWork
    {
        public async Task<Result<T>> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<Result<T>>> action,
            CancellationToken cancellationToken)
        {
            var result = await action(cancellationToken);

            // "Commit" done: from here on the caller goes away.
            await request.CancelAsync();
            return result;
        }
    }

    private sealed class CancellationHonoringSink : IAuditSink
    {
        private readonly List<AuditEntry> _entries = [];

        public IReadOnlyList<AuditEntry> Entries => _entries;

        public CancellationToken TokenSeen { get; private set; }

        public async ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken)
        {
            TokenSeen = cancellationToken;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            _entries.Add(entry);
        }
    }

    private sealed class ThrowingSink : IAuditSink
    {
        public ValueTask RecordAsync(AuditEntry entry, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the sink is down");
    }
}
