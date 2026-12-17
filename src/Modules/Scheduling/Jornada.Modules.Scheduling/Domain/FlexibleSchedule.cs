using System.Collections.Frozen;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// A flexible schedule (a <c>WorkSchedule</c> of kind <c>Flexible</c>; RN-043, RF-TUR-004): a band of entry <c>[BandStart, BandEnd]</c>, optional core hours
/// <c>[CoreStart, CoreEnd]</c>, a daily target <c>T_d</c> or a weekly one <c>T_w</c>, the days of the week worked and their breaks. It is <c>flex</c> of
/// <c>DefinitionJson</c> (06 ENT-WorkScheduleVersion), read by <see cref="FlexibleScheduleJson.Parse"/>. It holds no date and no zone: <see cref="Resolve"/>
/// gives them. It has no early exit (RN-043; RN-060: no <c>ExpectedEndOrdinary</c>), only a shortfall of hours.
/// </summary>
/// <remarks>
/// <c>PREGUNTA ABIERTA (PA-F2-003-3)</c>, conservative choice of the note of the block (<c>SUPUESTO</c> 10 and 22 to 27):
/// <list type="bullet">
/// <item>Hours are wall-clock minutes from the midnight of the day (<see cref="WallSpan"/>): the band ends at its first occurrence after it starts, so it may
/// cross midnight, and lasts less than 24 hours.</item>
/// <item>Core hours have a start and an end, or neither (RN-043 names an interval). They start within the band (<c>BandStart ≤ CoreStart ≤ BandEnd</c>), so an
/// entry after the band is always late (RF-TUR-004: "retardo solo si entra después del fin de la banda o de las horas núcleo").</item>
/// <item>Exactly one target, in whole minutes: <c>T_d</c> from 1 minute to 24 hours, <c>T_w</c> from 1 minute to 7 days.</item>
/// <item>The breaks are the same every day worked and are those of a day of a template (<see cref="ScheduledBreak"/>, RN-026). The daily target plus the
/// breaks that do not count lasts at most 24 hours.</item>
/// </list>
/// </remarks>
internal sealed record FlexibleSchedule
{
    /// <summary>The longest daily target: a day of the wall clock (a fact of the calendar, not a legal value).</summary>
    public static readonly Duration MaxDailyTarget = Duration.FromMinutes(ScheduleDefinitionJson.MinutesPerDay);

    /// <summary>The longest weekly target: a week of the wall clock (a fact of the calendar, not a legal value).</summary>
    public static readonly Duration MaxWeeklyTarget = Duration.FromMinutes(7 * ScheduleDefinitionJson.MinutesPerDay);

    /// <summary>A flexible schedule; <see cref="FlexibleScheduleJson.Parse"/> says in Spanish what each refusal here is about.</summary>
    /// <param name="band">The band of entry, from its first minute to the minute it closes.</param>
    /// <param name="core">The core hours; null without them.</param>
    /// <param name="dailyTarget"><c>T_d</c>; null with a weekly target.</param>
    /// <param name="weeklyTarget"><c>T_w</c>; null with a daily target.</param>
    /// <param name="days">The days of the week worked, at least one.</param>
    /// <param name="breaks">The breaks of each day worked.</param>
    public FlexibleSchedule(
        WallSpan band, WallSpan? core, Duration? dailyTarget, Duration? weeklyTarget, IEnumerable<IsoDayOfWeek> days, IReadOnlyList<ScheduledBreak> breaks)
    {
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(breaks);
        if (band.Start is < 0 or >= ScheduleDefinitionJson.MinutesPerDay || band.End <= band.Start || band.End >= band.Start + ScheduleDefinitionJson.MinutesPerDay)
        {
            throw new ArgumentOutOfRangeException(nameof(band), band, "The band starts within its day and lasts less than 24 hours.");
        }

        if (core is { } hours
            && (hours.Start < band.Start || hours.Start > band.End || hours.End <= hours.Start || hours.End >= hours.Start + ScheduleDefinitionJson.MinutesPerDay))
        {
            throw new ArgumentOutOfRangeException(nameof(core), core, "The core hours start within the band and last less than 24 hours.");
        }

        if ((dailyTarget is null) == (weeklyTarget is null))
        {
            throw new ArgumentException("A flexible schedule has exactly one target, daily or weekly.", nameof(dailyTarget));
        }

        CheckTarget(dailyTarget, MaxDailyTarget, nameof(dailyTarget));
        CheckTarget(weeklyTarget, MaxWeeklyTarget, nameof(weeklyTarget));
        var worked = days.ToFrozenSet();
        if (worked.Count == 0 || worked.Any(static day => day is < IsoDayOfWeek.Monday or > IsoDayOfWeek.Sunday))
        {
            throw new ArgumentException("A flexible schedule works at least one day of the week, and only days of the week.", nameof(days));
        }

        if (breaks.Count > ScheduleDefinitionJson.MaxBreaksPerDay)
        {
            throw new ArgumentOutOfRangeException(nameof(breaks), breaks.Count, $"A day has at most {ScheduleDefinitionJson.MaxBreaksPerDay} breaks.");
        }

        if ((dailyTarget ?? Duration.Zero) + NotCounted(breaks) > MaxDailyTarget)
        {
            throw new ArgumentException("The daily target and the breaks that do not count last at most 24 hours.", nameof(breaks));
        }

        Band = band;
        Core = core;
        DailyTarget = dailyTarget;
        WeeklyTarget = weeklyTarget;
        Days = worked;
        Breaks = [.. breaks];
    }

