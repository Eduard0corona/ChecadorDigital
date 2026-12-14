using System.Collections.Frozen;
using System.Globalization;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// The dates of a minor (D36: the date of birth is never kept; 06 <c>Employee.Age16Date</c> and <c>MajorityDate</c>, which RN-051 calls
/// <c>Turns16On</c> and <c>Turns18On</c>): the day the worker turns 16 and the day they turn 18, each one null when they had already turned it.
/// </summary>
/// <param name="Age16Date">The day the worker turns 16; null when they are 16 or older.</param>
/// <param name="MajorityDate">The day the worker turns 18; null when they are 18 or older.</param>
internal readonly record struct MinorDates(LocalDate? Age16Date, LocalDate? MajorityDate)
{
    /// <summary>RN-051: <c>IsUnder16(d) = Age16Date is not null AND d &lt; Age16Date</c>.</summary>
    public bool IsUnder16(LocalDate date) => Age16Date is { } sixteen && date < sixteen;

    /// <summary>
    /// RN-051: <c>IsUnder18(d) = MajorityDate is not null AND d &lt; MajorityDate</c>. <c>SUPUESTO:</c> a worker under 16 is also under 18, whatever
    /// <see cref="MajorityDate"/> holds: Organization refuses an <c>Age16Date</c> without a later <c>MajorityDate</c>, and a row that held one anyway
    /// must not lift the rules of art. 178 from a worker of 15.
    /// </summary>
    public bool IsUnder18(LocalDate date) => IsUnder16(date) || (MajorityDate is { } eighteen && date < eighteen);
}

/// <summary>
/// The legal values in force from a day on that the rules of minors read (01 §5.1; RN-046, RN-051; level F): those of a schedule, the first day of the
/// week and the <c>minors_*</c> parameters, always from the catalogue (AI-01 §4, invariant 7), never constants.
/// </summary>
/// <param name="Schedule">The values of a schedule in force from the same day (the type of a day, its daily maximum and the weekly maximum).</param>
/// <param name="WeekStart">The first day of the week (<c>week_start_day</c>, RN-006).</param>
/// <param name="OvertimeAllowed">Whether a worker under 18 may work overtime (<c>minors_overtime_allowed</c>; art. 5 fr. IV and 178).</param>
/// <param name="SundayHolidayWorkAllowed">
/// Whether a worker under 18 may work on a Sunday or on a day of mandatory rest (<c>minors_sunday_holiday_work_allowed</c>; art. 178).
/// </param>
/// <param name="Under16DailyMax">The longest workday of a worker under 16 (<c>minors_u16_daily_max_hours</c>; art. 177).</param>
/// <param name="Under16MaxPeriod">The longest period of work of a worker under 16 (<c>minors_u16_max_period_hours</c>; art. 177).</param>
/// <param name="Under16MinRest">The shortest rest between two periods of a worker under 16 (<c>minors_u16_min_rest_hours</c>; art. 177).</param>
internal sealed record MinorLimits(
    ScheduleLimits Schedule,
    IsoDayOfWeek WeekStart,
    bool OvertimeAllowed,
    bool SundayHolidayWorkAllowed,
    Duration Under16DailyMax,
    Duration Under16MaxPeriod,
    Duration Under16MinRest)
{
    /// <summary>The first day these values are in force within the days evaluated.</summary>
    public LocalDate From => Schedule.From;
}

/// <summary>
/// The rules of minors when a schedule is programmed (RN-047, last row; RN-051; art. 177 and 178; NRM-024; TST-015, the part of programming), as pure
/// functions over the days programmed for one worker. Every finding blocks (level F, <see cref="ScheduleActions.Decide"/>), whatever
/// <c>P.Attendance.schedule_excess_action</c> says. <c>PREGUNTA ABIERTA (PA-F2-003-6)</c>, conservative choice of the note of the block:
/// <list type="bullet">
/// <item>Under 18 (<see cref="MinorDates.IsUnder18"/> on the date of the day): work on a Sunday or on a day of mandatory rest, a day longer than its
/// daily maximum (<c>S_d &gt; L_d</c>) and a week longer than the weekly maximum (both overtime, art. 178).</item>
/// <item>Under 16 (<see cref="MinorDates.IsUnder16"/>): also a day longer than <c>minors_u16_daily_max_hours</c> and a period longer than
/// <c>minors_u16_max_period_hours</c> without a rest of at least <c>minors_u16_min_rest_hours</c> (art. 177).</item>
/// <item>A template alone never blocks (it has no worker): the caller evaluates each minor that an assignment, an override or a version reaches on
/// each date (part 3i).</item>
/// </list>
/// </summary>
internal static class MinorScheduleRules
{
    /// <summary>Work programmed on a Sunday for a worker under 18 (art. 178).</summary>
    public const string MinorSundayScheduled = nameof(MinorSundayScheduled);

