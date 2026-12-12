using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>The jobs that take the dates of <c>att.RecalcQueue</c> of a tenant (<see cref="RecalculateWorkdaysJob"/>).</summary>
internal interface IWorkdayRecalculationJobs
{
    /// <summary>Enqueues a job of the tenant.</summary>
    /// <param name="tenant">The tenant whose queue it takes.</param>
    void Enqueue(TenantId tenant);

    /// <summary>Schedules a job of the tenant at an instant.</summary>
    /// <param name="tenant">The tenant whose queue it takes.</param>
    /// <param name="at">When it runs.</param>
    void Schedule(TenantId tenant, Instant at);
}

/// <summary>The jobs on Hangfire, in the queue <c>recalc</c> (05 §9.2), each with its <see cref="TenantId"/> as argument (<see cref="TenantJobFilter"/>).</summary>
internal sealed class HangfireWorkdayRecalculationJobs(IBackgroundJobClient client) : IWorkdayRecalculationJobs
{
    public void Enqueue(TenantId tenant) =>
        client.Enqueue<RecalculateWorkdaysJob>(JornadaQueues.Recalc, job => job.RunAsync(tenant, CancellationToken.None));

    public void Schedule(TenantId tenant, Instant at) =>
        client.Schedule<RecalculateWorkdaysJob>(JornadaQueues.Recalc, job => job.RunAsync(tenant, CancellationToken.None), at.ToDateTimeOffset());
}
