using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Workdays;

/// <summary>A day of a worker, with what the engine needs to calculate the workdays of that date (RN-002, RN-040, RN-140, RN-168, RN-241).</summary>
/// <param name="Date">The date.</param>
/// <param name="Zone">Its reference zone (RN-002), already resolved.</param>
/// <param name="Scheduled">Its scheduled hours as UTC instants (RN-003); null on a day without them (rest, holiday or "sin horario", RN-044).</param>
/// <param name="PlannedBreaks">The breaks of its schedule, already placed in instants (RN-026); empty without a schedule.</param>
/// <param name="Kind">Its kind (RN-041).</param>
/// <param name="IsHoliday">Whether a mandatory rest day applies (RN-048).</param>
/// <param name="DesignatedToWork">Whether the worker is designated to work on that holiday (art. 75).</param>
/// <param name="ScheduleVersionId">The version of the template that governs the day (<c>ScheduleVersionId</c>); null without one.</param>
/// <param name="WorkMode">Its work mode (RN-140).</param>
/// <param name="UnderSixteen">Whether the worker is under 16 on that date (RN-046, RN-051): <c>L_d</c> is at most <c>minors_u16_daily_max_hours</c>.</param>
/// <param name="UnderEighteen">
/// Whether the worker is under 18 on that date (RN-051; every worker under 16 is): known to the engine for the overtime of a minor (RN-084,
/// <c>MinorOvertime</c>), which BLK-F2-011 classifies.
/// </param>
/// <param name="Exempt">Whether a total exemption from the register applies to the worker on that date (RN-241).</param>
/// <param name="Agreement">
/// The acceptances by the worker of the agreement of register of the employer of their labour relation in force on that date (RN-168): a workday of the
/// date is tied to the version in force at its first punch, and without one it carries <c>NoAgreement</c>.
/// </param>
/// <param name="PreauthorizedOvertime">The overtime authorized beforehand that day, in instants (RN-027 <c>EarlyExcl_d</c>; empty until BLK-F2-011).</param>
internal sealed record WorkdayDay(
    LocalDate Date,
    DateTimeZone Zone,
    ScheduledHours? Scheduled,
    IReadOnlyList<PlannedBreak> PlannedBreaks,
    DayKind Kind,
    bool IsHoliday,
    bool DesignatedToWork,
    Guid? ScheduleVersionId,
    DayMode WorkMode,
    bool UnderSixteen,
    bool UnderEighteen,
    bool Exempt,
    AgreementAcceptanceHistory Agreement,
    IReadOnlyList<Interval> PreauthorizedOvertime);

/// <summary>What the engine calculates from: the punches of a worker, the days around them and the instant of the calculation.</summary>
/// <param name="Punches">The punches with their value in force (RN-162), in any order. The first one does not continue a workday from before.</param>
/// <param name="Days">Consecutive days, with one more on each side of the local dates of the punches (RN-004).</param>
/// <param name="AsOf">
/// The instant of the calculation: a workday without its exit whose deadline (RN-005) is later is still <c>Open</c>, without <c>MissingPunch</c>.
/// The engine has no clock; the caller gives it (BLK-F1-017).
/// </param>
internal sealed record WorkdayInputs(IReadOnlyList<WorkdayPunch> Punches, IReadOnlyList<WorkdayDay> Days, Instant AsOf);