    /// <summary>Work programmed on a day of mandatory rest for a worker under 18 (art. 178).</summary>
    public const string MinorHolidayScheduled = nameof(MinorHolidayScheduled);

    /// <summary>A day longer than the daily maximum of a worker under 16 (art. 177).</summary>
    public const string MinorDailyMaxExceeded = nameof(MinorDailyMaxExceeded);

    /// <summary>A day longer than its daily maximum (<c>S_d &gt; L_d</c>) for a worker under 18: overtime programmed (art. 178).</summary>
    public const string MinorDailyOvertimeScheduled = nameof(MinorDailyOvertimeScheduled);

    /// <summary>A week longer than the weekly maximum for a worker under 18: overtime programmed (art. 178).</summary>
    public const string MinorWeeklyOvertimeScheduled = nameof(MinorWeeklyOvertimeScheduled);

    /// <summary>A period of work longer than the longest one of a worker under 16, without a rest long enough (art. 177).</summary>
    public const string MinorPeriodWithoutRest = nameof(MinorPeriodWithoutRest);

    /// <summary>Every code of these rules: what <see cref="ScheduleActions"/> always blocks.</summary>
    public static FrozenSet<string> Codes { get; } = FrozenSet.ToFrozenSet(
        [MinorSundayScheduled, MinorHolidayScheduled, MinorDailyMaxExceeded, MinorDailyOvertimeScheduled, MinorWeeklyOvertimeScheduled, MinorPeriodWithoutRest],
        StringComparer.Ordinal);

    private static readonly string[] MonthNames = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

