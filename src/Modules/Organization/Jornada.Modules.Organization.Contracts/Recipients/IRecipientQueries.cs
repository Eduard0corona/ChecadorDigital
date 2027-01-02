using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts.Recipients;

/// <summary>
/// The recipients of a notification (05 §3.4: Notifications consumes "los destinatarios" of Organization; 05 §10.2 step 2, "resuelve destinatarios"): who
/// reads it, by ids only, in the tenant of the scope. Notifications reaches Organization only through this namespace and its integration events (R6).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-021 parts 21e-1 and 21e-2): the worker an event is about (N-07, N-08, N-10, N-12 and N-14 go to the worker of the correction, the
/// punch or the missing punch) and the workers of an employer (N-25 goes to those who must accept its agreement), by pages. Part 21g-1 adds the recipients of
/// the notice of an escalated missing punch (N-14 escalated; RN-025 "Entrega del aviso", D59, D63): the direct manager with reach over the date or, when
/// there is none, the users of HR with permission and scope over it, by pages. BLK-F1-028 part 28h-1 adds the users of HR of the scope of a worker in a week
/// (N-35, the case of objection to their weekly summary), by pages.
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

    /// <summary>
    /// A page of the workers of <paramref name="employer"/> as the recipients of a notification at <paramref name="at"/>: those with a labour relation in force
    /// with it on the date of <paramref name="at"/> in the zone of reference of the country (<c>America/Mexico_City</c>; 06 ENT-Employment, from the hire date
    /// to the termination date, both included: the same workers as the progress of its agreement, RF-ADM-013 CA1), by their id after
    /// <paramref name="after"/>, at most <paramref name="limit"/> of them read; of those, the user of each one who can read it (data in use and an active
    /// account in the tenant, as <see cref="FindWorkerAsync"/>). Nothing when the employer is not one of the tenant.
    /// </summary>
    /// <param name="employer">The employer (06 ENT-Employer), of the tenant of the scope.</param>
    /// <param name="at">When the notification is created: its date picks the relations in force.</param>
    /// <param name="after">The <see cref="EmployerWorkerRecipients.Next"/> of the previous page; null for the first one.</param>
    /// <param name="limit">How many workers the page reads, from 1 to <see cref="EmployerWorkerRecipients.MaxLimit"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is out of its range.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<EmployerWorkerRecipients> ListWorkersOfEmployerAsync(Guid employer, Instant at, EmployeeId? after, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The user of the direct manager of the worker <paramref name="employee"/> as the recipient of the notice of an escalated missing punch of the workday
    /// <paramref name="workdayDate"/> (RN-025 "Entrega del aviso", D59, D63; BLK-F1-021 part 21g-1): the direct manager in force at <paramref name="at"/>
    /// (as <c>IOrganizationQueries.GetDirectManagerAsync</c> reads it) only when they were also the direct manager on that date, the rule of
    /// <c>IOrganizationQueries.GetEscalationRecipientAsync</c>; and only with their data in use and an active account in the tenant (as
    /// <see cref="FindWorkerAsync"/>). Null otherwise: no direct manager now (after a termination, say), a manager now who was not the one of the date
    /// (after a transfer: the previous one has no reach now, the new one has none over that date), a manager who cannot read it, or a worker whose data is
    /// blocked or dissociated.
    /// </summary>
    /// <param name="employee">The worker of the missing punch, of the tenant of the scope.</param>
    /// <param name="workdayDate">The date of the workday of the missing punch.</param>
    /// <param name="at">When the notice is delivered: it picks the direct manager in force.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<UserId?> FindEscalationManagerAsync(EmployeeId employee, LocalDate workdayDate, Instant at, CancellationToken cancellationToken);

    /// <summary>
    /// A page of the users of HR who may see the workday <paramref name="workdayDate"/> of the worker <paramref name="employee"/> today, as the recipients of
    /// the notice of an escalated missing punch when the worker has no direct manager with reach over that date (RN-025 "Entrega del aviso", D59, D63;
    /// BLK-F1-021 part 21g-1): each user with a role <c>HR</c> in force today and not revoked, an active account in the tenant, and the scope that this
    /// role gives over the punches of others (<c>Punch.View</c>, 07 §2.3), the same that the API resolves for them, over the worker today and over the
    /// structure of the worker on that date (D63, as the reports read a past date). Never the worker themselves, never a user only for another role (a
    /// tenant administrator without HR among their roles). Read by the role assignments of HR in force, by their id after <paramref name="after"/>, at most
    /// <paramref name="limit"/> of them read; each user once across the pages. Nothing when the data of the worker is blocked or dissociated.
    /// </summary>
    /// <param name="employee">The worker of the missing punch, of the tenant of the scope.</param>
    /// <param name="workdayDate">The date of the workday of the missing punch.</param>
    /// <param name="after">The <see cref="EscalationHrRecipients.Next"/> of the previous page; null for the first one.</param>
    /// <param name="limit">How many role assignments the page reads, from 1 to <see cref="EscalationHrRecipients.MaxLimit"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is out of its range.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<EscalationHrRecipients> ListEscalationHrAsync(
        EmployeeId employee, LocalDate workdayDate, Guid? after, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// A page of the users of HR of the scope of the worker <paramref name="employee"/> in the week that starts on <paramref name="weekStart"/>, as the
    /// recipients of the notice of a case of objection to their weekly summary (09 §7.2 N-35, "RH del alcance"; D29, D63; BLK-F1-028 part 28h-1): each user
    /// with a role <c>HR</c> in force today and not revoked, an active account in the tenant, and the scope that this role gives over the cases of objection
    /// (<c>Timesheet.Manage</c>, 07 <c>GET /timesheet-objection-cases</c>) over the worker today and over the structure of the worker on at least one date
    /// of that week (D63 DD-1, as the reads of the cases cross them). Never the worker themselves, never a user only for another role. The same pages as
    /// <see cref="ListEscalationHrAsync"/>: by the role assignments of HR in force, by their id after <paramref name="after"/>, at most
    /// <paramref name="limit"/> of them read; each user once across the pages. Nothing when the worker is not one of the tenant or their data is blocked or
    /// dissociated.
    /// </summary>
    /// <param name="employee">The worker who objected, of the tenant of the scope.</param>
    /// <param name="weekStart">The first date of the week of the case (RN-006); the week is it and the six dates after it.</param>
    /// <param name="after">The <see cref="ObjectionCaseHrRecipients.Next"/> of the previous page; null for the first one.</param>
    /// <param name="limit">How many role assignments the page reads, from 1 to <see cref="ObjectionCaseHrRecipients.MaxLimit"/>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is out of its range.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<ObjectionCaseHrRecipients> ListObjectionCaseHrAsync(
        EmployeeId employee, LocalDate weekStart, Guid? after, int limit, CancellationToken cancellationToken);
}

