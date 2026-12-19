using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts;

/// <summary>
/// The queries that the Attendance module offers to other modules (05 §3.4): since BLK-F1-017 part 17f-2 the attendance of a worker by date, which the
/// daily fact of Reporting projects (04 §2.2, §2.7), and since part 17d-3c the open and escalated occurrences of missing punches, which the reconciliation
/// of Notifications reads (RN-025, D59). It runs inside the tenant of the caller.
/// </summary>
public interface IAttendanceQueries
{
    /// <summary>
    /// The attendance of <paramref name="employee"/> on each date of <paramref name="dates"/> on which a labour relation and an adscription of theirs are
    /// in force, by date: also a date without workdays (a rest day, a holiday or an absence), which is what makes the daily fact dense (04 S-01). A date
    /// outside every labour relation is left out.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    ValueTask<IReadOnlyList<AttendanceDay>> GetAttendanceDaysAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken);

    /// <summary>
    /// The calculated workdays of <paramref name="employee"/> whose date falls in <paramref name="dates"/>, as the export for the authority writes them
    /// (RF-AUT-002; BLK-F1-029 part 29f-3): one per workday of 06 ENT-WorkdayRecord, with what the calculation recorded of its placement, its date, its
    /// start and end and its minutes, by date and then by its place. A date without workdays is left out: the export writes workdays, not dates.
    /// </summary>
    /// <param name="employee">The worker.</param>
    /// <param name="dates">The dates, both ends included.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    ValueTask<IReadOnlyList<WorkdayForExport>> GetWorkdaysForExportAsync(EmployeeId employee, DateInterval dates, CancellationToken cancellationToken);

    /// <summary>
    /// A page of the occurrences of missing punches of the tenant that are open and escalated (06 ENT-MissingPunch; RN-025 "Conciliación", D59; BLK-F1-017
    /// part 17d-3c), for the reconciliation of Notifications (05 §9.2 <c>MissingPunchNoticeReconciliationJob</c>), which reads them here and never
    /// <c>att.MissingPunch</c> or the outbox: those escalated within <paramref name="escalated"/>, strictly after <paramref name="after"/> in the order
    /// <c>(EscalatedAtUtc, OccurrenceId)</c>, at most <paramref name="limit"/> of them, in that order. The initial reconciliation asks for
    /// <c>[, cutoff)</c>, the periodic one for <c>[cutoff − margin, now − margin)</c> and the backup pass for no bound, each from its own checkpoint.
    /// </summary>
    /// <remarks>
    /// A page reads what is committed when it runs. A row committed ahead of the cursor is in a later page; one committed behind it (its
    /// <c>EscalatedAtUtc</c> is taken before its commit) is not in this pass: the next one, which starts again, reads it (RN-025). A row resolved, moved or
    /// opened again between two pages is read as it is then: a resolved one is left out, a moved one keeps its place (its occurrence and its escalation
    /// stay), and one opened again is another occurrence, not escalated.
    /// </remarks>
    /// <param name="escalated">
    /// The window on <c>EscalatedAtUtc</c>: its start included and its end left out; an interval without a start or an end has no bound there.
    /// </param>
    /// <param name="after">The checkpoint (the <see cref="EscalatedOccurrence.Position"/> of the last occurrence processed); null to start at the beginning.</param>
    /// <param name="limit">How many occurrences the page reads, from 1 to <see cref="EscalatedOccurrencePage.MaxLimit"/>.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentOutOfRangeException">The limit is out of its range.</exception>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<EscalatedOccurrencePage> ListEscalatedOccurrencesAsync(
        Interval escalated,
        EscalatedOccurrenceCursor? after,
        int limit,
        CancellationToken cancellationToken);

    /// <summary>
    /// Whether <paramref name="occurrence"/> is still an open and escalated occurrence of a missing punch of the tenant, for Notifications to revalidate
    /// its notice before it delivers it (RN-025; BLK-F1-017 part 17d-3c): open, with the occurrence as its row carries it now (also after a move of the
    /// row, which keeps it), or closed (resolved, opened again as another occurrence, deleted because it no longer stands, or unknown).
    /// </summary>
    /// <param name="occurrence">The occurrence (<c>OccurrenceId</c>, the key of the notice).</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="InvalidOperationException">There is no tenant in the scope.</exception>
    ValueTask<EscalatedOccurrenceState> GetEscalatedOccurrenceAsync(Guid occurrence, CancellationToken cancellationToken);
}