    /// <summary>
    /// What the days programmed for a worker exceed of the rules of minors, with the values in force on each date: first the days in the order of their
    /// dates (Sunday and days of mandatory rest, then the daily maximum, then the periods), then the weeks in their order.
    /// <list type="bullet">
    /// <item>Each day is checked on its date (the <c>WorkdayDate</c>, RN-046): the rules of a minor apply when the worker is under 18 or 16 that day.</item>
    /// <item><c>SUPUESTO:</c> a day touches every local date of its segments in its zone, so a shift that starts on a Saturday and ends on a Sunday, or
    /// that ends on a day of mandatory rest, programs work on that Sunday or that day (art. 178 forbids the work, not only the workday that starts on
    /// it).</item>
    /// <item><c>L_d</c> is RN-046: the daily maximum of the type of the day (RN-045) and, under 16, at most <c>minors_u16_daily_max_hours</c>. A day over
    /// the maximum of a worker under 16 is reported by art. 177; one within it but over the maximum of its type, by art. 178.</item>
    /// <item><c>SUPUESTO:</c> a period of art. 177 ends only at a rest of at least <c>minors_u16_min_rest_hours</c>: a gap between segments, or a
    /// <c>Meal</c> or a <c>Rest</c>, whether it counts or not (art. 64 calls both "horas de reposo"), taken from the start of its window as RN-026 deducts a
    /// break. A shorter pause does not end it, and the period lasts from its first minute to its last one, so a short break never makes a day worse than
    /// none; a nursing break, a trip or a personal break is no rest.</item>
    /// <item><c>SUPUESTO:</c> the week is the calendar week from <c>week_start_day</c> (RN-006), the one the overtime of RN-081 is measured on, with the
    /// lowest weekly maximum in force on any of its days (the strictest, which is <c>most_favorable</c>, the default of <c>week_crossing_rule</c>). It is
    /// checked when the worker is under 18 on any day of it and adds every day given within it, so the caller gives every day programmed of each week
    /// it evaluates.</item>
    /// </list>
    /// </summary>
    /// <param name="dates">The dates of the worker.</param>
    /// <param name="days">
    /// The days programmed for the worker, each resolved in its reference zone (RN-040, RN-003): the days of a <c>Workday</c> and the holidays designated
    /// to work (art. 75). A holiday that is not designated to work is not programmed (RN-041), so it is not given.
    /// </param>
    /// <param name="holidays">The days of mandatory rest that apply to the worker over those days (RN-048).</param>
    /// <param name="periods">The legal values in force over those days, in the order of their first day; the first one covers the first day.</param>
    /// <exception cref="ArgumentException">The periods are not in order, or none of them is in force on a day given.</exception>
    public static IReadOnlyList<ScheduleWarning> Of(
        MinorDates dates, IReadOnlyList<ScheduledDay> days, IReadOnlySet<LocalDate> holidays, IReadOnlyList<MinorLimits> periods)
    {
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(holidays);
        ArgumentNullException.ThrowIfNull(periods);
        for (var index = 1; index < periods.Count; index++)
        {
            if (periods[index].From <= periods[index - 1].From)
            {
                throw new ArgumentException("The periods of legal values go in the order of their first day.", nameof(periods));
            }
        }

        var ordered = days.OrderBy(static day => day.Date).ToList();
        List<ScheduleWarning> findings = [];
        foreach (var day in ordered.Where(day => dates.IsUnder18(day.Date)))
        {
            var limits = InForce(periods, day.Date);
            if (!limits.SundayHolidayWorkAllowed)
            {
                foreach (var date in DatesTouched(day))
                {
                    var sameDay = date == day.Date;
                    if (date.DayOfWeek == IsoDayOfWeek.Sunday)
                    {
                        findings.Add(Finding(MinorSundayScheduled, "LFT 178", day.Date, limits, (sameDay
                            ? $"El {Text(date)} programa trabajo"
                            : $"La jornada del {Text(day.Date)} programa trabajo el {Text(date)}") + ": un menor de 18 años no trabaja en domingo (art. 178)."));
                    }

                    if (holidays.Contains(date))
                    {
                        findings.Add(Finding(MinorHolidayScheduled, "LFT 178", day.Date, limits, (sameDay
                            ? $"El {Text(date)} es un día de descanso obligatorio y programa trabajo"
                            : $"La jornada del {Text(day.Date)} programa trabajo el {Text(date)}, un día de descanso obligatorio")
                            + ": un menor de 18 años no trabaja en esos días (art. 178)."));
                    }
                }
            }

            var underSixteen = dates.IsUnder16(day.Date);
            var type = day.Classify(limits.Schedule.Night, limits.Schedule.MixedNightThreshold).Type;
            if (underSixteen && day.Scheduled > limits.Under16DailyMax)
            {
                findings.Add(Finding(MinorDailyMaxExceeded, "LFT 177", day.Date, limits,
                    $"El {Text(day.Date)} programa {ScheduleWarnings.Hours(day.Scheduled)} h: un menor de 16 años trabaja a lo más "
                    + $"{ScheduleWarnings.Hours(limits.Under16DailyMax)} h al día (art. 177)."));
            }
            else if (!limits.OvertimeAllowed && day.Scheduled > limits.Schedule.DailyMax(type))
            {
                // Under 16 and within minors_u16_daily_max_hours, S_d > L_d = min(L.daily_max_hours[type], the cap) is S_d > L.daily_max_hours[type].
                findings.Add(Finding(MinorDailyOvertimeScheduled, "LFT 178", day.Date, limits,
                    $"El {Text(day.Date)} programa {ScheduleWarnings.DailyExcess(day, limits.Schedule)}: un menor de 18 años no trabaja horas extra (art. 178)."));
            }

            var longest = underSixteen ? LongestPeriod(day, limits.Under16MinRest) : Duration.Zero;
            if (longest > limits.Under16MaxPeriod)
            {
                findings.Add(Finding(MinorPeriodWithoutRest, "LFT 177", day.Date, limits,
                    $"El {Text(day.Date)} programa {ScheduleWarnings.Hours(longest)} h seguidas sin un reposo de al menos {ScheduleWarnings.Hours(limits.Under16MinRest)} h: "
                    + $"un menor de 16 años trabaja periodos de a lo más {ScheduleWarnings.Hours(limits.Under16MaxPeriod)} h (art. 177)."));
            }
        }

        foreach (var week in ordered.GroupBy(day => day.Date.With(DateAdjusters.PreviousOrSame(InForce(periods, day.Date).WeekStart))))
        {
            if (!week.Any(day => dates.IsUnder18(day.Date)))
            {
                continue;
            }

            List<MinorLimits> inForce = [.. Enumerable.Range(0, 7).Select(week.Key.PlusDays).Where(date => date >= periods[0].From).Select(date => InForce(periods, date))];
            if (inForce.TrueForAll(static limits => limits.OvertimeAllowed))
            {
                continue;
            }

            var weeklyMax = inForce.Min(static limits => limits.Schedule.WeeklyMax);
            var scheduled = week.Aggregate(Duration.Zero, static (sum, day) => sum + day.Scheduled);
            if (scheduled > weeklyMax)
            {
                findings.Add(new ScheduleWarning(
                    MinorWeeklyOvertimeScheduled,
                    "LFT 178",
                    null,
                    InForce(periods, week.Min(static day => day.Date)).From,
                    $"La semana del {Text(week.Key)} programa {ScheduleWarnings.Hours(scheduled)} h y el máximo semanal es de {ScheduleWarnings.Hours(weeklyMax)} h: "
                    + "un menor de 18 años no trabaja horas extra (art. 178).",
                    week.Key));
            }
        }

        return findings;
    }