    /// <summary>The band of entry <c>[BandStart, BandEnd]</c> (<c>bandStart</c>, <c>bandEnd</c>).</summary>
    public WallSpan Band { get; }

    /// <summary>The core hours <c>[CoreStart, CoreEnd]</c> (<c>coreStart</c>, <c>coreEnd</c>); null without them.</summary>
    public WallSpan? Core { get; }

    /// <summary>The daily target <c>T_d</c> (<c>targetDailyMinutes</c>); null with a weekly target.</summary>
    public Duration? DailyTarget { get; }

    /// <summary>The weekly target <c>T_w</c> (<c>targetWeeklyMinutes</c>); null with a daily target. RN-081 caps the ordinary week with it.</summary>
    public Duration? WeeklyTarget { get; }

    /// <summary>The days of the week worked (<c>days</c>); the others are free (RN-041).</summary>
    public FrozenSet<IsoDayOfWeek> Days { get; }

    /// <summary>The breaks of each day worked (<c>breaks</c>), in their order.</summary>
    public IReadOnlyList<ScheduledBreak> Breaks { get; }

    /// <summary>
    /// <c>LateRef = CoreStart ?? BandEnd</c> (RN-043), as a wall-clock minute from the midnight of the day: the reference of lateness (RN-061) and the
    /// <c>ExpectedStart</c> of a flexible day (RN-060).
    /// </summary>
    public int LateRef => Core is { } core ? core.Start : Band.End;

    /// <summary>
    /// The kind of a day of the week without holidays (RN-041), as for a weekly template (<see cref="ScheduleDefinition.KindOf"/>): a day worked is a
    /// <see cref="DayKind.Workday"/>; of the free days, <paramref name="restDaysPerWeek"/> are designated rest (<see cref="RestDays"/>) and the others are
    /// <see cref="DayKind.NonWorkingDay"/>.
    /// </summary>
    public DayKind KindOf(IsoDayOfWeek day, IsoDayOfWeek weekStart, int restDaysPerWeek) =>
        Days.Contains(day) ? DayKind.Workday
        : RestDays(weekStart, restDaysPerWeek).Contains(day) ? DayKind.RestDay
        : DayKind.NonWorkingDay;

    /// <summary>The designated rest days of a week (RN-041, art. 69 and 71), with the rule of a weekly template (<see cref="WeeklyRest.OfWeek"/>).</summary>
    public IReadOnlyList<IsoDayOfWeek> RestDays(IsoDayOfWeek weekStart, int restDaysPerWeek) => WeeklyRest.OfWeek(weekStart, restDaysPerWeek, Days.Contains);