/// <summary>The values in force for the worker (the legal set of the date and the policies), never constants.</summary>
/// <param name="Grouping">RN-004, RN-005 and RN-023 (<c>Attendance</c> policies).</param>
/// <param name="WorkedTime">RN-026 and RN-027 (<c>Attendance</c> policies).</param>
/// <param name="Night">The night window (<c>L.shift_window.night</c>, RN-045).</param>
/// <param name="MixedNightThreshold"><c>L.mixed_night_threshold_hours</c> (RN-045).</param>
/// <param name="DailyMaxDay"><c>L.daily_max_hours.day</c> (RN-046).</param>
/// <param name="DailyMaxNight"><c>L.daily_max_hours.night</c> (RN-046).</param>
/// <param name="DailyMaxMixed"><c>L.daily_max_hours.mixed</c> (RN-046).</param>
/// <param name="MinorsUnder16DailyMax"><c>L.minors_u16_daily_max_hours</c> (RN-046).</param>
/// <param name="CompanyDailyMax">A lower daily limit the company sets (RN-046, level M); null without one.</param>
internal sealed record WorkdayRuleSet(
    WorkdayGroupingRules Grouping,
    WorkedTimeRules WorkedTime,
    NightWindow Night,
    Duration MixedNightThreshold,
    Duration DailyMaxDay,
    Duration DailyMaxNight,
    Duration DailyMaxMixed,
    Duration MinorsUnder16DailyMax,
    Duration? CompanyDailyMax);

/// <summary>The combinable flags of a workday (RN-031). They are always exported.</summary>
[Flags]
internal enum WorkdayFlags
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>Without its exit and before its deadline (RN-005).</summary>
    Open = 1,

    /// <summary>Some <c>MissingPunch</c> stands (RN-025).</summary>
    Incomplete = 2,

    /// <summary>
    /// Some punch is "en revisión", or out of sequence and so on its way to it (RN-022, RN-030), or some <c>BreakStart</c> without its type is pending
    /// classification (RN-026 "Pausa sin clasificar"): open, shorter than a minute or excluded as early arrival too, so not <c>ProvisionalMinutes &gt; 0</c>.
    /// <c>SUPUESTO</c> (RN-031, part 16a of the alignment of BLK-F1-016, until 03 formalizes it): the break changes neither the status of its punch nor a
    /// signal; <see cref="UnclassifiedBreakPending"/> says that cause apart.
    /// </summary>
    Provisional = 4,

    /// <summary>Some value is corrected (RN-162).</summary>
    Corrected = 8,

    /// <summary>Some value was resolved by the employer (<c>EmployerResolved</c>, RN-162).</summary>
    Disputed = 16,

    /// <summary>It changed after the close of its period. The engine never sets it: whoever stores the workday compares with the closed one (BLK-F1-017).</summary>
    PostClose = 32,

    /// <summary>The worker has no accepted agreement of register on that date (RN-168).</summary>
    NoAgreement = 64,

    /// <summary>A total exemption applies (RN-241).</summary>
    Exempt = 128,

    /// <summary>
    /// The cause of <see cref="Provisional"/> of a <c>BreakStart</c> without its type pending classification (RN-026 "Pausa sin clasificar"; the name of
    /// the review of PR #565, part 16b of the alignment of BLK-F1-016): set with it, never instead of its other causes. <c>SUPUESTO</c> until 03 RN-031
    /// names it.
    /// </summary>
    UnclassifiedBreakPending = 256,
}

