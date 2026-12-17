using System.Globalization;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// The legal values in force from a day on, as RN-047 reads them (01 §5.1): the night window and the threshold of RN-045, the daily maxima of art. 61, the
/// weekly maximum of art. 59 (the transitional of the DOF of 1-may-2026), the rest of a continuous workday of art. 63 and the rest days of art. 69.
/// </summary>
/// <param name="From">The first day these values are in force within the days evaluated.</param>
/// <param name="Night">The night window (<c>shift_window.night</c>).</param>
/// <param name="MixedNightThreshold">The night time from which a workday is night (<c>mixed_night_threshold_hours</c>).</param>
/// <param name="DailyMaxDay">The longest day workday (<c>daily_max_hours.day</c>).</param>
/// <param name="DailyMaxNight">The longest night workday (<c>daily_max_hours.night</c>).</param>
/// <param name="DailyMaxMixed">The longest mixed workday (<c>daily_max_hours.mixed</c>).</param>
/// <param name="WeeklyMax">The longest ordinary week (<c>weekly_max_ordinary_hours</c>).</param>
/// <param name="MinContinuousBreakMinutes">The shortest rest of a continuous workday (<c>min_break_continuous_shift_minutes</c>).</param>
/// <param name="WeeklyRestDays">The rest days of each week (<c>weekly_rest_days_per_6_worked</c>).</param>
internal sealed record ScheduleLimits(
    LocalDate From,
    NightWindow Night,
    Duration MixedNightThreshold,
    Duration DailyMaxDay,
    Duration DailyMaxNight,
    Duration DailyMaxMixed,
    Duration WeeklyMax,
    int MinContinuousBreakMinutes,
    int WeeklyRestDays)
{
    /// <summary>The daily maximum of art. 61 for a workday of <paramref name="type"/>.</summary>
    public Duration DailyMax(WorkdayType type) => type switch
    {
        WorkdayType.Day => DailyMaxDay,
        WorkdayType.Night => DailyMaxNight,
        WorkdayType.Mixed => DailyMaxMixed,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "A workday is day, night or mixed."),
    };
}

/// <summary>
/// A finding of RN-047 on a version of a template, a rotation, a change of shift or the days of a minor: what exceeds the law and from when. Whether it
/// warns or blocks is decided by <see cref="ScheduleActions.Decide"/>.
/// </summary>
/// <param name="Code">What it is about (<see cref="ScheduleWarnings"/>, <see cref="MinorScheduleRules"/>).</param>
/// <param name="LegalBasis">The article: <c>LFT 61</c>, <c>LFT 59</c>, <c>LFT 63</c>, <c>LFT 69</c>, <c>LFT 177</c> or <c>LFT 178</c>.</param>
/// <param name="Day">The day of the week it is about (<c>Mon</c> to <c>Sun</c>); null for the whole week or for a position of a rotation.</param>
/// <param name="From">The first day the limit it exceeds is in force.</param>
/// <param name="Message">What it says to the person who saves it, in Spanish.</param>
/// <param name="Date">
/// The date it is about, for the days of a worker (the rules of minors, <see cref="MinorScheduleRules"/>, and a change of shift; the first day of the week
/// for a week); null for a template or a rotation, which have no dates.
/// </param>
internal sealed record ScheduleWarning(string Code, string LegalBasis, string? Day, LocalDate From, string Message, LocalDate? Date = null);

/// <summary>
/// The validation of a version when it is saved (RN-047, RF-TUR-002, RF-TUR-005 and RF-TUR-006): the daily maximum of art. 61 by the type of each day, the
/// weekly maximum of art. 59, the rest of a continuous workday of art. 63 and the rest day of art. 69, with each set of legal values in force over the
/// days evaluated; a rotation is checked by <see cref="OfRotation"/> and a flexible schedule by <see cref="OfFlexible"/>. Whether a finding warns or blocks is not decided here but by
/// <see cref="ScheduleActions.Decide"/> (<c>P.Attendance.schedule_excess_action</c>, BLK-F2-003 part 3b); the rules of minors (art. 177 and 178) need
/// the worker and are <see cref="MinorScheduleRules"/>.
/// </summary>
internal static class ScheduleWarnings
{
    /// <summary>A day longer than the daily maximum of its type (art. 61).</summary>
    public const string DailyMaxExceeded = nameof(DailyMaxExceeded);

