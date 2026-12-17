using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>
/// Enqueues <see cref="MissingPunchNoticeReconciliationJob"/> for every tenant in operation (05 §9.2, queue <c>notifications</c>; RN-025; BLK-F1-021 part
/// 21g-2): <see cref="MissingPunchNoticeReconciliationSchedule"/> runs it every hour while the switch is on. A job of the platform, without a tenant, that
/// only reads the directory of the tenants; each run it enqueues gets its tenant as its argument.
/// </summary>
/// <param name="tenants">The directory of the tenants.</param>
/// <param name="client">The client of Hangfire.</param>
/// <param name="options">The switch.</param>
[PlatformJob]
internal sealed class MissingPunchNoticeReconciliationFanOut(
    ITenantDirectory tenants, IBackgroundJobClient client, IOptions<MissingPunchReconciliationOptions> options)
{
    /// <summary>Enqueues one run per tenant in operation; none while the switch is off.</summary>
    /// <param name="cancellationToken">Cancels the read of the directory.</param>
    /// <returns>How many runs it enqueued.</returns>
    /// <remarks>Not retried by Hangfire: the next hour enqueues them again.</remarks>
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
            client.Enqueue<MissingPunchNoticeReconciliationJob>(JornadaQueues.Notifications, job => job.RunAsync(tenant, CancellationToken.None));
            enqueued++;
        }

        return enqueued;
    }
}