    /// <summary>
    /// The longest period of a day for art. 177: its segments without its meals and rests, each taken from the start of its window out of what the earlier
    /// ones left (as RN-026 deducts a break), split only where at least <paramref name="minRest"/> falls between two pieces; a period lasts from its first
    /// instant to its last one.
    /// </summary>
    private static Duration LongestPeriod(ScheduledDay day, Duration minRest)
    {
        var work = day.Segments.Where(static segment => segment.Duration > Duration.Zero).ToList();
        foreach (var rest in day.Breaks.Where(static scheduled => scheduled.Type is BreakTypeCode.Meal or BreakTypeCode.Rest))
        {
            work = IntervalSets.Subtract(work, IntervalSets.TakeFirst(IntervalSets.Intersect(work, rest.Window), rest.Expected));
        }

        var longest = Duration.Zero;
        Interval? period = null;
        foreach (var piece in work.OrderBy(static piece => piece.Start))
        {
            if (period is { } current && piece.Start - current.End < minRest)
            {
                period = new Interval(current.Start, piece.End);
                continue;
            }

            longest = period is { } finished ? Duration.Max(longest, finished.Duration) : longest;
            period = piece;
        }

        return period is { } last ? Duration.Max(longest, last.Duration) : longest;
    }

    /// <summary>
    /// The local dates of the segments of a day in its zone, in order (a segment that ends at midnight does not touch the next date), up to its
    /// <see cref="ScheduledDay.LatestEnd"/> when it has one (a flexible day whose entry may come later, part 3i).
    /// </summary>
    private static IEnumerable<LocalDate> DatesTouched(ScheduledDay day) =>
        day.Segments
            .Concat(day.LatestEnd is { } latest && latest > day.ExpectedStart ? [new Interval(day.ExpectedStart, latest)] : [])
            .Where(static segment => segment.Duration > Duration.Zero)
            .SelectMany(segment =>
            {
                var first = segment.Start.InZone(day.Zone).Date;
                var last = (segment.End - Duration.Epsilon).InZone(day.Zone).Date;
                return Enumerable.Range(0, Period.DaysBetween(first, last) + 1).Select(first.PlusDays);
            })
            .Distinct()
            .Order();

    /// <summary>The values in force on <paramref name="date"/>: the last period that starts on it or before.</summary>
    private static MinorLimits InForce(IReadOnlyList<MinorLimits> periods, LocalDate date) =>
        periods.LastOrDefault(limits => limits.From <= date)
        ?? throw new ArgumentException($"No legal values are given in force on {date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.", nameof(periods));

    private static ScheduleWarning Finding(string code, string legalBasis, LocalDate date, MinorLimits limits, string message) =>
        new(code, legalBasis, ScheduleWarnings.Code(date.DayOfWeek), limits.From, message, date);

    /// <summary>A date in Spanish with its day of the week (<c>domingo 10-ene-2027</c>); also of the warnings of a change of shift (BLK-F2-003 part 3f).</summary>
    internal static string Text(LocalDate date) =>
        $"{ScheduleWarnings.Name(date.DayOfWeek)} {date.Day.ToString(CultureInfo.InvariantCulture)}-{MonthNames[date.Month - 1]}-{date.Year.ToString(CultureInfo.InvariantCulture)}";
}
