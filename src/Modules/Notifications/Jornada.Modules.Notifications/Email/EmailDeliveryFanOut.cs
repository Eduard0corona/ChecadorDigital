using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Email;

/// <summary>
/// The recurring job behind <see cref="EmailDeliveryJob"/> (05 §9.2; BLK-F1-021 part 21f): while e-mail is on (D58), it enqueues one of them per tenant in
/// operation (<see cref="ITenantDirectory.ListOperatingAsync"/>), each with its <see cref="TenantId"/> as argument (05 §9.2: every job receives its tenant),
/// in the queue <c>notifications</c>. It has no tenant of its own (<see cref="PlatformJobAttribute"/>) and only reads identifiers of tenants.
/// </summary>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
/// <param name="options">The e-mail of this environment.</param>
[PlatformJob]
internal sealed class EmailDeliveryFanOut(ITenantDirectory tenants, IBackgroundJobClient client, IOptions<EmailDeliveryOptions> options)
{
    /// <summary>Enqueues an <see cref="EmailDeliveryJob"/> per tenant in operation, unless e-mail is off.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    /// <returns>How many runs it enqueued.</returns>
    /// <remarks>Not retried by Hangfire: the next run, a minute later, does the same.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return 0;
        }

        var enqueued = 0;
        foreach (var tenant in await tenants.ListOperatingAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<EmailDeliveryJob>(JornadaQueues.Notifications, job => job.RunAsync(tenant, CancellationToken.None));
            enqueued++;
        }

        return enqueued;
    }
}
