using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>
/// What the day planned for the hours worked (RN-026, RN-027): its breaks, its expected start and the time of overtime authorized before it.
/// </summary>
/// <param name="Breaks">The breaks of the schedule of the day, placed in instants; none without a schedule (RN-044).</param>
/// <param name="ExpectedStart">
/// The start of the first scheduled segment (<c>ExpectedStart</c>); null without a schedule. For a flexible day, the start of its band and not its
/// <c>LateRef</c> (<c>SUPUESTO</c> 45 of BLK-F2-003: RF-TUR-004 CA1 counts the time worked inside the band).
/// </param>
/// <param name="PreauthorizedOvertime">
/// The time covered by overtime authorized beforehand (RN-027 <c>EarlyExcl_d</c>: "no cubierto por extra preautorizada"). Empty until overtime exists
/// (BLK-F2-011).
/// </param>
internal sealed record WorkedTimePlan(IReadOnlyList<PlannedBreak> Breaks, Instant? ExpectedStart, IReadOnlyList<Interval> PreauthorizedOvertime)
{
    /// <summary>A day with no schedule (RN-044): no breaks, no expected start.</summary>
    public static WorkedTimePlan Unscheduled { get; } = new([], null, []);
}

/// <summary>The policies the hours worked depend on (03 §12.3), with the values in force on the date of the workday.</summary>
/// <param name="BreakOverrunGrace"><c>P.Attendance.break_overrun_grace_minutes</c> (0 by default, RN-026).</param>
/// <param name="EarlyArrivalCounts"><c>P.Attendance.early_arrival_counts</c> (true by default, RN-027, RN-071).</param>
internal sealed record WorkedTimeRules(Duration BreakOverrunGrace, bool EarlyArrivalCounts)
{
    /// <summary>The values by default of 03 §12.3.</summary>
    public static WorkedTimeRules Defaults { get; } = new(Duration.Zero, EarlyArrivalCounts: true);
}

/// <summary>A break of the schedule not punched and deducted (RN-026): the part of the segments it takes, from the start of its window.</summary>
/// <param name="Break">The break of the schedule.</param>
/// <param name="Taken">The instants it takes; empty when nobody worked during its window.</param>
internal sealed record DeductedBreak(PlannedBreak Break, IReadOnlyList<Interval> Taken)
{
    /// <summary>The time it deducts: <c>min(ExpectedMinutes, |tramos ∩ Window|)</c>.</summary>
    public Duration Duration => Taken.Aggregate(Duration.Zero, static (total, interval) => total + interval.Duration);
}

/// <summary>
/// A break taken without its type (RN-026 "Pausa sin clasificar"): a <c>BreakStart</c> with <c>BreakType</c> null, which is never refused nor given a
/// type. Until HR classifies it, it is neither deducted from <c>W_d</c> nor credited as a break of any type: its time stays in <c>W_d</c> as provisional,
/// shown apart. It is a calculation pending, not a risk signal nor a change of the status of the punch.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c>: the rule is the owner decision of 28-Dec-2026 (docs PR #563, 03 RN-026 "Pausa sin clasificar"), not merged yet; until then the
/// version of 03 in force has no rule for a break without its type (part 16a of the alignment of BLK-F1-016).
/// </remarks>
/// <param name="BreakStartPunchId">The <c>BreakStart</c> without its type.</param>
/// <param name="Taken">Its interval, from its <c>BreakStart</c> to what closed it; only a closed break of a closed segment is one (P-2).</param>
internal sealed record UnclassifiedBreak(Guid BreakStartPunchId, Interval Taken);

/// <summary>
/// A break of the schedule pending the classification of the breaks without their type that touch its window (RN-026 "Pausa sin clasificar"): neither
/// deducted nor alerted. Reserving it is no confirmed association: it neither approves a type nor proves the break was taken.
/// </summary>
/// <param name="Break">The break of the schedule.</param>
/// <param name="Ordinal">
/// Its place in the breaks of the plan of the day, from 0: the order of the template of its schedule version (<c>ScheduleVersionId</c>), which
/// Scheduling keeps for the date (<c>ScheduledHours.Breaks</c>), so the same version and date give it the same ordinal in every recalculation.
/// </param>
/// <param name="ReservedBy">The <c>BreakStart</c> without its type that reserve it, by their instant and then by their id: never empty.</param>
internal sealed record PendingBreak(PlannedBreak Break, int Ordinal, IReadOnlyList<Guid> ReservedBy);

/// <summary>An alert about the breaks of the day (RN-026). Neither changes <c>W_d</c> by itself: they are incidences, not lateness.</summary>
internal abstract record BreakAlert;

/// <summary>A break of the schedule that must be punched and was not, while the worker was working during its window (RN-026 <c>BreakNotRecorded</c>).</summary>
/// <param name="Break">The break of the schedule.</param>
internal sealed record BreakNotRecorded(PlannedBreak Break) : BreakAlert;

