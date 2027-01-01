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
/// <para>
/// Read only, in the tenant of the scope (row-level security and the tenant filter of EF). The answer separates what is proved from what is not
/// (recomendación técnica del asistente autorizado por Eduardo, comentario 8270445382 de #606; <c>SUPUESTO</c> 260 of the note of BLK-F2-004): an
/// approver that is no worker of the tenant (an id of nobody, or of another tenant, answered alike) or whose placements cannot be read coherently is
/// <see cref="ApproverCalendarStatus.Unknown"/>, with no days, no zone and no hours; only a worker of the tenant has days, and only a day proved to be
/// before their hire, after their termination or in a real gap between adscriptions is <see cref="ApproverDayKind.NotPlaced"/>. A failure of the
/// query is thrown, never turned into days.
/// </para>
/// <para>
/// What a caller does with a day without hours of its own (<see cref="ApproverDayKind.Unscheduled"/> and <see cref="ApproverDayKind.NotPlaced"/>: the
/// fallback of <c>Approval.fallback_business_hours</c>, 03 §12.3 and S-18) is for the caller, not for this contract; an
/// <see cref="ApproverCalendarStatus.Unknown"/> answer is never a reason for that fallback, nor for a due date.
/// </para>
/// </remarks>
public interface IApproverCalendar
{
    /// <summary>
    /// The days of <paramref name="approver"/> from <paramref name="first"/> to <paramref name="last"/>, both included, one per date and in order; or
    /// <see cref="ApproverCalendarResult.Unknown"/> when the approver is not a worker of the tenant or their placements are not coherent.
    /// </summary>
    /// <param name="approver">The approver, a worker of the tenant (their <c>Employee</c>).</param>
    /// <param name="first">The first day.</param>
    /// <param name="last">The last day; at most <see cref="ApproverCalendarLimits.MaxDays"/> days in all.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="last"/> before <paramref name="first"/>, or more than the most days of one call.</exception>
    /// <remarks>Any failure of the reading (the database, a query) is thrown as it is.</remarks>
    ValueTask<ApproverCalendarResult> GetDaysAsync(EmployeeId approver, LocalDate first, LocalDate last, CancellationToken cancellationToken);
}

/// <summary>Whether the calendar of the approver is proved (<see cref="IApproverCalendar.GetDaysAsync"/>).</summary>
public enum ApproverCalendarStatus
{
    /// <summary>
    /// Not proved: the approver is no worker of the tenant (an id of nobody or of another tenant, alike), or their placements or their effective days
    /// do not agree. No days: a caller neither applies a fallback nor fixes a due date on it.
    /// </summary>
    Unknown,

    /// <summary>A worker of the tenant, with one day per date of the range.</summary>
    Known,
}

/// <summary>The answer of <see cref="IApproverCalendar.GetDaysAsync"/>: proved with its days, or unknown without any.</summary>
public sealed record ApproverCalendarResult
{
    private ApproverCalendarResult(ApproverCalendarStatus status, IReadOnlyList<ApproverDay> days)
    {
        Status = status;
        Days = days;
    }

    /// <summary>The answer that proves nothing: no days, no zone, no hours. The same for an id of nobody and for one of another tenant.</summary>
    public static ApproverCalendarResult Unknown { get; } = new(ApproverCalendarStatus.Unknown, []);

    /// <summary>Whether it is proved.</summary>
    public ApproverCalendarStatus Status { get; }

    /// <summary>One day per date of the range, in order, when <see cref="ApproverCalendarStatus.Known"/>; empty when unknown.</summary>
    public IReadOnlyList<ApproverDay> Days { get; }

    /// <summary>The proved calendar of a worker of the tenant.</summary>
    /// <param name="days">One day per date of the range, in order; never empty.</param>
    /// <exception cref="ArgumentException">No days.</exception>
    public static ApproverCalendarResult Known(IReadOnlyList<ApproverDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        if (days.Count == 0 || days.Any(static day => day is null))
        {
            throw new ArgumentException("A proved calendar has one day per date of its range.", nameof(days));
        }

        return new ApproverCalendarResult(ApproverCalendarStatus.Known, days);
    }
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
    /// The approver, a worker of the tenant, is proved not placed that day: before their hire, after their termination, or in a real gap between two
    /// adscriptions (no labour relation or no adscription in force). No zone and no hours of their own. Never said of an approver who is no worker of
    /// the tenant: that is <see cref="ApproverCalendarStatus.Unknown"/>.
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
