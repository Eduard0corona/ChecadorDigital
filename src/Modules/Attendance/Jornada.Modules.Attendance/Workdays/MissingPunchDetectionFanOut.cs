using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// The recurring job behind <see cref="MissingPunchDetectionJob"/> (05 §9.2: "cada 5 min, por tenant"; BLK-F1-017 part 17d-2): it enqueues one of them per
/// tenant in operation (<see cref="ITenantDirectory.ListOperatingAsync"/>), each with its <see cref="TenantId"/> as argument (05 §9.2: every job receives
/// its tenant), in the queue <c>default</c>. It has no tenant of its own (<see cref="PlatformJobAttribute"/>) and only reads identifiers of tenants.
/// </summary>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class MissingPunchDetectionFanOut(ITenantDirectory tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues a <see cref="MissingPunchDetectionJob"/> per tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    /// <remarks>Not retried by Hangfire: the next run, 5 minutes later, does the same.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListOperatingAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<MissingPunchDetectionJob>(JornadaQueues.Default, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}
