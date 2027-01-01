using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Scheduling.Contracts.Approvers;

/// <summary>
/// The calendar of an approver (03 RN-203 "Calendario de quien espera"; BLK-F2-004 part 4j-1): the only thing the approval engine of Requests reads of
/// Scheduling (ADR-020 §2, "calendario del aprobador", resolution of the owner of <c>PA-F2-004-4</c>; 05 §3.4). It takes the approver and a range of
/// days and gives, for each day, their business hours in their IANA zone without the holidays that apply to them (RN-048). It gives nothing of the
/// subject of a step, nor the work mode, the assignment, the template or the breaks of the approver: only what the business clock of RN-203 counts.
/// </summary>
/// <remarks>
/// Read only, in the tenant of the scope (row-level security and the tenant filter of EF): an approver of another tenant, or an id that is no worker of
/// it, is <see cref="ApproverDayKind.NotPlaced"/> every day. What a caller does with a day without hours of its own (<see cref="ApproverDayKind.Unscheduled"/>
/// and <see cref="ApproverDayKind.NotPlaced"/>: the fallback of <c>Approval.fallback_business_hours</c>, 03 §12.3 and S-18) is for the caller, not for
/// this contract.
/// </remarks>
public interface IApproverCalendar
{
    /// <summary>
    /// The days of <paramref name="approver"/> from <paramref name="first"/> to <paramref name="last"/>, both included, one per date and in order.
    /// </summary>
    /// <param name="approver">The approver, a worker of the tenant (their <c>Employee</c>).</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day; at most <see cref="ApproverCalendarLimits.MaxDays"/> days in all.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="last"/> before <paramref name="first"/>, or more than the most days of one call.</exception>
    ValueTask<IReadOnlyList<ApproverDay>> GetDaysAsync(EmployeeId approver, LocalDate first, LocalDate last, CancellationToken cancellationToken);
}

/// <summary>The bounds of one call to <see cref="IApproverCalendar.GetDaysAsync"/>.</summary>
public static class ApproverCalendarLimits
{
    /// <summary>The most days one call gives: a leap year, as the effective schedule of Scheduling resolves at once.</summary>
    public const int MaxDays = 366;
}

/// <summary>What a day of the approver is for the business clock of RN-203.</summary>
public enum ApproverDayKind
{
    /// <summary>
    /// The approver is not placed that day (no labour relation or no adscription in force, or no worker of the tenant): no zone and no hours of their
    /// own.
    /// </summary>
    NotPlaced,

    /// <summary>
    /// "Sin horario" (RN-044): no change of shift and no assignment govern the day, or the template assigned is <c>Unscheduled</c>. The approver has a
    /// zone but no hours of their own, and no holiday applies that day.
    /// </summary>
    Unscheduled,

    /// <summary>A day of their schedule with hours that count (<see cref="ApproverDay.Hours"/>).</summary>
    Working,

    /// <summary>A day of their schedule without hours: a free day or the weekly rest (RN-041).</summary>
    Off,

    /// <summary>
    /// A mandatory rest day that applies to the approver (RN-048: national, or of their employer or their work site in force that day), whatever their
    /// schedule says: no hours count (RN-203, "sin los festivos que le aplican").
    /// </summary>
    Holiday,
}

/// <summary>A day of the calendar of an approver.</summary>
/// <param name="Date">The day, in the zone of the approver.</param>
/// <param name="Kind">What it is for the business clock.</param>
/// <param name="TimeZone">The IANA name of the zone of the approver that day (tzdb); null only when <see cref="ApproverDayKind.NotPlaced"/>.</param>
/// <param name="Hours">
/// The hours that count, as UTC instants in order: the segments of the schedule minus the breaks that do not count (RN-026, RN-203: "sin las pausas no
/// computables"); empty unless <see cref="ApproverDayKind.Working"/>. The hours of a day may touch, or with a shift over midnight overlap, those of the
/// next one: the caller merges them.
/// </param>
public sealed record ApproverDay(LocalDate Date, ApproverDayKind Kind, string? TimeZone, IReadOnlyList<Interval> Hours);