/// <summary>A worker as the recipient of a notification. Only ids and the zone: never a name, an address or a token (05 §3.5).</summary>
/// <param name="User">The user of their account in the tenant (06 ENT-TenantMembership), the <c>RecipientUserId</c> of the notification.</param>
/// <param name="TimeZone">
/// The IANA zone (06 ENT-WorkSite) of the work site of the latest adscription that had started at the instant asked, in its own zone, even one that has
/// ended since (only a zone to write a date in, not an adscription in force as <c>GetDirectManagerAsync</c> reads it); null when none had started. A
/// notification writes a date of the worker in it (N-08: the last day to answer).
/// </param>
public sealed record WorkerRecipient(UserId User, string? TimeZone);

/// <summary>
/// A page of the workers of an employer as recipients (<see cref="IRecipientQueries.ListWorkersOfEmployerAsync"/>). Only the users: never a name, an address or
/// a token (05 §3.5).
/// </summary>
/// <param name="Users">The users of the workers of the page who can read a notification, in the order of their workers; each once.</param>
/// <param name="Next">
/// Where the next page starts (the last worker read, whether or not they could read it); null when this page is the last one. Opaque to the caller.
/// </param>
public sealed record EmployerWorkerRecipients(IReadOnlyList<UserId> Users, EmployeeId? Next)
{
    /// <summary>The most workers one page reads: the largest page of 07 §1.5, so the ids of its accounts go in one bounded statement.</summary>
    public const int MaxLimit = 200;
}

/// <summary>
/// A page of the users of HR as recipients of the notice of an escalated missing punch (<see cref="IRecipientQueries.ListEscalationHrAsync"/>). Only the
/// users: never a name, an address or a token (05 §3.5).
/// </summary>
/// <param name="Users">The users of the page who may see that workday, each once across the pages.</param>
/// <param name="Next">Where the next page starts (the last role assignment read); null when this page is the last one. Opaque to the caller.</param>
public sealed record EscalationHrRecipients(IReadOnlyList<UserId> Users, Guid? Next)
{
    /// <summary>The most role assignments one page reads: the largest page of 07 §1.5, the same bound as <see cref="EmployerWorkerRecipients.MaxLimit"/>.</summary>
    public const int MaxLimit = 200;
}

/// <summary>
/// A page of the users of HR as recipients of the notice of a case of objection (<see cref="IRecipientQueries.ListObjectionCaseHrAsync"/>). Only the users:
/// never a name, an address or a token (05 §3.5).
/// </summary>
/// <param name="Users">The users of the page who reach the worker in that week, each once across the pages.</param>
/// <param name="Next">Where the next page starts (the last role assignment read); null when this page is the last one. Opaque to the caller.</param>
public sealed record ObjectionCaseHrRecipients(IReadOnlyList<UserId> Users, Guid? Next)
{
    /// <summary>The most role assignments one page reads: the same bound as <see cref="EscalationHrRecipients.MaxLimit"/>.</summary>
    public const int MaxLimit = 200;

    /// <summary>The dates of a week (RN-006): its first date and the six after it.</summary>
    public const int DaysOfTheWeek = 7;
}
