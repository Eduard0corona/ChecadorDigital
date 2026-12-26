using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Requests.Approvals;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// Who calls the seed of the default routes in the tenants that exist (BLK-F2-004 part 4h-2b-2; 06 ENT-ApprovalRoute «Rutas iniciales»): every hour, one job
/// per tenant in operation, in the queue <c>maintenance</c>, each with its tenant, so <c>TenantJobFilter</c> runs it inside that tenant.
/// </summary>
public sealed class SeedApprovalRoutesScheduleTests
{
    private static readonly TenantId First = TenantId.From(Guid.Parse("0199e100-0000-7000-8000-0000000000a1"));

    private static readonly TenantId Second = TenantId.From(Guid.Parse("0199e100-0000-7000-8000-0000000000a2"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_fan_out_enqueues_one_seed_per_tenant_in_operation_in_the_queue_maintenance_with_its_tenant()
    {
        var client = new RecordingClient();
        await new SeedApprovalRoutesFanOut(new Tenants(First, Second), client).RunAsync(Token);

        client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name)).Distinct().ShouldBe([
            (typeof(SeedApprovalRoutesJob), nameof(SeedApprovalRoutesJob.RunAsync), JornadaQueues.Maintenance, EnqueuedState.StateName),
        ]);
        client.Created.Select(static created => created.Job.Args[0]).ShouldBe([First, Second]);

        // The fan-out has no tenant of its own; each seed takes exactly one tenant, the one TenantJobFilter opens its scope with, and is never a platform job.
        typeof(SeedApprovalRoutesFanOut).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeTrue();
        typeof(SeedApprovalRoutesJob).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeFalse();
        var run = typeof(SeedApprovalRoutesJob).GetMethod(nameof(SeedApprovalRoutesJob.RunAsync))!;
        run.IsDefined(typeof(PlatformJobAttribute), inherit: true).ShouldBeFalse();
        run.GetParameters().Count(static parameter => parameter.ParameterType == typeof(TenantId)).ShouldBe(1);
    }

    [Fact]
    public async Task The_worker_schedules_the_seed_every_hour_at_minute_23_in_utc_in_the_queue_maintenance()
    {
        var jobs = new RecordingRecurringJobs();
        await new SeedApprovalRoutesSchedule(jobs, NullLogger<SeedApprovalRoutesSchedule>.Instance).StartAsync(Token);

        var (id, job, cron, options) = jobs.Added.ShouldHaveSingleItem();
        (id, job.Type, job.Method.Name, job.Queue, cron, options.TimeZone.Id)
            .ShouldBe((SeedApprovalRoutesSchedule.RecurringJobId, typeof(SeedApprovalRoutesFanOut), nameof(SeedApprovalRoutesFanOut.RunAsync), JornadaQueues.Maintenance,
                "23 * * * *", "Etc/UTC"));
    }

    [Fact]
    public void Only_the_worker_seeds_the_routes()
    {
        var api = new ServiceCollection();
        api.AddRequestsModule();
        api.ShouldNotContain(static service => service.ServiceType == typeof(SeedApprovalRoutesJob) || service.ImplementationType == typeof(SeedApprovalRoutesSchedule));

        var worker = new ServiceCollection();
        worker.AddRequestsModule();
        worker.AddRequestsWorker();
        worker.ShouldContain(static service => service.ServiceType == typeof(SeedApprovalRoutesJob));
        worker.ShouldContain(static service => service.ServiceType == typeof(SeedApprovalRoutesFanOut));
        worker.Where(static service => service.ServiceType == typeof(IHostedService)).Select(static service => service.ImplementationType)
            .ShouldContain(typeof(SeedApprovalRoutesSchedule));
    }

    private sealed class Tenants(params TenantId[] operating) : ITenantDirectory
    {
        public Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TenantId>>(operating);

        public Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The job reads the zone inside its tenant.");

        public Task<IReadOnlyList<TenantId>> ListWithLedgerAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The seed runs for the tenants in operation.");
    }

    private sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new InvalidOperationException("Not used.");
    }

    [Fact]
    public async Task When_the_recurrence_cannot_be_registered_the_worker_still_starts_logs_1913_and_a_later_start_registers_it()
    {
        // Part 4h-2b-3b (PA-F2-004-58): the storage of Hangfire does not answer. The start does not fail, and the error says so with only the type of the
        // exception (never its message); nothing was registered.
        var logger = new RecordingLogger<SeedApprovalRoutesSchedule>();
        var failing = new RecordingRecurringJobs { Failure = new TimeoutException("SQL no responde: un texto que el registro no repite.") };
        await new SeedApprovalRoutesSchedule(failing, logger).StartAsync(Token);

        failing.Added.ShouldBeEmpty();
        var (level, eventId, message, exception) = logger.Entries.ShouldHaveSingleItem();
        (level, eventId.Id).ShouldBe((Microsoft.Extensions.Logging.LogLevel.Error, 1913));
        message.ShouldContain(nameof(TimeoutException));
        message.ShouldNotContain("SQL no responde");
        exception.ShouldBeNull("the exception (its message and its stack) never reaches the log or the telemetry exporter, only its type (D26)");

        // A later start of the worker, with the storage back, registers the same recurring job.
        var jobs = new RecordingRecurringJobs();
        await new SeedApprovalRoutesSchedule(jobs, logger).StartAsync(Token);
        var (id, job, _, _) = jobs.Added.ShouldHaveSingleItem();
        (id, job.Type).ShouldBe(("seed-approval-routes", typeof(SeedApprovalRoutesFanOut)));
        logger.Entries.Count.ShouldBe(1, "a start that registers logs nothing");

        // A start that is cancelled is not swallowed as a failure to register.
        var cancelled = new RecordingRecurringJobs { Failure = new OperationCanceledException() };
        await Should.ThrowAsync<OperationCanceledException>(() => new SeedApprovalRoutesSchedule(cancelled, logger).StartAsync(Token));
    }

    private sealed class RecordingRecurringJobs : IRecurringJobManager
    {
        public List<(string Id, Job Job, string Cron, RecurringJobOptions Options)> Added { get; } = [];

        public Exception? Failure { get; init; }

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Added.Add((recurringJobId, job, cronExpression, options));
        }

        public void Trigger(string recurringJobId) => throw new InvalidOperationException("Not used.");

        public void RemoveIfExists(string recurringJobId) => throw new InvalidOperationException("Not used.");
    }

    private sealed class RecordingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<(Microsoft.Extensions.Logging.LogLevel Level, Microsoft.Extensions.Logging.EventId EventId, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, eventId, formatter(state, exception), exception));
    }
}