/// <summary>A break that lasted more than its schedule and the grace (RN-026 <c>BreakOverrun</c>): an incidence, not lateness.</summary>
/// <param name="BreakStartPunchId">The <c>BreakStart</c> of the break taken.</param>
/// <param name="Break">The break of the schedule it was matched with.</param>
/// <param name="Over"><c>real − ExpectedMinutes − break_overrun_grace_minutes</c>, more than zero.</param>
internal sealed record BreakOverrun(Guid BreakStartPunchId, PlannedBreak Break, Duration Over) : BreakAlert;

/// <summary>
/// The hours worked of a workday (RN-027), exact. The identity <c>Gross = Effective + NonComputableBreaks + EarlyArrivalExcluded</c> holds on the
/// durations; each count of minutes takes the floor of its own total once (03 §0.1, INV-06), so the minutes may differ by one from that sum. A break
/// without its type is in none of those terms but <c>Effective</c> (or <c>EarlyArrivalExcluded</c>, for its part before the expected start).
/// </summary>
/// <param name="Gross"><c>Gross_d</c>: the closed segments.</param>
/// <param name="ComputableBreaks">The breaks taken with their type that count as time worked.</param>
/// <param name="NonComputableBreaks"><c>NonComp_d</c>: the breaks taken with their type that do not count plus the breaks of the schedule deducted.</param>
/// <param name="EarlyArrivalExcluded"><c>EarlyExcl_d</c>: the time worked before the expected start that does not count (only with
/// <c>early_arrival_counts = false</c>).</param>
/// <param name="Effective"><c>W_d</c> = <c>Gross_d − NonComp_d − EarlyExcl_d</c>.</param>
/// <param name="Provisional">
/// The part of <c>W_d</c> that segments with a punch "en revisión" add (<c>ProvisionalMinutes</c>, RN-030) and that breaks without their type keep
/// (RN-026 "Pausa sin clasificar"), as the union of their instants: never counted twice.
/// </param>
/// <param name="Disputed">The part of <c>W_d</c> that segments with a value resolved by the employer add (<c>DisputedMinutes</c>, RN-162).</param>
/// <param name="UnclassifiedBreaks">The real time of the breaks taken without their type (RN-026 "Pausa sin clasificar"), not deducted nor credited.</param>
/// <param name="EffectiveIntervals">The instants worked that count: the segments minus what does not count. RN-045 classifies them.</param>
/// <param name="Unclassified">The breaks taken without their type, in order.</param>
/// <param name="DeductedBreaks">The breaks of the schedule not punched and deducted, in order.</param>
/// <param name="PendingBreaks">
/// The breaks of the schedule pending classification because a break without its type touches their window (RN-026 "Pausa sin clasificar"), each with
/// its ordinal in the plan and the breaks that reserve it: neither deducted nor alerted, in the order of their windows and then of their ordinals.
/// </param>
/// <param name="Alerts">The alerts about the breaks, in order.</param>
internal sealed record WorkedTime(
    Duration Gross,
    Duration ComputableBreaks,
    Duration NonComputableBreaks,
    Duration EarlyArrivalExcluded,
    Duration Effective,
    Duration Provisional,
    Duration Disputed,
    Duration UnclassifiedBreaks,
    IReadOnlyList<Interval> EffectiveIntervals,
    IReadOnlyList<UnclassifiedBreak> Unclassified,
    IReadOnlyList<DeductedBreak> DeductedBreaks,
    IReadOnlyList<PendingBreak> PendingBreaks,
    IReadOnlyList<BreakAlert> Alerts)
{
    /// <summary><c>GrossMinutes</c>.</summary>
    public int GrossMinutes => WorkdayMinutes.Of(Gross);

    /// <summary><c>ComputableBreakMinutes</c>.</summary>
    public int ComputableBreakMinutes => WorkdayMinutes.Of(ComputableBreaks);

    /// <summary><c>NonComputableBreakMinutes</c>.</summary>
    public int NonComputableBreakMinutes => WorkdayMinutes.Of(NonComputableBreaks);

    /// <summary><c>EarlyArrivalExcludedMinutes</c>.</summary>
    public int EarlyArrivalExcludedMinutes => WorkdayMinutes.Of(EarlyArrivalExcluded);

    /// <summary><c>EffectiveMinutes</c> (<c>W_d</c>).</summary>
    public int EffectiveMinutes => WorkdayMinutes.Of(Effective);

    /// <summary><c>ProvisionalMinutes</c>.</summary>
    public int ProvisionalMinutes => WorkdayMinutes.Of(Provisional);

    /// <summary><c>DisputedMinutes</c>.</summary>
    public int DisputedMinutes => WorkdayMinutes.Of(Disputed);

    /// <summary>The minutes of the breaks without their type (<c>UnclassifiedBreakMinutes</c>, the name proposed for 06 in BLK-F1-016 part 16b).</summary>
    public int UnclassifiedBreakMinutes => WorkdayMinutes.Of(UnclassifiedBreaks);
}
