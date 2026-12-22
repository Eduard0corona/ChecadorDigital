using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// The recurring job behind <see cref="IssueTimesheetsJob"/> (05 §9.2: "por tenant"; BLK-F1-028 part 28d-1): it enqueues one per tenant in operation, each
/// with its tenant as argument, in the queue <c>default</c>. It has no tenant of its own (<see cref="PlatformJobAttribute"/>).
/// </summary>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class IssueTimesheetsFanOut(ITenantDirectory tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues an <see cref="IssueTimesheetsJob"/> per tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListOperatingAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<IssueTimesheetsJob>(JornadaQueues.Default, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}
