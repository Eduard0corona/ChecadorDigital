using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts.Recipients;

/// <summary>
/// The recipients of a notification (05 §3.4: Notifications consumes "los destinatarios" of Organization; 05 §10.2 step 2, "resuelve destinatarios"): who
/// reads it, by ids only, in the tenant of the scope. Notifications reaches Organization only through this namespace and its integration events (R6).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-021 part 21e-1): today only the worker an event is about (N-07, N-08 and N-10 go to the worker of the correction). The managers,
/// HR in a scope and the workers of an employer that the other events reach (N-14 escalated, N-25) are added here by the parts that consume them.
/// </remarks>
public interface IRecipientQueries
{
    /// <summary>
    /// The worker <paramref name="employee"/> as the recipient of a notification at <paramref name="at"/>: the user of their account in the tenant and the
    /// zone of their work site then. Null when they cannot read it: the worker is not one of the tenant, their data is blocked or dissociated (PRV-023,
    /// PRV-024), or they have no active account (never activated, invited, suspended or revoked).
    /// </summary>
    /// <param name="employee">The worker, of the tenant of the scope.</param>
    /// <param name="at">When the notification is created: it picks the adscription whose work site gives the zone.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<WorkerRecipient?> FindWorkerAsync(EmployeeId employee, Instant at, CancellationToken cancellationToken);

    /// <summary>
    /// The user the notifications of the worker <paramref name="employee"/> went to: the one of their account in the tenant, whatever the status of the
    /// account or of the data of the worker; null when they never had one. Only for the access and the suppression of the data of the worker (D56;
    /// the handlers of the category <c>Notifications</c>, BLK-F1-021 part 21e-1), never to notify them.
    /// </summary>
    /// <param name="employee">The worker, of the tenant of the scope.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<UserId?> FindUserOfWorkerAsync(EmployeeId employee, CancellationToken cancellationToken);
}

/// <summary>A worker as the recipient of a notification. Only ids and the zone: never a name, an address or a token (05 §3.5).</summary>
/// <param name="User">The user of their account in the tenant (06 ENT-TenantMembership), the <c>RecipientUserId</c> of the notification.</param>
/// <param name="TimeZone">
/// The IANA zone (06 ENT-WorkSite) of the work site of the latest adscription that had started at the instant asked, in its own zone, as
/// <c>GetDirectManagerAsync</c> reads it; null when none had started. A notification writes a date of the worker in it (N-08: the last day to answer).
/// </param>
public sealed record WorkerRecipient(UserId User, string? TimeZone);
