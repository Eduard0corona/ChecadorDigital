using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts;

/// <summary>
/// An occurrence of a missing punch that is open and was escalated (06 ENT-MissingPunch: <c>Status = 'Open'</c> and <c>EscalatedAtUtc</c> set; RN-025, D59;
/// BLK-F1-017 part 17d-3c), as the reconciliation of Notifications reads it (05 §9.2 <c>MissingPunchNoticeReconciliationJob</c>, BLK-F1-021) to build its
/// notice without the outbox: the fields of <c>MissingPunchEscalatedV1</c> (07 §5.2) but its <c>recipient</c>, which Notifications revalidates when it
/// delivers, and when it was escalated. Identifiers, the date, the type and two instants only: no name, no hour of a punch.
/// </summary>
/// <param name="MissingPunchId">
/// The row of <c>att.MissingPunch</c> that carries it now (<c>missingPunchId</c>); a move of the row to another punch changes it, the occurrence stays.
/// </param>
/// <param name="OccurrenceId">The occurrence (<c>occurrenceId</c>): with the channel, the key of its notice (06 ENT-MissingPunchEscalationNotice).</param>
/// <param name="EmployeeId">The worker (<c>employeeId</c>).</param>
/// <param name="WorkdayDate">The date of the workday that lacks the punch (<c>workdayDate</c>, RN-004).</param>
/// <param name="Kind">The type of the punch that is missing (<c>kind</c>).</param>
/// <param name="DetectedAt">Its definitive detection (<c>detectedAt</c>, <c>DetectedAtUtc</c>): the base of its deadline (RN-025).</param>
/// <param name="EscalatedAt">When it was escalated (<c>EscalatedAtUtc</c>), once per occurrence: the first key of the order of the pages.</param>
public sealed record EscalatedOccurrence(
    Guid MissingPunchId,
    Guid OccurrenceId,
    EmployeeId EmployeeId,
    LocalDate WorkdayDate,
    MissingPunchKind Kind,
    Instant DetectedAt,
    Instant EscalatedAt)
{
    /// <summary>Its place in the order of the pages: the checkpoint a reconciliation keeps after it, and where the page that follows it starts.</summary>
    public EscalatedOccurrenceCursor Position => new(EscalatedAt, OccurrenceId);
}

/// <summary>
/// A place in the order of the pages of escalated occurrences (<see cref="IAttendanceQueries.ListEscalatedOccurrencesAsync"/>): <c>(EscalatedAtUtc,
/// OccurrenceId)</c>, the checkpoint 06 ENT-MissingPunchReconciliation keeps. A page starts strictly after it. The occurrences compare as SQL Server sorts a
/// <c>uniqueidentifier</c> (its last six bytes first), not as <see cref="Guid.CompareTo(Guid)"/>: only the query compares them, so a caller keeps the cursor
/// and never orders by it.
/// </summary>
/// <param name="EscalatedAt">
/// The instant of escalation of the last occurrence read (<see cref="EscalatedOccurrence.Position"/>). The column keeps milliseconds (06 §1); an instant
/// between two of them is after every occurrence escalated at or before it, whatever <paramref name="OccurrenceId"/>.
/// </param>
/// <param name="OccurrenceId">The occurrence of the last occurrence read.</param>
public sealed record EscalatedOccurrenceCursor(Instant EscalatedAt, Guid OccurrenceId);

/// <summary>A page of escalated occurrences (<see cref="IAttendanceQueries.ListEscalatedOccurrencesAsync"/>).</summary>
/// <param name="Occurrences">The occurrences of the page, by <c>(EscalatedAtUtc, OccurrenceId)</c> ascending; each once.</param>
/// <param name="Next">
/// The position of the last occurrence of the page when more of the window were committed when it was read; null when the page reached the end of the
/// window. A reconciliation keeps the <see cref="EscalatedOccurrence.Position"/> of the last occurrence it processed as its checkpoint either way.
/// </param>
public sealed record EscalatedOccurrencePage(IReadOnlyList<EscalatedOccurrence> Occurrences, EscalatedOccurrenceCursor? Next)
{
    /// <summary>The most occurrences one page reads: the largest page of 07 §1.5, so a page is one bounded read of the filtered index.</summary>
    public const int MaxLimit = 200;
}

/// <summary>Whether an occurrence is still open and escalated (<see cref="EscalatedOccurrenceState"/>).</summary>
public enum EscalatedOccurrenceStatus
{
    /// <summary>
    /// A row of the tenant carries it, open and escalated: its missing punch stands. A row that moved to another punch carries it too (the move keeps the
    /// occurrence, 06 ENT-MissingPunch).
    /// </summary>
    Open,

    /// <summary>
    /// No row of the tenant carries it open and escalated: it was resolved (by a punch or by a correction), it opened again as another occurrence, its row
    /// was deleted because the missing punch no longer stands, or the tenant never had it. Its notice is not delivered (RN-025).
    /// </summary>
    Closed,
}

/// <summary>
/// The state of an occurrence when Notifications revalidates its notice (<see cref="IAttendanceQueries.GetEscalatedOccurrenceAsync"/>, RN-025: "al entregar
/// revalida que la ocurrencia siga abierta"): <see cref="EscalatedOccurrenceStatus.Open"/> with the occurrence as its row carries it now, or
/// <see cref="EscalatedOccurrenceStatus.Closed"/> without one.
/// </summary>
public sealed record EscalatedOccurrenceState
{
    private EscalatedOccurrenceState(EscalatedOccurrenceStatus status, EscalatedOccurrence? occurrence)
    {
        Status = status;
        Occurrence = occurrence;
    }

    /// <summary>The occurrence is no longer open and escalated.</summary>
    public static EscalatedOccurrenceState Closed { get; } = new(EscalatedOccurrenceStatus.Closed, null);

    /// <summary>Whether it is still open and escalated.</summary>
    public EscalatedOccurrenceStatus Status { get; }

    /// <summary>The occurrence as its row carries it now when it is <see cref="EscalatedOccurrenceStatus.Open"/>; null when it is closed.</summary>
    public EscalatedOccurrence? Occurrence { get; }

    /// <summary>The occurrence stands, as its row carries it now.</summary>
    /// <param name="occurrence">The occurrence.</param>
    /// <returns>An open state.</returns>
    public static EscalatedOccurrenceState Open(EscalatedOccurrence occurrence)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        return new(EscalatedOccurrenceStatus.Open, occurrence);
    }
}
