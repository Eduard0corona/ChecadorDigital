using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Organization.Importing;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Importing;

/// <summary>
/// Who runs the maintenance of the imports (05 §9.2 <c>ImportMaintenanceJob</c>: "horario, por tenant", queue <c>maintenance</c>; BLK-F1-009 part 9f-2c-1):
/// every hour, one job per tenant in operation, each with its tenant, so <c>TenantJobFilter</c> runs it inside that tenant; only the worker; a run that fails
/// is logged with its code or the type of its exception and never thrown.
/// </summary>
public sealed class ImportMaintenanceScheduleTests
{
    private static readonly TenantId First = TenantId.From(Guid.Parse("0199e200-0000-7000-8000-0000000000a1"));

    private static readonly TenantId Second = TenantId.From(Guid.Parse("0199e200-0000-7000-8000-0000000000a2"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_fan_out_enqueues_one_maintenance_per_tenant_in_operation_in_the_queue_maintenance_with_its_tenant()
    {
        var client = new RecordingClient();
        await new ImportMaintenanceFanOut(new Tenants(First, Second), client).RunAsync(Token);

        client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name)).Distinct().ShouldBe([
            (typeof(ImportMaintenanceJob), nameof(ImportMaintenanceJob.RunAsync), JornadaQueues.Maintenance, EnqueuedState.StateName),
        ]);
        client.Created.Select(static created => created.Job.Args[0]).ShouldBe([First, Second]);

        typeof(ImportMaintenanceFanOut).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeTrue();
        typeof(ImportMaintenanceJob).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeFalse();
        var run = typeof(ImportMaintenanceJob).GetMethod(nameof(ImportMaintenanceJob.RunAsync))!;
        run.GetParameters().Count(static parameter => parameter.ParameterType == typeof(TenantId)).ShouldBe(1);
    }

    [Fact]
    public async Task The_worker_schedules_the_maintenance_every_hour_at_minute_20_in_utc_in_the_queue_maintenance()
    {
        var jobs = new RecordingRecurringJobs();
        await new ImportMaintenanceSchedule(jobs, NullLogger<ImportMaintenanceSchedule>.Instance).StartAsync(Token);

        var (id, job, cron, options) = jobs.Added.ShouldHaveSingleItem();
        (id, job.Type, job.Method.Name, job.Queue, cron, options.TimeZone.Id)
            .ShouldBe(("import-maintenance", typeof(ImportMaintenanceFanOut), nameof(ImportMaintenanceFanOut.RunAsync), JornadaQueues.Maintenance, "20 * * * *", "Etc/UTC"));
    }

    [Fact]
    public async Task When_the_recurrence_cannot_be_registered_the_worker_still_starts_and_logs_3921_with_only_the_type_of_the_exception()
    {
        var logger = new RecordingLogger<ImportMaintenanceSchedule>();
        var failing = new RecordingRecurringJobs { Failure = new TimeoutException("SQL no responde: un texto que el registro no repite.") };
        await new ImportMaintenanceSchedule(failing, logger).StartAsync(Token);

        failing.Added.ShouldBeEmpty();
        var (level, eventId, message, exception) = logger.Entries.ShouldHaveSingleItem();
        (level, eventId.Id).ShouldBe((LogLevel.Error, 3921));
        message.ShouldContain(nameof(TimeoutException));
        message.ShouldNotContain("SQL no responde");
        exception.ShouldBeNull();

        var cancelled = new RecordingRecurringJobs { Failure = new OperationCanceledException() };
        await Should.ThrowAsync<OperationCanceledException>(() => new ImportMaintenanceSchedule(cancelled, logger).StartAsync(Token));
    }

    [Fact]
    public void Only_the_worker_maintains_the_imports()
    {
        var api = new ServiceCollection();
        api.AddOrganizationModule();
        api.ShouldNotContain(static service => service.ServiceType == typeof(ImportMaintenanceJob) || service.ImplementationType == typeof(ImportMaintenanceSchedule));

        var worker = new ServiceCollection();
        worker.AddOrganizationModule();
        worker.AddOrganizationWorker();
        worker.ShouldContain(static service => service.ServiceType == typeof(ImportMaintenanceJob));
        worker.ShouldContain(static service => service.ServiceType == typeof(ImportMaintenanceFanOut));
        worker.Where(static service => service.ServiceType == typeof(IHostedService)).Select(static service => service.ImplementationType)
            .ShouldContain(typeof(ImportMaintenanceSchedule));
    }

    [Fact]
    public async Task A_run_that_fails_is_logged_with_its_code_or_the_type_of_its_exception_and_never_thrown_so_the_next_hour_tries_again()
    {
        var logger = new RecordingLogger<ImportMaintenanceJob>();
        await new ImportMaintenanceJob(new Dispatcher(Result.Failure<ImportMaintenanceRun>(ImportValidationRules.LockNotGranted())), logger).RunAsync(First, Token);
        await new ImportMaintenanceJob(new Dispatcher(new InvalidOperationException("Un texto del servidor que el registro no repite.")), logger).RunAsync(First, Token);

        logger.Entries.Select(static entry => (entry.Level, entry.EventId.Id)).ShouldBe([(LogLevel.Warning, 3920), (LogLevel.Warning, 3920)]);
        logger.Entries[0].Message.ShouldContain(ImportValidationRules.LockNotGrantedCode);
        logger.Entries[1].Message.ShouldContain(nameof(InvalidOperationException));
        logger.Entries[1].Message.ShouldNotContain("servidor");

        // A cancelled run is not swallowed; a run with nothing to do logs nothing.
        await Should.ThrowAsync<OperationCanceledException>(() => new ImportMaintenanceJob(new Dispatcher(new OperationCanceledException()), logger).RunAsync(First, Token));
        await new ImportMaintenanceJob(new Dispatcher(new ImportMaintenanceRun(0, 0, null)), logger).RunAsync(First, Token);
        logger.Entries.Count.ShouldBe(2);
    }

    [Fact]
    public void The_term_of_expiry_is_one_constant_of_24_hours_and_no_option_of_the_configuration()
    {
        // Resolution of the owner 8093441960 (condition 1): one clock for the admission of a confirmation and the expiry, changed only by a versioned
        // decision of the platform, never by a setting of an instance.
        ImportVocabulary.ValidityTerm.ShouldBe(TimeSpan.FromHours(24), "06: constante operativa inicial");
        typeof(ImportVocabulary).Assembly.GetTypes().ShouldNotContain(static type => type.Name == "ImportMaintenanceOptions");
    }

    private sealed class Dispatcher(object answer) : IDispatcher
    {
        public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken) => answer switch
        {
            Exception exception => throw exception,
            Result<TResult> result => Task.FromResult(result),
            TResult value => Task.FromResult(Result.Success(value)),
            _ => throw new InvalidOperationException("Not used."),
        };

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => throw new InvalidOperationException("Not used.");
    }

    private sealed class Tenants(params TenantId[] operating) : ITenantDirectory
    {
        public Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TenantId>>(operating);

        public Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Not used.");

        public Task<IReadOnlyList<TenantId>> ListWithLedgerAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Not used.");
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

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, EventId EventId, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, eventId, formatter(state, exception), exception));
    }
}
