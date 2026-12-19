using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts.IntegrationEvents;

/// <summary>
/// Who a missing punch that was escalated goes to (07 §5.2 <c>recipient</c>; RN-025, D59, D63): a category of routing, never an authorization. Notifications
/// revalidates the recipient and their scope when it delivers. The numbers are the wire format of the events.
/// </summary>
public enum MissingPunchRecipient
{
    /// <summary>The worker has a direct manager in force when it escalates whose scope covers the date of the workday (D63).</summary>
    Manager = 0,

    /// <summary>
    /// There is none: no direct manager in force, a manager whose scope leaves the date out (a transfer after it), or a termination (RN-025: it escalates and
    /// goes to HR, it is never skipped).
    /// </summary>
    Hr = 1,
}

/// <summary>
/// An occurrence of a missing punch was still open when its deadline passed (07 §5.2 <c>MissingPunchEscalatedV1</c>; RN-025, D59; BLK-F1-017 part 17d-3b):
/// <c>missing_punch_escalation_days</c> × 24 h exactly since its definitive detection, revalidated by Attendance just before. Published once per occurrence,
/// in the same transaction that sets <c>EscalatedAtUtc</c>, and never again: Notifications delivers its notice on the web, once per occurrence and channel,
/// and its reconciliation recovers what an event did not deliver. Only identifiers, the date, the type, an instant and the category: never a name or the
/// hour of a punch.
/// </summary>
/// <param name="MissingPunchId">The row of <c>att.MissingPunch</c> that carries the occurrence when it escalates; a later move of the row changes it.</param>
/// <param name="OccurrenceId">The occurrence (06 ENT-MissingPunch): with the channel, the key of the notice, which a move of the row does not change.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WorkdayDate">The date of the workday that lacks the punch (RN-004).</param>
/// <param name="Kind">The type of the punch that is missing.</param>
/// <param name="DetectedAt">The definitive detection (<c>DetectedAtUtc</c>): the base of the deadline.</param>
/// <param name="Recipient">The category of routing (<see cref="MissingPunchRecipient"/>).</param>
public sealed record MissingPunchEscalatedV1(
    Guid MissingPunchId,
    Guid OccurrenceId,
    EmployeeId EmployeeId,
    LocalDate WorkdayDate,
    MissingPunchKind Kind,
    Instant DetectedAt,
    MissingPunchRecipient Recipient);
