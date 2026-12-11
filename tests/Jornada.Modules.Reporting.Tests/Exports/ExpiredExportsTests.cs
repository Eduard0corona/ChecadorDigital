using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Reporting.Exports;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The daily cleanup of the exports whose files expired (BLK-F1-029 part 29i-3; 05 §9.2): one job per tenant in operation, in the queue <c>maintenance</c>,
/// scheduled every day only in a worker with the container of the exports.
/// </summary>
public sealed class ExpiredExportsTests
{
    private static readonly TenantId First = TenantId.From(Guid.Parse("0199e000-0000-7000-8000-0000000000a1"));

    private static readonly TenantId Second = TenantId.From(Guid.Parse("0199e000-0000-7000-8000-0000000000a2"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_cleanup_enqueues_one_job_per_tenant_in_operation_in_the_queue_maintenance_with_its_tenant()
    {
        var client = new RecordingClient();
        await new ExpiredExportsFanOut(new Tenants(First, Second), client).RunAsync(Token);

        client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name)).Distinct().ShouldBe([
            (typeof(ExpiredExportsJob), nameof(ExpiredExportsJob.RunAsync), JornadaQueues.Maintenance, EnqueuedState.StateName),
        ]);
        client.Created.Select(static created => created.Job.Args[0]).ShouldBe([First, Second]);

        // The fan-out has no tenant of its own; each job opens the scope of its own.
        typeof(ExpiredExportsFanOut).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeTrue();
        typeof(ExpiredExportsJob).IsDefined(typeof(PlatformJobAttribute), inherit: false).ShouldBeFalse();
    }

    [Fact]
    public async Task The_worker_schedules_the_cleanup_every_day_at_03_41_in_Mexico_City_in_the_queue_maintenance()
    {
        var jobs = new RecordingRecurringJobs();
        await new ExpiredExportsSchedule(jobs, NullLogger<ExpiredExportsSchedule>.Instance).StartAsync(Token);

        var (id, job, cron, options) = jobs.Added.ShouldHaveSingleItem();
        (id, job.Type, job.Method.Name, job.Queue, cron, options.TimeZone.Id)
            .ShouldBe((ExpiredExportsSchedule.RecurringJobId, typeof(ExpiredExportsFanOut), nameof(ExpiredExportsFanOut.RunAsync), JornadaQueues.Maintenance,
                "41 3 * * *", "America/Mexico_City"));
    }

    [Fact]
    public void Only_a_worker_with_the_container_of_the_exports_cleans_them()
    {
        var without = new ServiceCollection();
        without.AddReportingWorker();
        without.ShouldNotContain(static service => service.ServiceType == typeof(ExpiredExportsJob) || service.ServiceType == typeof(ExpiredExportsFanOut));
        without.ShouldNotContain(static service => service.ImplementationType == typeof(ExpiredExportsSchedule));

        var with = new ServiceCollection();
        with.AddScoped<IExportBlobStore>(static _ => throw new InvalidOperationException("Not used."));
        with.AddReportingWorker();
        with.ShouldContain(static service => service.ServiceType == typeof(ExpiredExportsJob));
        with.ShouldContain(static service => service.ServiceType == typeof(ExpiredExportsFanOut));
        with.Where(static service => service.ServiceType == typeof(IHostedService)).Select(static service => service.ImplementationType)
            .ShouldContain(typeof(ExpiredExportsSchedule));
    }

    private sealed class Tenants(params TenantId[] operating) : ITenantDirectory
    {
        public Task<IReadOnlyList<TenantId>> ListOperatingAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TenantId>>(operating);

        public Task<IReadOnlyList<OperatingTenant>> ListOperatingWithZonesAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The cleanup needs no zones.");

        public Task<IReadOnlyList<TenantId>> ListWithLedgerAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The cleanup runs for the tenants in operation.");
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

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) =>
            Added.Add((recurringJobId, job, cronExpression, options));

        public void Trigger(string recurringJobId) => throw new InvalidOperationException("Not used.");

        public void RemoveIfExists(string recurringJobId) => throw new InvalidOperationException("Not used.");
    }
}
