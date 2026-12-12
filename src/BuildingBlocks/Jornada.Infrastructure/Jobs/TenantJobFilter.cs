using Hangfire.Common;
using Hangfire.Server;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Jobs;

/// <summary>
/// The tenant of a job (05 §4.3, ADR-012): before the job runs, the filter finds its <see cref="TenantId"/> argument and opens a <see cref="TenantScope"/> with
/// it, so the DI scope of the job, its connection and its row-level security belong to that tenant; after the job, it closes the scope. A job without exactly
/// one <c>TenantId</c> argument fails with <see cref="JobWithoutTenantException"/> before running, unless it is a <see cref="PlatformJobAttribute"/> job.
/// </summary>
public sealed class TenantJobFilter : JobFilterAttribute, IServerFilter
{
    private const string ScopeKey = "Jornada.TenantScope";

    /// <inheritdoc />
    public void OnPerforming(PerformingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var job = context.BackgroundJob.Job;
        var tenants = job.Args.OfType<TenantId>().ToList();
        if (tenants.Count == 1)
        {
            context.Items[ScopeKey] = TenantScope.Begin(tenants[0]);
            return;
        }

        if (tenants.Count == 0 && IsPlatformJob(job))
        {
            return;
        }

        throw new JobWithoutTenantException();
    }

    /// <inheritdoc />
    public void OnPerformed(PerformedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Items.Remove(ScopeKey, out var scope) && scope is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private static bool IsPlatformJob(Job job) =>
        job.Method.IsDefined(typeof(PlatformJobAttribute), inherit: true) || job.Type.IsDefined(typeof(PlatformJobAttribute), inherit: true);
}
