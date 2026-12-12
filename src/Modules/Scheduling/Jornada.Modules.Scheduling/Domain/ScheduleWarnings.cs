using System.Globalization;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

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

/// <summary>A warning of RN-047 on a version of a template: what exceeds the law and from when.</summary>
/// <param name="Code">What it warns of (<see cref="ScheduleWarnings"/>).</param>
/// <param name="LegalBasis">The article: <c>LFT 61</c>, <c>LFT 59</c>, <c>LFT 63</c> or <c>LFT 69</c>.</param>
/// <param name="Day">The day of the week it is about (<c>Mon</c> to <c>Sun</c>); null for the whole week.</param>
/// <param name="From">The first day the limit it exceeds is in force.</param>
/// <param name="Message">What it says to the person who saves it, in Spanish.</param>
internal sealed record ScheduleWarning(string Code, string LegalBasis, string? Day, LocalDate From, string Message);

/// <summary>
/// The validation of a version when it is saved (RN-047, RF-TUR-002, RF-TUR-005 and RF-TUR-006): the daily maximum of art. 61 by the type of each day, the
/// weekly maximum of art. 59, the rest of a continuous workday of art. 63 and the rest day of art. 69, with each set of legal values in force over the
/// days evaluated. SUPUESTO: in BLK-F1-004 every rule warns (<c>P.Attendance.schedule_excess_action</c> = <c>warn</c>, its default, until the policies of
/// BLK-F1-005); the rules of minors (art. 177 and 178) need the worker and block in BLK-F2-003 (parts 3b and 3i of its note); a rotation is checked by
/// <see cref="OfRotation"/>.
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
                var type = resolved.Classify(limits.Night, limits.MixedNightThreshold).Type;
                var max = limits.DailyMax(type);
                if (resolved.Scheduled > max)
                {
                    Add(warnings, new ScheduleWarning(
                        DailyMaxExceeded,
                        "LFT 61",
                        Code(weekday),
                        limits.From,
                        $"El {Name(weekday)} programa {Hours(resolved.Scheduled)} h y el máximo diario de una jornada {TypeName(type)} es de {Hours(max)} h (art. 61)."));
                }

                if (day.Continuous && !day.Breaks.Any(scheduled => scheduled.Type is BreakType.Meal or BreakType.Rest && day.MinutesWithin(scheduled) >= limits.MinContinuousBreakMinutes))
                {
                    Add(warnings, new ScheduleWarning(
                        ContinuousShiftWithoutBreak,
                        "LFT 63",
                        Code(weekday),
                        limits.From,
                        $"El {Name(weekday)} es una jornada continua sin un descanso de al menos {limits.MinContinuousBreakMinutes} minutos (art. 63)."));
                }
            }

            if (weekly > limits.WeeklyMax)
            {
                Add(warnings, new ScheduleWarning(
                    WeeklyMaxExceeded,
                    "LFT 59",
                    null,
                    limits.From,
                    $"{Hours(weekly)} h programadas exceden el máximo semanal de {Hours(limits.WeeklyMax)} h vigente en {limits.From.Year.ToString(CultureInfo.InvariantCulture)}."));
            }

            if (definition.Days.Count > 7 - limits.WeeklyRestDays)
            {
                Add(warnings, new ScheduleWarning(
                    NoWeeklyRestDay,
                    "LFT 69",
                    null,
                    limits.From,
                    $"La semana programa {definition.Days.Count.ToString(CultureInfo.InvariantCulture)} días y deja sin el descanso semanal del art. 69."));
            }
        }

        return warnings;
    }

    /// <summary>
    /// What a rotation exceeds of art. 69 under each set of <paramref name="periods"/> (RN-047: "&gt; 6 días programados consecutivos o semana sin
    /// <c>RestDay</c>"; RF-TUR-008 CA1), the first one first; a warning repeated by a later set is kept once, with the first day it applies.
    /// <list type="bullet">
    /// <item>Every seven days in a row of the cycle, from any position and across its end, hold at least <c>weekly_rest_days_per_6_worked</c> rest
    /// positions (<see cref="ShiftRotationCycle.WindowsShortOfRest"/>). With the one rest day of the law, that is exactly "no more than six days
    /// programmed in a row"; it also means that no calendar week of any crew lacks its rest day.</item>
    /// <item><c>SUPUESTO:</c> the windows start at every position, whatever the anchor, the crews and the first day of the week: the cycle is evaluated
    /// once for every crew it may ever have (a crew is added later, and <c>week_start_day</c> is a versioned parameter that can change). With a cycle
    /// of a multiple of seven days, a crew sees only some of those windows, so the rotation may warn of a week that no crew of today works.</item>
    /// <item>One warning per run of windows that fall short, naming its first position as RN-042 counts them (position 1 is index 0).</item>
    /// </list>
    /// The daily maximum of art. 61, the rest of art. 63 and the weekly maximum of art. 59 of a rotation need the shifts of its positions, read from their
    /// versions: part 3b.
    /// </summary>
    public static IReadOnlyList<ScheduleWarning> OfRotation(ShiftRotationCycle rotation, IReadOnlyList<ScheduleLimits> periods)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        ArgumentNullException.ThrowIfNull(periods);
        List<ScheduleWarning> warnings = [];
        foreach (var limits in periods)
        {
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

    /// <summary>Adds a warning unless an earlier set already gave the same one.</summary>
    private static void Add(List<ScheduleWarning> warnings, ScheduleWarning warning)
    {
        if (!warnings.Exists(existing => existing.Code == warning.Code && existing.Day == warning.Day && existing.Message == warning.Message))
        {
            warnings.Add(warning);
        }
    }

    /// <summary>Hours with at most two decimals and a point (<c>7.5</c>, <c>48</c>).</summary>
    private static string Hours(Duration duration) => decimal.Round((decimal)duration.TotalMinutes / 60m, 2).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A number of days in Spanish (<c>0 días</c>, <c>1 día</c>, <c>2 días</c>).</summary>
    private static string Days(int days) => days.ToString(CultureInfo.InvariantCulture) + (days == 1 ? " día" : " días");

    private static string Code(IsoDayOfWeek weekday) => DayCodes[(int)weekday - 1];

    private static string Name(IsoDayOfWeek weekday) => DayNames[(int)weekday - 1];

    private static string TypeName(WorkdayType type) => type switch
    {
        WorkdayType.Day => "diurna",
        WorkdayType.Night => "nocturna",
        _ => "mixta",
    };

    /// <summary>The first date on or after <paramref name="date"/> that falls on <paramref name="weekday"/>.</summary>
    private static LocalDate OnOrAfter(LocalDate date, IsoDayOfWeek weekday) => date.PlusDays(((int)weekday - (int)date.DayOfWeek + 7) % 7);
}
