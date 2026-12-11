using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The recurring job behind <see cref="AnchorDailyRootsJob"/> (05 §9.2: 00:10 UTC, queue <c>critical</c>; BLK-F1-015 part 15d): it enqueues one of them per
/// tenant with a ledger (<see cref="ILedgerTenants"/>: every one but the purged), each with its <see cref="TenantId"/> as argument (05 §9.2: every job receives its tenant), in the
/// queue <c>critical</c>. It has no tenant of its own (<see cref="PlatformJobAttribute"/>) and only reads identifiers of tenants.
/// </summary>
/// <param name="tenants">The tenants with a ledger (the worker host reads them from Platform: Integrity consumes no module, rule 6 of 05 §3.4).</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class AnchorDailyRootsFanOut(ILedgerTenants tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues an <see cref="AnchorDailyRootsJob"/> per tenant with a ledger.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    /// <remarks>
    /// Retried by Hangfire: a run that could not read the tenants would leave the day without anchors until the next night. A tenant enqueued twice is
    /// harmless: the second job finds the day indexed, or loses the race on the primary key and adopts the row of the first.
    /// </remarks>
    [AutomaticRetry(Attempts = 5)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<AnchorDailyRootsJob>(JornadaQueues.Critical, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}