/// <summary>
/// A workday as the engine calculates it: the columns of 06 ENT-WorkdayRecord that do not depend on lateness, absences or overtime, the flags of
/// Sunday, rest day and holiday of RN-049 included (BLK-F2-003 part 3j).
/// </summary>
/// <param name="WorkdayDate">Its date (RN-004).</param>
/// <param name="Ordinal">Its place among the workdays of its date; above 1, <c>DoubleShift</c> (RN-005).</param>
/// <param name="ReferenceZone">Its zone, fixed by its first punch (RN-002, RN-003).</param>
/// <param name="WorkMode">The work mode of its date (RN-140).</param>
/// <param name="DayKind">The kind of its date (RN-041).</param>
/// <param name="IsHoliday">Whether a mandatory rest day applies on its date.</param>
/// <param name="IsDesignatedToWork">Whether the worker is designated to work on that holiday.</param>
/// <param name="WorkdayType">The classification that governs (RN-045): that of the schedule when the workday has one; the real one otherwise.</param>
/// <param name="Actual">The real classification of the effective intervals (<c>ActualWorkdayType</c>, with its night time; INV-07).</param>
/// <param name="ScheduleVersionId">The version of the template of its schedule; null when it has none.</param>
/// <param name="Scheduled">The scheduled hours it took (RN-004); null when it has none.</param>
/// <param name="Time">Its hours worked (RN-026, RN-027).</param>
/// <param name="DailyLimit"><c>L_d</c> (RN-046).</param>
/// <param name="Flags">Its flags (RN-031).</param>
/// <param name="AgreementVersionId">
/// The version of the agreement of register the workday is tied to (<c>AgreementVersionId</c>, RN-168): the one in force for the worker at its first
/// punch; null without one, and then the workday carries <c>NoAgreement</c>.
/// </param>
/// <param name="Punches">Every punch of the workday in the order of RN-021, the ones out of sequence included (P-4): whoever stores the workday links them.</param>
/// <param name="Invalidated">The invalidated punches that fall in the workday, in the order of RN-021: they do not count (RN-020), but their correction
/// marks it (<c>Corrected</c>, <c>Disputed</c>).</param>
/// <param name="Segments">Its segments, with their breaks (RN-022).</param>
/// <param name="Anomalies">Its anomalies, without the <c>MissingPunch</c> of an open or exempt workday.</param>
internal sealed record WorkdayResult(
    LocalDate WorkdayDate,
    int Ordinal,
    DateTimeZone ReferenceZone,
    DayMode WorkMode,
    DayKind DayKind,
    bool IsHoliday,
    bool IsDesignatedToWork,
    WorkdayType WorkdayType,
    WorkdayClassification Actual,
    Guid? ScheduleVersionId,
    ScheduledHours? Scheduled,
    WorkedTime Time,
    Duration DailyLimit,
    WorkdayFlags Flags,
    Guid? AgreementVersionId,
    IReadOnlyList<WorkdayPunch> Punches,
    IReadOnlyList<WorkdayPunch> Invalidated,
    IReadOnlyList<WorkSegment> Segments,
    IReadOnlyList<PairingAnomaly> Anomalies)
{
    /// <summary><c>ActualWorkdayType</c>.</summary>
    public WorkdayType ActualWorkdayType => Actual.Type;

    /// <summary><c>DoubleShift</c>.</summary>
    public bool DoubleShift => Ordinal > 1;

    /// <summary>
    /// While the workday is open, its deadline (RN-005: <c>min(scheduled end + missing_clockout_grace_hours, ClockIn + open_workday_max_hours)</c>): from
    /// it on, without its exit, it lacks it (RN-025 a). Null when it is not open. Whoever stores the workday keeps it, so that once the deadline passes
    /// the workday is calculated again even if no input changed (<c>MissingPunchDetectionJob</c>, BLK-F1-017 part 17d-2).
    /// </summary>
    public Instant? OpenUntil { get; init; }

    /// <summary><c>ExpectedStartUtc</c>.</summary>
    public Instant? ExpectedStart => Scheduled?.ExpectedStart;

    /// <summary><c>ExpectedEndOrdinaryUtc</c>: the end of the last scheduled segment; none for a flexible day, which has no early exit (RN-060).</summary>
    public Instant? ExpectedEndOrdinary => Scheduled?.ExpectedEndOrdinary;

    /// <summary><c>FirstClockInUtc</c>: the entry of its first segment.</summary>
    public Instant? FirstClockIn => Segments.Count == 0 ? null : Segments[0].Start.At;

    /// <summary><c>LastClockOutUtc</c>: the exit of its last closed segment.</summary>
    public Instant? LastClockOut => Segments.LastOrDefault(static segment => segment.IsClosed)?.End!.At;

    /// <summary><c>ScheduledMinutes</c> (<c>S_d</c>): zero without a schedule.</summary>
    public int ScheduledMinutes => Scheduled is null ? 0 : WorkdayMinutes.Of(Scheduled.Scheduled);

    /// <summary><c>L_d</c> in minutes.</summary>
    public int DailyLimitMinutes => WorkdayMinutes.Of(DailyLimit);

    /// <summary>
    /// <c>SundayWork</c> (RN-049; 06 <c>IsSundayWork</c>; BLK-F2-003 part 3j): the workday has <c>W_d &gt; 0</c> and its <see cref="WorkdayDate"/> is a
    /// Sunday, whatever its kind: a Sunday of the schedule too (RF-HEX-007 CA2). The premium goes to the date of the workday
    /// (<c>premium_day_attribution = workday_date</c>, the only value the catalogue admits; <c>SUPUESTO</c> 98 of the note): a night workday of Saturday
    /// that ends on Sunday is not one, and one of Sunday that ends on Monday is. The minutes by calendar date stay in <c>CalendarSplitJson</c>.
    /// </summary>
    public bool IsSundayWork => Worked && WorkdayDate.DayOfWeek == IsoDayOfWeek.Sunday;

    /// <summary>
    /// <c>RestDayWorkMinutes = min(W_d, L_d)</c> on a <see cref="DayKind.RestDay"/> (RN-049; art. 73), a holiday that falls on it included (RN-041:
    /// it stays a rest day with <see cref="IsHoliday"/>; <c>SUPUESTO</c> 100); zero on any other kind. What exceeds <c>L_d</c> is overtime (RN-080,
    /// BLK-F2-011).
    /// </summary>
    public int RestDayWorkMinutes => DayKind == DayKind.RestDay ? PremiumMinutes : 0;

    /// <summary>
    /// <c>HolidayWorkMinutes = min(W_d, L_d)</c> on a <see cref="DayKind.Holiday"/> (RN-049; art. 75), designated to work or not (CP-19 (a)); zero on any
    /// other kind. Work on a holiday without designation is also the alert <c>HolidayWorkWithoutDesignation</c>, which BLK-F2-011 keeps.
    /// </summary>
    public int HolidayWorkMinutes => DayKind == DayKind.Holiday ? PremiumMinutes : 0;

    /// <summary>
    /// <c>W_d &gt; 0</c> in whole minutes (03 §0.1; <c>SUPUESTO</c> 99): a workday with less than a minute of effective time carries no premium.
    /// </summary>
    private bool Worked => Time.EffectiveMinutes > 0;

    /// <summary><c>min(W_d, L_d)</c> in whole minutes: the floor of each is taken once, and the floor of the smaller is the smaller of the floors.</summary>
    private int PremiumMinutes => Math.Min(Time.EffectiveMinutes, DailyLimitMinutes);
}

