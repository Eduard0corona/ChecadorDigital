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

    private sealed class RecordingRecurringJobs : IRecurringJobManager
    {
        public List<(string Id, Job Job, string Cron, RecurringJobOptions Options)> Added { get; } = [];

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) =>
            Added.Add((recurringJobId, job, cronExpression, options));

        public void Trigger(string recurringJobId) => throw new InvalidOperationException("Not used.");

        public void RemoveIfExists(string recurringJobId) => throw new InvalidOperationException("Not used.");
    }
}