    /// <summary>A week longer than the weekly maximum in force (art. 59).</summary>
    public const string WeeklyMaxExceeded = nameof(WeeklyMaxExceeded);

    /// <summary>
    /// A continuous workday without a rest of at least the minimum (art. 63). SUPUESTO: only a <c>Meal</c> or a <c>Rest</c> is that rest; a nursing break is
    /// another right (art. 170 fr. IV), a trip is no rest and a personal break is not one the employer grants (MINOR of #126). What counts is the rest inside the
    /// workday (<see cref="DayDefinition.MinutesWithin"/>), not the expected minutes of a window that may fall mostly outside it (MAJOR of #126).
    /// </summary>
    public const string ContinuousShiftWithoutBreak = nameof(ContinuousShiftWithoutBreak);

    /// <summary>A week without its rest day (art. 69).</summary>
    public const string NoWeeklyRestDay = nameof(NoWeeklyRestDay);

    private static readonly string[] DayCodes = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

    private static readonly string[] DayNames = ["lunes", "martes", "miércoles", "jueves", "viernes", "sábado", "domingo"];

    /// <summary>
    /// What <paramref name="definition"/> exceeds under each set of <paramref name="periods"/>, the first one first; a warning repeated by a later set is
    /// kept once, with the first day it applies. Each day is read in wall-clock time on the week that starts on the first day of its set, as the figures
    /// of the version (<see cref="ScheduleFigures.Of"/>).
    /// </summary>
    public static IReadOnlyList<ScheduleWarning> Of(ScheduleDefinition definition, IReadOnlyList<ScheduleLimits> periods)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(periods);
        List<ScheduleWarning> warnings = [];
        foreach (var limits in periods)
        {
            var weekly = Duration.Zero;
            foreach (var (weekday, day) in definition.Days.OrderBy(static pair => pair.Key))
            {
                var resolved = day.Resolve(OnOrAfter(limits.From, weekday), DateTimeZone.Utc);
                weekly += resolved.Scheduled;
                if (DailyExcess(resolved, limits) is { } excess)
                {
                    Add(warnings, DailyWarning(weekday, limits, excess));
                }

                if (LacksContinuousBreak(day, limits))
                {
                    Add(warnings, new ScheduleWarning(
                        ContinuousShiftWithoutBreak,
                        "LFT 63",
                        Code(weekday),
                        limits.From,
                        $"El {Name(weekday)} es una jornada continua sin un descanso de al menos {limits.MinContinuousBreakMinutes} minutos (art. 63)."));
                }
            }

            AddWeekly(warnings, weekly, definition.Days.Count, limits);
        }