/// <summary>
/// The calculation of the workdays of a worker (10 BLK-F1-016): pure, without I/O, clock or database. Groups the punches into workdays (RN-004, RN-005),
/// pairs them (RN-020…RN-024), computes their hours worked (RN-026, RN-027), classifies them (RN-045), gives their daily limit (RN-046), their flags
/// (RN-030, RN-031, RN-241) and those of Sunday, rest day and holiday (RN-049, BLK-F2-003 part 3j). It does not calculate lateness, absences or overtime
/// (BLK-F2-005, BLK-F2-010, BLK-F2-011).
/// </summary>
internal static class WorkdayCalculator
{
    /// <summary>Calculates every workday of the punches, in order.</summary>
    /// <exception cref="ArgumentException">The inputs or the values are not valid (see <see cref="WorkdayGrouping.Group"/> and <see cref="WorkedTimeCalculator.Compute"/>).</exception>
    public static IReadOnlyList<WorkdayResult> Calculate(WorkdayInputs inputs, WorkdayRuleSet ruleSet)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(ruleSet);
        ArgumentNullException.ThrowIfNull(inputs.Days);
        ArgumentNullException.ThrowIfNull(ruleSet.Night);
        if (ruleSet.DailyMaxDay <= Duration.Zero || ruleSet.DailyMaxNight <= Duration.Zero || ruleSet.DailyMaxMixed <= Duration.Zero
            || ruleSet.MinorsUnder16DailyMax <= Duration.Zero || ruleSet.CompanyDailyMax <= Duration.Zero || ruleSet.MixedNightThreshold <= Duration.Zero)
        {
            throw new ArgumentException("The daily limits and the threshold of a mixed workday are positive.", nameof(ruleSet));
        }