    /// <summary>
    /// A day worked on a date and in a reference zone (RN-040, RN-043, RN-045, RN-046):
    /// <list type="bullet">
    /// <item><c>ExpectedStart = LateRef</c> (RN-060), converted as RN-003 says.</item>
    /// <item>The day is classified with the art. 60 (RN-045) on the shortest interval that starts at <c>BandStart</c> (RN-003) and holds, in real time, the
    /// daily target once the breaks that do not count are deducted from their windows as RN-026 does (<see cref="DayDefinition.ResolveSegments"/>). A break
    /// deducts only the part of its window inside the interval, so one whose window falls after the target is reached, or partly after it, lengthens the
    /// interval only by what it deducts (<see cref="EndOf"/>). <c>SUPUESTO</c> 10: the scheduled day is classified before the real hour is known, from the
    /// first minute of the band.</item>
    /// <item><c>SUPUESTO</c> 24: with a weekly target the interval lasts the longest daily maximum of <paramref name="limits"/> instead of <c>T_d</c>. A
    /// longer interval from the same start only adds night minutes, so no day of <c>L_d</c> or less from that start is of a stricter type, and the type does
    /// not depend on the <c>L_d</c> it decides.</item>
    /// <item><c>S_d</c> (RN-043, for RN-080): <c>T_d</c> with a daily target; with a weekly one, <c>L_d</c> of RN-046: the daily maximum of the type in
    /// <paramref name="limits"/> and, for a worker under 16 that day, at most <paramref name="under16DailyMax"/>.</item>
    /// </list>
    /// </summary>
    /// <param name="date">The day (<c>WorkdayDate</c>).</param>
    /// <param name="zone">The reference zone (RN-002).</param>
    /// <param name="limits">The legal values in force on the day (the night window and the threshold of RN-045, the daily maxima of art. 61).</param>
    /// <param name="under16DailyMax">
    /// <c>minors_u16_daily_max_hours</c> in force on the day when the worker is under 16 then (RN-046, part 3i); null otherwise. Only a weekly target reads it.
    /// </param>
    /// <remarks>
    /// Since part 3g it also gives what the effective day passes to the calculation of the workday (<c>SUPUESTO</c> 43): the band as instants and
    /// <see cref="FlexibleDay.LatestEnd"/>, the end of the day of whoever enters at the last minute of the band and works the target (with a weekly target,
    /// the longest daily maximum, as the classification), the breaks that do not count deducted as RN-026 does.
    /// </remarks>
    /// <exception cref="ArgumentException">The schedule does not work the day of the week of <paramref name="date"/>.</exception>
    public FlexibleDay Resolve(LocalDate date, DateTimeZone zone, ScheduleLimits limits, Duration? under16DailyMax = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(limits);
        if (!Days.Contains(date.DayOfWeek))
        {
            throw new ArgumentException($"The flexible schedule does not work on {date.DayOfWeek}.", nameof(date));
        }

        if (under16DailyMax is { } cap && cap <= Duration.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(under16DailyMax), cap, "The daily maximum of a worker under 16 is positive.");
        }

        var start = DayDefinition.At(date, zone, Band.Start);
        var reference = DayDefinition.ResolveSegments(
            date, zone, [new Interval(start, EndOf(date, zone, start, DailyTarget ?? Longest(limits)))], Breaks, continuous: false);
        var classification = reference.Classify(limits.Night, limits.MixedNightThreshold);
        var scheduled = DailyTarget ?? Shortest(limits.DailyMax(classification.Type), under16DailyMax);
        var bandEnd = DayDefinition.At(date, zone, Band.End);
        return new FlexibleDay(
            date,
            zone,
            DayDefinition.At(date, zone, LateRef),
            scheduled,
            classification,
            reference.Effective,
            reference.Breaks,
            DailyTarget,
            new Interval(start, bandEnd),
            EndOf(date, zone, bandEnd, DailyTarget ?? Longest(limits)),
            reference.DeductedBreaks);
    }

    /// <summary>
    /// The shortfall of a week with a weekly target, <c>max(0, T_w − W_w)</c>; null with a daily target, whose shortfall is by day
    /// (<see cref="FlexibleDay.HoursShortfall"/>). <c>SUPUESTO</c> 25: RF-TUR-004 says "faltante de horas = objetivo − trabajadas" with a daily or a weekly
    /// target, and RN-043 writes only the daily one. Whether it is informative or an incident, and which week it is measured on, is up to its caller.
    /// </summary>
    /// <param name="worked">The time worked in the week, <c>W_w</c>.</param>
    public Duration? WeeklyShortfall(Duration worked) => WeeklyTarget is { } target ? Shortfall(target, worked) : null;

    /// <summary><c>max(0, target − worked)</c>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="worked"/> is negative.</exception>
    internal static Duration Shortfall(Duration target, Duration worked) =>
        worked < Duration.Zero ? throw new ArgumentOutOfRangeException(nameof(worked), worked, "The time worked is not negative.")
        : target > worked ? target - worked
        : Duration.Zero;

    /// <summary>
    /// The end of the interval classified: the first instant at which the time from <paramref name="start"/>, without what the breaks that do not count deduct
    /// (RN-026), reaches <paramref name="target"/>. Each break takes the first minutes of what is left of its window, so on a shorter interval it takes the
    /// same minutes cut at its end: the time left on <c>[start, start + target + NotCounted]</c>, which holds at least <paramref name="target"/> because the
    /// breaks deduct at most <c>NotCounted</c>, reaches the target at the same instant as on the interval that ends there.
    /// </summary>
    private Instant EndOf(LocalDate date, DateTimeZone zone, Instant start, Duration target)
    {
        var longest = DayDefinition.ResolveSegments(date, zone, [new Interval(start, start + target + NotCounted(Breaks))], Breaks, continuous: false);
        return IntervalSets.TakeFirst(longest.Effective, target)[^1].End;
    }

    /// <summary>The expected minutes of the breaks that do not count.</summary>
    private static Duration NotCounted(IEnumerable<ScheduledBreak> breaks) =>
        breaks.Where(static scheduledBreak => !scheduledBreak.Computable)
            .Aggregate(Duration.Zero, static (sum, scheduledBreak) => sum + Duration.FromMinutes(scheduledBreak.ExpectedMinutes));

    /// <summary>The longest of the daily maxima of art. 61 in <paramref name="limits"/>.</summary>
    private static Duration Longest(ScheduleLimits limits) =>
        Duration.Max(limits.DailyMaxDay, Duration.Max(limits.DailyMaxNight, limits.DailyMaxMixed));

    private static Duration Shortest(Duration max, Duration? cap) => cap is { } value && value < max ? value : max;

    private static void CheckTarget(Duration? target, Duration max, string name)
    {
        if (target is { } value && (value <= Duration.Zero || value > max || value != Duration.FromMinutes((long)value.TotalMinutes)))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A target is a whole number of minutes, from 1 to {(long)max.TotalMinutes}.");
        }
    }
}