        return warnings;
    }

    /// <summary>
    /// What a flexible schedule exceeds of RN-047 under each set of <paramref name="periods"/>, the first one first; a warning repeated by a later set is
    /// kept once, with the first day it applies (BLK-F2-003 part 3g). Each day is the one of <see cref="FlexibleSchedule.Resolve"/>, read in UTC on the week
    /// that starts on the first day of its set, as the days of a template (<see cref="Of"/>). By set, in this order:
    /// <list type="bullet">
    /// <item>Art. 61 with a daily target: each day worked whose <c>S_d = T_d</c> passes the daily maximum of its type (RN-045 from <c>bandStart</c>), with the
    /// words of a template. With a weekly target (<c>SUPUESTO</c> 40): <c>S_d = L_d</c> never passes it, so it warns once when <c>T_w</c> asks more than
    /// <c>L_d</c> on average on the days worked, which no week can meet within the daily maximum.</item>
    /// <item>Art. 59 (<c>SUPUESTO</c> 37): what the schedule programs in a week (<see cref="ScheduleFigures.Weekly"/>: <c>T_d</c> × its days, or <c>T_w</c>),
    /// with the words of a template.</item>
    /// <item>Art. 69: more days worked than a week leaves after its rest days, as a template.</item>
    /// </list>
    /// <c>SUPUESTO</c> 41: the art. 63 is not evaluated. <c>flex</c> has no <c>continuous</c>, and a day is continuous only when its definition says so
    /// (BLK-F1-004), so no flexible day is (<c>PREGUNTA ABIERTA PA-F2-003-14</c>).
    /// </summary>
    /// <param name="schedule">The flexible schedule.</param>
    /// <param name="periods">The legal values in force over the days evaluated.</param>
    public static IReadOnlyList<ScheduleWarning> OfFlexible(FlexibleSchedule schedule, IReadOnlyList<ScheduleLimits> periods)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(periods);
        List<ScheduleWarning> warnings = [];
        foreach (var limits in periods)
        {
            foreach (var weekday in schedule.Days.Order())
            {
                var day = schedule.Resolve(OnOrAfter(limits.From, weekday), DateTimeZone.Utc, limits);
                var type = day.Classification.Type;
                var max = limits.DailyMax(type);
                if (schedule.DailyTarget is { } target && target > max)
                {
                    Add(warnings, DailyWarning(weekday, limits, Excess(target, type, max)));
                }
                else if (schedule.WeeklyTarget is { } weekly && weekly > max * schedule.Days.Count)
                {
                    var days = schedule.Days.Count;
                    Add(warnings, new ScheduleWarning(
                        DailyMaxExceeded,
                        "LFT 61",
                        null,
                        limits.From,
                        $"El objetivo semanal de {Hours(weekly)} h en {Days(days)} pide en promedio {Hours(weekly / days)} h al día y el máximo diario de una "
                        + $"jornada {TypeName(type)} es de {Hours(max)} h (art. 61)."));
                }
            }

            AddWeekly(warnings, ScheduleFigures.Weekly(schedule), schedule.Days.Count, limits);
        }

        return warnings;
    }

    /// <summary>
    /// What a rotation exceeds of RN-047 under each set of <paramref name="periods"/>, the first one first; a warning repeated by a later set is kept once,
    /// with the first day it applies. Each position is the shift of its version (<paramref name="versions"/>), read in wall-clock time as the days of a
    /// template (<see cref="Of"/>), and the positions are named as RN-042 counts them (position 1 is index 0). By set, in this order:
    /// <list type="bullet">
    /// <item>Art. 61 (RF-TUR-002 CA2, RF-TUR-005): each shift longer than the daily maximum of its type (RN-045 of that shift). One warning for all the
    /// positions with the same hours and the same type.</item>
    /// <item>Art. 63 (RF-TUR-006 CA2): each continuous shift without a meal or a rest of at least <c>min_break_continuous_shift_minutes</c> inside it,
    /// as for a template. One warning for all those positions.</item>
    /// <item>Art. 59 (RF-TUR-002 CA1, CP-16): every seven days in a row of the cycle, from any position and across its end, longer than
    /// <c>weekly_max_ordinary_hours</c> (<see cref="ShiftRotationCycle.WindowsOverWeeklyMax"/>). One warning per run of such windows, naming the
    /// window of the run with the most hours. <c>SUPUESTO:</c> the week of a rotation is every seven days in a row, as for art. 69 below, not only
    /// the calendar weeks a crew of today works.</item>
    /// <item>Art. 69 (RF-TUR-008 CA1; part 3a): every seven days in a row of the cycle hold at least <c>weekly_rest_days_per_6_worked</c> rest positions
    /// (<see cref="ShiftRotationCycle.WindowsShortOfRest"/>). With the one rest day of the law, that is exactly "no more than six days programmed in a
    /// row"; it also means that no calendar week of any crew lacks its rest day. One warning per run of windows that fall short, naming its first
    /// position.</item>
    /// </list>
    /// <c>SUPUESTO:</c> the windows start at every position, whatever the anchor, the crews and the first day of the week: the cycle is evaluated once
    /// for every crew it may ever have (a crew is added later, and <c>week_start_day</c> is a versioned parameter that can change). With a cycle of a
    /// multiple of seven days, a crew sees only some of those windows, so the rotation may warn of a week that no crew of today works.
    /// </summary>
    /// <param name="rotation">The cycle.</param>
    /// <param name="versions">
    /// The definition of each version its shifts name. That each one exists in the tenant and works the day of its shift is checked before, against the
    /// database (part 3e): a shift without its day here is a mistake of the caller.
    /// </param>
    /// <param name="periods">The legal values in force over the days evaluated.</param>
    /// <exception cref="ArgumentException">A shift names a version that is not in <paramref name="versions"/> or a day that version does not work.</exception>
    public static IReadOnlyList<ScheduleWarning> OfRotation(
        ShiftRotationCycle rotation, IReadOnlyDictionary<Guid, ScheduleDefinition> versions, IReadOnlyList<ScheduleLimits> periods)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(periods);
        var shifts = rotation.Positions.Select(position => position.Shift is { } shift ? DayOf(versions, shift) : null).ToArray();
        List<ScheduleWarning> warnings = [];
        foreach (var limits in periods)
        {
            var resolved = shifts.Select(day => day?.Resolve(limits.From, DateTimeZone.Utc)).ToArray();

            var excesses = Enumerable.Range(0, rotation.Length)
                .Select(position => (Position: position, Excess: resolved[position] is { } day ? DailyExcess(day, limits) : null))
                .Where(static item => item.Excess is not null)
                .GroupBy(static item => item.Excess!, StringComparer.Ordinal);
            foreach (var excess in excesses)
            {
                var (subject, single) = CyclePositions([.. excess.Select(static item => item.Position)]);
                Add(warnings, new ScheduleWarning(
                    DailyMaxExceeded, "LFT 61", null, limits.From, $"{subject} {(single ? "programa" : "programan")} {excess.Key} (art. 61)."));
            }

            int[] continuous = [.. Enumerable.Range(0, rotation.Length).Where(position => shifts[position] is { } day && LacksContinuousBreak(day, limits))];
            if (continuous.Length > 0)
            {
                var (subject, single) = CyclePositions(continuous);
                Add(warnings, new ScheduleWarning(
                    ContinuousShiftWithoutBreak,
                    "LFT 63",
                    null,
                    limits.From,
                    $"{subject} {(single ? "es una jornada continua" : "son jornadas continuas")} sin un descanso de al menos "
                    + $"{limits.MinContinuousBreakMinutes.ToString(CultureInfo.InvariantCulture)} minutos (art. 63)."));
            }

            foreach (var (start, scheduled) in rotation.WindowsOverWeeklyMax([.. resolved.Select(static day => day?.Scheduled ?? Duration.Zero)], limits.WeeklyMax))
            {
                Add(warnings, new ScheduleWarning(
                    WeeklyMaxExceeded,
                    "LFT 59",
                    null,
                    limits.From,
                    $"Los 7 días seguidos desde el día {(start + 1).ToString(CultureInfo.InvariantCulture)} del ciclo programan {Hours(scheduled)} h y exceden "
                    + $"el máximo semanal de {Hours(limits.WeeklyMax)} h vigente en {limits.From.Year.ToString(CultureInfo.InvariantCulture)}."));
            }

            foreach (var (start, restDays) in rotation.WindowsShortOfRest(limits.WeeklyRestDays))
            {
                Add(warnings, new ScheduleWarning(
                    NoWeeklyRestDay,
                    "LFT 69",
                    null,
                    limits.From,
                    $"Los 7 días seguidos desde el día {(start + 1).ToString(CultureInfo.InvariantCulture)} del ciclo tienen {Days(restDays)} de descanso: "
                    + $"no cumple {Days(limits.WeeklyRestDays)} de descanso por cada 6 trabajados (art. 69)."));
            }
        }

        return warnings;
    }

    /// <summary>
    /// What a change of shift of one day adds of RN-047 (BLK-F2-003 part 3f), with the legal values in force on that day (<paramref name="limits"/>). The
    /// day is the effective day with the change (<see cref="EffectiveDays.Override"/>), in the zone of its date and in real time, and the week is the
    /// calendar week that contains it (<c>week_start_day</c>, RN-006). In this order:
    /// <list type="bullet">
    /// <item>Art. 61: the day programs more than the daily maximum of its type (RN-045 of the day).</item>
    /// <item>Art. 63: the shift is a continuous workday without a meal or a rest of at least <c>min_break_continuous_shift_minutes</c> inside it, as for a
    /// template.</item>
    /// <item>Art. 59: the week programs more than <c>weekly_max_ordinary_hours</c> and more than it did without the change.</item>
    /// <item>Art. 69: the week is left with fewer designated rest days without a shift (<see cref="DayKind.RestDay"/>) than
    /// <c>weekly_rest_days_per_6_worked</c> and fewer than it had; or the day, programmed only with the change, makes a run of more than 7 − <c>weekly_rest_days_per_6_worked</c> programmed days
    /// in a row ("&gt; 6 días programados consecutivos").</item>
    /// </list>
    /// Each warning applies from the day of the change (<see cref="ScheduleWarning.From"/>); <see cref="ScheduleWarning.Date"/> is that day, or the first
    /// day of the week for the warnings of the week.
    /// <c>SUPUESTO</c> of part 3f: a change answers only for what it adds. A week that already exceeded without it (a worker without schedule has no
    /// designated rest day, RN-044) does not warn again; a day not placed (before the hire date, after the termination) is not programmed. A day of a
    /// flexible schedule (part 3g) is programmed with its <c>S_d</c> (<see cref="EffectiveDay.ProgrammedTime"/>: <c>T_d</c>, or <c>L_d</c> with a weekly
    /// target, as RN-043 and RN-047 write it; <c>SUPUESTO</c> 75 of the block).
    /// </summary>
    /// <param name="changed">The day with the change.</param>
    /// <param name="days">
    /// The effective days without the change from six days before to six days after it, as they are placed (a day missing is not programmed); the day of
    /// the change among them.
    /// </param>
    /// <param name="shift">The day of the version the change names; null for rest.</param>
    /// <param name="weekStart">The first day of the week in force on the day.</param>
    /// <param name="limits">The legal values in force on the day.</param>
    /// <exception cref="ArgumentException"><paramref name="days"/> does not hold the day of the change.</exception>
    public static IReadOnlyList<ScheduleWarning> OfOverride(
        EffectiveDay changed, IReadOnlyList<EffectiveDay> days, DayDefinition? shift, IsoDayOfWeek weekStart, ScheduleLimits limits)
    {
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(days);
        ArgumentNullException.ThrowIfNull(limits);
        var date = changed.Date;
        var before = days.ToDictionary(static day => day.Date);
        var unchanged = before.TryGetValue(date, out var day)
            ? day
            : throw new ArgumentException($"The days around the change do not hold its day {LocalDatePattern.Iso.Format(date)}.", nameof(days));
        var after = new Dictionary<LocalDate, EffectiveDay>(before) { [date] = changed };
        var name = MinorScheduleRules.Text(date);
        List<ScheduleWarning> warnings = [];

        if (changed.Scheduled is { } scheduled && DailyExcess(scheduled, limits) is { } excess)
        {
            warnings.Add(new ScheduleWarning(DailyMaxExceeded, "LFT 61", Code(date.DayOfWeek), date, $"El {name} programa {excess} (art. 61).", date));
        }

        if (changed.Scheduled is not null && shift is not null && LacksContinuousBreak(shift, limits))
        {
            warnings.Add(new ScheduleWarning(
                ContinuousShiftWithoutBreak,
                "LFT 63",
                Code(date.DayOfWeek),
                date,
                $"El {name} es una jornada continua sin un descanso de al menos {limits.MinContinuousBreakMinutes.ToString(CultureInfo.InvariantCulture)} minutos (art. 63).",
                date));
        }

        var start = date.With(DateAdjusters.PreviousOrSame(weekStart));
        var week = Enumerable.Range(0, 7).Select(start.PlusDays).ToList();
        var weekly = Scheduled(after, week);
        if (weekly > limits.WeeklyMax && weekly > Scheduled(before, week))
        {
            warnings.Add(new ScheduleWarning(
                WeeklyMaxExceeded,
                "LFT 59",
                null,
                date,
                $"La semana del {MinorScheduleRules.Text(start)} programa {Hours(weekly)} h y excede el máximo semanal de {Hours(limits.WeeklyMax)} h vigente en "
                + $"{date.Year.ToString(CultureInfo.InvariantCulture)} (art. 59).",
                start));
        }

        var restDays = RestDays(after, week);
        if (restDays < limits.WeeklyRestDays && restDays < RestDays(before, week))
        {
            warnings.Add(new ScheduleWarning(
                NoWeeklyRestDay,
                "LFT 69",
                null,
                date,
                $"La semana del {MinorScheduleRules.Text(start)} queda con {Days(restDays)} de descanso: no cumple {Days(limits.WeeklyRestDays)} de descanso por "
                + "cada 6 trabajados (art. 69).",
                start));
        }

        var run = Run(after, date);
        if (changed.Scheduled is not null && !unchanged.IsProgrammed && run > 7 - limits.WeeklyRestDays)
        {
            warnings.Add(new ScheduleWarning(
                NoWeeklyRestDay,
                "LFT 69",
                Code(date.DayOfWeek),
                date,
                $"Con el cambio, el {name} hace {Days(run)} programados seguidos: no cumple {Days(limits.WeeklyRestDays)} de descanso por cada 6 trabajados (art. 69).",
                date));
        }

        return warnings;

        static Duration Scheduled(Dictionary<LocalDate, EffectiveDay> days, List<LocalDate> week) =>
            week.Aggregate(Duration.Zero, (sum, date) => sum + (days.TryGetValue(date, out var day) ? day.ProgrammedTime : Duration.Zero));

        static int RestDays(Dictionary<LocalDate, EffectiveDay> days, List<LocalDate> week) =>
            week.Count(date => days.TryGetValue(date, out var day) && day.Kind == DayKind.RestDay && !day.IsProgrammed);

        // The programmed days in a row through the day of the change: at most 13 within the six days on each side, enough to see seven.
        static int Run(Dictionary<LocalDate, EffectiveDay> days, LocalDate date)
        {
            bool Programmed(LocalDate day) => days.TryGetValue(day, out var effective) && effective.IsProgrammed;
            var first = date;
            while (Programmed(first.PlusDays(-1)))
            {
                first = first.PlusDays(-1);
            }

            var last = date;
            while (Programmed(last.PlusDays(1)))
            {
                last = last.PlusDays(1);
            }

            return Period.DaysBetween(first, last) + 1;
        }
    }

    /// <summary>
    /// What a day longer than the daily maximum of its type says after "programa" (art. 61; <c>10 h y el máximo diario de una jornada diurna es de 8
    /// h</c>), or null when it is not longer.
    /// </summary>
    internal static string? DailyExcess(ScheduledDay day, ScheduleLimits limits)
    {
        var type = day.Classify(limits.Night, limits.MixedNightThreshold).Type;
        var max = limits.DailyMax(type);
        return day.Scheduled > max ? Excess(day.Scheduled, type, max) : null;
    }

    /// <summary>What a day of <paramref name="scheduled"/> of <paramref name="type"/> says after "programa" when it passes <paramref name="max"/> (art. 61).</summary>
    private static string Excess(Duration scheduled, WorkdayType type, Duration max) =>
        $"{Hours(scheduled)} h y el máximo diario de una jornada {TypeName(type)} es de {Hours(max)} h";

    /// <summary>The warning of art. 61 of a day of the week of a template or a flexible schedule.</summary>
    private static ScheduleWarning DailyWarning(IsoDayOfWeek weekday, ScheduleLimits limits, string excess) =>
        new(DailyMaxExceeded, "LFT 61", Code(weekday), limits.From, $"El {Name(weekday)} programa {excess} (art. 61).");

    /// <summary>The warnings of a week of a template or a flexible schedule: art. 59 on what it programs, then art. 69 on its days worked.</summary>
    private static void AddWeekly(List<ScheduleWarning> warnings, Duration weekly, int daysWorked, ScheduleLimits limits)
    {
        if (weekly > limits.WeeklyMax)
        {
            Add(warnings, new ScheduleWarning(
                WeeklyMaxExceeded,
                "LFT 59",
                null,
                limits.From,
                $"{Hours(weekly)} h programadas exceden el máximo semanal de {Hours(limits.WeeklyMax)} h vigente en {limits.From.Year.ToString(CultureInfo.InvariantCulture)}."));
        }

        if (daysWorked > 7 - limits.WeeklyRestDays)
        {
            Add(warnings, new ScheduleWarning(
                NoWeeklyRestDay,
                "LFT 69",
                null,
                limits.From,
                $"La semana programa {daysWorked.ToString(CultureInfo.InvariantCulture)} días y deja sin el descanso semanal del art. 69."));
        }
    }

    /// <summary>
    /// Whether a continuous day lacks the rest of art. 63: a <c>Meal</c> or a <c>Rest</c> that gives at least <c>min_break_continuous_shift_minutes</c>
    /// inside it (<see cref="DayDefinition.MinutesWithin"/>), whether it counts or not.
    /// </summary>
    private static bool LacksContinuousBreak(DayDefinition day, ScheduleLimits limits) =>
        day.Continuous && !day.Breaks.Any(scheduled => scheduled.Type is BreakType.Meal or BreakType.Rest && day.MinutesWithin(scheduled) >= limits.MinContinuousBreakMinutes);

    /// <summary>The day of the week of a version that a shift of a rotation works.</summary>
    private static DayDefinition DayOf(IReadOnlyDictionary<Guid, ScheduleDefinition> versions, RotationShift shift) =>
        versions.TryGetValue(shift.WorkScheduleVersionId, out var definition) && definition.Days.TryGetValue(shift.Day, out var day)
            ? day
            : throw new ArgumentException($"The version {shift.WorkScheduleVersionId} of a shift is not given or does not work {shift.Day}.", nameof(versions));

    /// <summary>
    /// Positions of a cycle in Spanish as the subject of a sentence, counted from 1 (<c>El día 3 del ciclo</c>, <c>Los días 1 y 2 del ciclo</c>,
    /// <c>Los días 1 a 5 y 8 del ciclo</c>), and whether it is a single one. Three or more positions in a row are a range.
    /// </summary>
    /// <param name="positions">Indexes of positions, in order, at least one.</param>
    private static (string Subject, bool Single) CyclePositions(int[] positions)
    {
        if (positions.Length == 1)
        {
            return ($"El día {(positions[0] + 1).ToString(CultureInfo.InvariantCulture)} del ciclo", true);
        }

        List<string> items = [];
        for (var first = 0; first < positions.Length;)
        {
            var last = first;
            while (last + 1 < positions.Length && positions[last + 1] == positions[last] + 1)
            {
                last++;
            }

            if (last - first >= 2)
            {
                items.Add($"{(positions[first] + 1).ToString(CultureInfo.InvariantCulture)} a {(positions[last] + 1).ToString(CultureInfo.InvariantCulture)}");
            }
            else
            {
                items.AddRange(positions.Skip(first).Take(last - first + 1).Select(static position => (position + 1).ToString(CultureInfo.InvariantCulture)));
            }

            first = last + 1;
        }

        return ($"Los días {Spanish(items)} del ciclo", false);
    }

    /// <summary>Items joined as in Spanish: <c>a</c>, <c>a y b</c>, <c>a, b y c</c>.</summary>
    private static string Spanish(List<string> items) =>
        items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + " y " + items[^1];

    /// <summary>Adds a warning unless an earlier set already gave the same one.</summary>
    private static void Add(List<ScheduleWarning> warnings, ScheduleWarning warning)
    {
        if (!warnings.Exists(existing => existing.Code == warning.Code && existing.Day == warning.Day && existing.Message == warning.Message))
        {
            warnings.Add(warning);
        }
    }

    /// <summary>Hours with at most two decimals and a point (<c>7.5</c>, <c>48</c>).</summary>
    internal static string Hours(Duration duration) => decimal.Round((decimal)duration.TotalMinutes / 60m, 2).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A number of days in Spanish (<c>0 días</c>, <c>1 día</c>, <c>2 días</c>).</summary>
    private static string Days(int days) => days.ToString(CultureInfo.InvariantCulture) + (days == 1 ? " día" : " días");

    /// <summary>The code of a day of the week (<c>Mon</c> to <c>Sun</c>).</summary>
    internal static string Code(IsoDayOfWeek weekday) => DayCodes[(int)weekday - 1];

    /// <summary>The name of a day of the week in Spanish (<c>lunes</c> to <c>domingo</c>).</summary>
    internal static string Name(IsoDayOfWeek weekday) => DayNames[(int)weekday - 1];

    /// <summary>The type of a workday in Spanish (<c>diurna</c>, <c>nocturna</c>, <c>mixta</c>).</summary>
    private static string TypeName(WorkdayType type) => type switch
    {
        WorkdayType.Day => "diurna",
        WorkdayType.Night => "nocturna",
        _ => "mixta",
    };

    /// <summary>The first date on or after <paramref name="date"/> that falls on <paramref name="weekday"/>.</summary>
    private static LocalDate OnOrAfter(LocalDate date, IsoDayOfWeek weekday) => date.PlusDays(((int)weekday - (int)date.DayOfWeek + 7) % 7);
}
