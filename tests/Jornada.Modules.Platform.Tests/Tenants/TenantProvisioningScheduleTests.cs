using Hangfire;
using Hangfire.Common;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Tenants;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Tenants;

/// <summary>
/// Who picks up the pending provisioning of a new tenant (06 §9.3; BLK-F2-004 part 4h-2b-3a, resolution of the owner on <c>PA-F2-004-58</c>): every
/// minute, a fan-out of the platform enqueues one step per pending tenant, and the step takes exactly one tenant, so <c>TenantJobFilter</c> runs it
/// inside that tenant; only the worker registers them.
/// </summary>
public sealed class TenantProvisioningScheduleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_worker_schedules_the_fan_out_every_minute_in_utc_in_the_queue_default()
    {
        var jobs = new RecordingRecurringJobs();
        await new ProvisionTenantsSchedule(jobs, NullLogger<ProvisionTenantsSchedule>.Instance).StartAsync(Token);

        var (id, job, cron, options) = jobs.Added.ShouldHaveSingleItem();
        (id, job.Type, job.Method.Name, job.Queue, cron, options.TimeZone.Id)
            .ShouldBe((ProvisionTenantsSchedule.RecurringJobId, typeof(ProvisionTenantsFanOut), nameof(ProvisionTenantsFanOut.RunAsync), JornadaQueues.Default,
                "* * * * *", "Etc/UTC"));
    }

    [Fact]
    public void The_fan_out_is_a_job_of_the_platform_and_the_step_takes_exactly_one_tenant()
    {
        typeof(ProvisionTenantsFanOut).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeTrue();
        typeof(ProvisionTenantJob).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeFalse();
        var run = typeof(ProvisionTenantJob).GetMethod(nameof(ProvisionTenantJob.RunAsync))!;
        run.IsDefined(typeof(PlatformJobAttribute), inherit: true).ShouldBeFalse();
        run.GetParameters().Count(static parameter => parameter.ParameterType == typeof(TenantId)).ShouldBe(1);
    }

    [Fact]
    public void Only_the_worker_provisions_new_tenants()
    {
        var api = new ServiceCollection();
        api.AddPlatformModule();
        api.ShouldNotContain(static service =>
            service.ServiceType == typeof(ProvisionTenantJob) || service.ServiceType == typeof(ProvisionTenantsFanOut)
            || service.ImplementationType == typeof(ProvisionTenantsSchedule));

        var worker = new ServiceCollection();
        worker.AddPlatformModule();
        worker.AddPlatformWorker();
        worker.ShouldContain(static service => service.ServiceType == typeof(ProvisionTenantJob));
        worker.ShouldContain(static service => service.ServiceType == typeof(ProvisionTenantsFanOut));
        worker.Where(static service => service.ServiceType == typeof(IHostedService)).Select(static service => service.ImplementationType)
            .ShouldContain(typeof(ProvisionTenantsSchedule));
    }

    [Fact]
    public async Task When_the_recurrence_cannot_be_registered_the_worker_still_starts_logs_4362_and_a_later_start_registers_it()
    {
        // Part 4h-2b-3b (PA-F2-004-58): the storage of Hangfire does not answer. The start does not fail, and the error says so with only the type of the
        // exception (never its message); nothing was registered.
        var logger = new RecordingLogger<ProvisionTenantsSchedule>();
        var failing = new RecordingRecurringJobs { Failure = new TimeoutException("SQL no responde: un texto que el registro no repite.") };
        await new ProvisionTenantsSchedule(failing, logger).StartAsync(Token);

        failing.Added.ShouldBeEmpty();
        var (level, eventId, message, exception) = logger.Entries.ShouldHaveSingleItem();
        (level, eventId.Id).ShouldBe((Microsoft.Extensions.Logging.LogLevel.Error, 4362));
        message.ShouldContain(nameof(TimeoutException));
        message.ShouldNotContain("SQL no responde");
        exception.ShouldBeNull("the exception (its message and its stack) never reaches the log or the telemetry exporter, only its type (D26)");

        // A later start of the worker, with the storage back, registers the same recurring job.
        var jobs = new RecordingRecurringJobs();
        await new ProvisionTenantsSchedule(jobs, logger).StartAsync(Token);
        var (id, job, _, _) = jobs.Added.ShouldHaveSingleItem();
        (id, job.Type).ShouldBe(("provision-tenants", typeof(ProvisionTenantsFanOut)));
        logger.Entries.Count.ShouldBe(1, "a start that registers logs nothing");

        // A start that is cancelled is not swallowed as a failure to register.
        var cancelled = new RecordingRecurringJobs { Failure = new OperationCanceledException() };
        await Should.ThrowAsync<OperationCanceledException>(() => new ProvisionTenantsSchedule(cancelled, logger).StartAsync(Token));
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