/// <summary>A day worked of a flexible schedule on a date and in a reference zone (<see cref="FlexibleSchedule.Resolve"/>; RN-040, RN-043).</summary>
/// <param name="Date">The day (<c>WorkdayDate</c>).</param>
/// <param name="Zone">The reference zone.</param>
/// <param name="ExpectedStart"><c>ExpectedStart = LateRef</c> (RN-060, RN-043) as an instant (RN-003): the reference of lateness (RN-061, BLK-F2-005).</param>
/// <param name="Scheduled"><c>S_d</c> (RN-043): <c>T_d</c> with a daily target and <c>L_d</c> with a weekly one.</param>
/// <param name="Classification">The classification of the scheduled day (RN-045) on <paramref name="Classified"/>, which governs <c>L_d</c> (RN-046).</param>
/// <param name="Classified">The intervals classified: from <c>BandStart</c>, without the breaks that do not count.</param>
/// <param name="Breaks">The breaks of the day, each with its window as instants (RN-003, RN-026).</param>
/// <param name="DailyTarget"><c>T_d</c>; null with a weekly target.</param>
/// <param name="Band">The band of entry <c>[BandStart, BandEnd]</c> as instants (RN-003).</param>
/// <param name="LatestEnd">
/// The end of the day of whoever enters at <c>BandEnd</c> and works <c>T_d</c> (the longest daily maximum with a weekly target), without the breaks that do not
/// count (RN-026): the latest end the schedule expects, which bounds the association of RN-004 and the open workday of RN-005 (<c>SUPUESTO</c> 43).
/// </param>
/// <param name="Deducted">The parts of the interval classified that the breaks that do not count take, in order.</param>
internal sealed record FlexibleDay(
    LocalDate Date,
    DateTimeZone Zone,
    Instant ExpectedStart,
    Duration Scheduled,
    WorkdayClassification Classification,
    IReadOnlyList<Interval> Classified,
    IReadOnlyList<ScheduledBreakOfDay> Breaks,
    Duration? DailyTarget,
    Interval Band,
    Instant LatestEnd,
    IReadOnlyList<Interval> Deducted)
{
    /// <summary>
    /// RN-043: <c>HoursShortfall = max(0, T_d − W_d)</c>, the hours short of the daily target; null with a weekly target
    /// (<see cref="FlexibleSchedule.WeeklyShortfall"/>). Whether it is informative or an incident is up to its caller (RN-043: "según política").
    /// </summary>
    /// <param name="worked">The time worked in the day, <c>W_d</c> (RN-027).</param>
    public Duration? HoursShortfall(Duration worked) => DailyTarget is { } target ? FlexibleSchedule.Shortfall(target, worked) : null;
}