        var days = new Dictionary<LocalDate, WorkdayDay>();
        foreach (var day in inputs.Days)
        {
            ArgumentNullException.ThrowIfNull(day, nameof(inputs));
            if (!days.TryAdd(day.Date, day))
            {
                throw new ArgumentException("Each day appears once.", nameof(inputs));
            }
        }

        var calendar = WorkdayCalendar.Of(inputs.Days.Select(static day => new CalendarDay(day.Date, day.Zone, day.Scheduled)));
        var groups = WorkdayGrouping.Group(inputs.Punches, calendar, ruleSet.Grouping);
        var invalidated = Invalidated(inputs.Punches, groups, ruleSet.Grouping.OpenWorkdayMax);
        return [.. groups.Select((group, index) => Result(group, invalidated[index], days[group.WorkdayDate], inputs.AsOf, ruleSet))];
    }

    /// <summary>
    /// The table of states of 03 (<c>InvalidatePunch</c> → "recálculo; <c>Disputed</c> si <c>EmployerResolved</c>") and RN-031: an invalidated punch no
    /// longer counts (RN-020), but it stays with the workday it falls in, so that its correction still marks it. That is the workday that contains it
    /// between its first and its last punch or, if none does, the nearest one up to <c>open_workday_max_hours</c> (on a tie, the earlier one). Further
    /// away it belongs to none.
    /// </summary>
    private static List<WorkdayPunch>[] Invalidated(IEnumerable<WorkdayPunch> punches, IReadOnlyList<WorkdayGroup> groups, Duration reach)
    {
        var invalidated = groups.Select(static _ => new List<WorkdayPunch>()).ToArray();
        if (groups.Count == 0)
        {
            return invalidated;
        }

        foreach (var punch in punches.Where(static punch => punch.Status == PunchStatusCode.Invalidated).Order(PunchOrder.Instance))
        {
            // MinBy keeps the first of the nearest ones: the earlier workday on a tie.
            var nearest = Enumerable.Range(0, groups.Count).MinBy(index => Gap(punch.At, groups[index]));
            if (Gap(punch.At, groups[nearest]) <= reach)
            {
                invalidated[nearest].Add(punch);
            }
        }

        return invalidated;
    }

    /// <summary>How far an instant is from a workday: zero between its first and its last punch, which are its earliest and its latest (RN-021).</summary>
    private static Duration Gap(Instant at, WorkdayGroup group)
    {
        var (first, last) = (group.Punches[0].At, group.Punches[^1].At);
        return at < first ? first - at : at > last ? at - last : Duration.Zero;
    }

    private static WorkdayResult Result(WorkdayGroup group, List<WorkdayPunch> invalidated, WorkdayDay day, Instant asOf, WorkdayRuleSet ruleSet)
    {
        // Only the workday that took the shift of its date has its breaks, its expected start and its preauthorized overtime (RN-026, RN-027). The start of
        // its scheduled hours: the band of a flexible day, whose ExpectedStart is LateRef (BLK-F2-003 part 3g, SUPUESTO 45; RF-TUR-004 CA1).
        var plan = group.Scheduled is { } shift
            ? new WorkedTimePlan(day.PlannedBreaks, shift.Segments[0].Start, day.PreauthorizedOvertime)
            : WorkedTimePlan.Unscheduled;
        var time = WorkedTimeCalculator.Compute(group.Pairing, plan, ruleSet.WorkedTime);

        // RN-045: the real classification of what counts, in the zone of the workday; the schedule governs when the workday has one (RN-149: in the zone
        // of the workday too).
        var actual = WorkdayClassifier.Classify(time.EffectiveIntervals, group.ReferenceZone, ruleSet.Night, ruleSet.MixedNightThreshold);
        var type = group.Scheduled is { } scheduled
            ? WorkdayClassifier.Classify(scheduled.Effective, group.ReferenceZone, ruleSet.Night, ruleSet.MixedNightThreshold).Type
            : actual.Type;

        var open = group.OpenUntil is { } deadline && asOf < deadline;
        var anomalies = group.Anomalies.Where(anomaly => anomaly is not MissingPunch missing || !Suppressed(missing, open, day.Exempt)).ToArray();

        var flags = WorkdayFlags.None;
        flags |= open ? WorkdayFlags.Open : WorkdayFlags.None;
        flags |= anomalies.Any(static anomaly => anomaly is MissingPunch) ? WorkdayFlags.Incomplete : WorkdayFlags.None;
        // RN-031 Provisional: a punch under review, one out of sequence, or a BreakStart without its type pending classification (RN-026 "Pausa sin
        // clasificar"; SUPUESTO of part 16a of the alignment): any one of the pairing, open or closed, whatever time it leaves in W_d.
        var unclassified = group.Pairing.Segments.Any(static segment => segment.Breaks.Any(static taken => taken.Start.BreakType is null));
        flags |= group.Punches.Any(static punch => punch.Provisional) || anomalies.Any(static anomaly => anomaly is OutOfSequence) || unclassified
            ? WorkdayFlags.Provisional
            : WorkdayFlags.None;
        flags |= unclassified ? WorkdayFlags.UnclassifiedBreakPending : WorkdayFlags.None;
        // RN-162: a correction marks the workday also when it invalidated the punch (the table of states of 03).
        flags |= group.Punches.Concat(invalidated).Any(static punch => punch.Corrected) ? WorkdayFlags.Corrected : WorkdayFlags.None;
        flags |= group.Punches.Concat(invalidated).Any(static punch => punch.Disputed) ? WorkdayFlags.Disputed : WorkdayFlags.None;
        // RN-168, SUPUESTO: (BLK-F1-020 part 20h) the version in force at the first punch of the workday (RN-021 order) ties it: whoever accepts before
        // punching has it, and an acceptance in the middle of a workday ties only the ones that start after it.
        var agreement = day.Agreement.InForceAt(group.Punches[0].At);
        flags |= agreement is null ? WorkdayFlags.NoAgreement : WorkdayFlags.None;
        flags |= day.Exempt ? WorkdayFlags.Exempt : WorkdayFlags.None;

        return new WorkdayResult(
            group.WorkdayDate,
            group.Ordinal,
            group.ReferenceZone,
            day.WorkMode,
            day.Kind,
            day.IsHoliday,
            day.DesignatedToWork,
            type,
            actual,
            group.Scheduled is null ? null : day.ScheduleVersionId,
            group.Scheduled,
            time,
            DailyLimit(type, day.UnderSixteen, ruleSet),
            flags,
            agreement?.AgreementVersionId,
            group.Punches,
            invalidated,
            group.Pairing.Segments,
            anomalies)
        {
            OpenUntil = open ? group.OpenUntil : null,
        };
    }

    /// <summary>
    /// RN-005: while the workday is open, its missing exit (and the end of its open break) is not missing yet. RN-241: a total exemption has no
    /// <c>MissingPunch</c> at all.
    /// </summary>
    private static bool Suppressed(MissingPunch missing, bool open, bool exempt) =>
        exempt || (open && missing.Missing is PunchTypeCode.ClockOut or PunchTypeCode.BreakEnd);

    /// <summary>RN-046: <c>L_d = L.daily_max_hours[WorkdayType]</c>; under 16, at most <c>L.minors_u16_daily_max_hours</c>; at most the value of the company.</summary>
    private static Duration DailyLimit(WorkdayType type, bool underSixteen, WorkdayRuleSet ruleSet)
    {
        var limit = type switch
        {
            WorkdayType.Day => ruleSet.DailyMaxDay,
            WorkdayType.Night => ruleSet.DailyMaxNight,
            _ => ruleSet.DailyMaxMixed,
        };

        if (underSixteen)
        {
            limit = Duration.Min(limit, ruleSet.MinorsUnder16DailyMax);
        }

        return ruleSet.CompanyDailyMax is { } company ? Duration.Min(limit, company) : limit;
    }
}
