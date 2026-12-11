using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Anchors;

/// <summary>
/// The recurring job behind <see cref="VerifyIntegrityJob"/> (05 §9.2: 01:00 UTC, queue <c>critical</c>; BLK-F1-015 part 15e): it enqueues one of them per
/// tenant in operation (<see cref="IOperatingTenants"/>), each with its <see cref="TenantId"/> as argument, in the queue <c>critical</c>. It has no tenant
/// of its own (<see cref="PlatformJobAttribute"/>) and only reads identifiers of tenants.
/// </summary>
/// <param name="tenants">The tenants in operation.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class VerifyIntegrityFanOut(IOperatingTenants tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues a <see cref="VerifyIntegrityJob"/> per tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    /// <remarks>
    /// Retried by Hangfire. A tenant enqueued twice is harmless: each day is marked once (the second job finds it marked, or loses the conditional
    /// update and publishes nothing).
    /// </remarks>
    [AutomaticRetry(Attempts = 5)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<VerifyIntegrityJob>(JornadaQueues.Critical, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}
