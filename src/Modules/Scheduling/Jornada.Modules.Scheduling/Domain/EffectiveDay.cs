using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>The schedule that governs a day (RN-040 step 2): the assignment chosen and the version of its template in force on the day.</summary>
/// <param name="AssignmentId">The assignment.</param>
/// <param name="Level">Its level.</param>
/// <param name="TargetId">Its target; null for the whole tenant.</param>
/// <param name="Ambiguous">
/// Whether it won among the assignments of several teams, or of several groups of policies with the same priority, by the tie-break
/// (<see cref="ChosenAssignment.Ambiguous"/>).
/// </param>
/// <param name="WorkScheduleId">The template.</param>
/// <param name="VersionId">The version of the template in force on the day (RN-040: "se usa la versión de la plantilla vigente en d").</param>
/// <param name="VersionNumber">Its number.</param>
/// <param name="Unscheduled">Whether the template is <c>Unscheduled</c> (RN-044).</param>
/// <param name="TemplateKind">The kind of the template (06 ENT-WorkSchedule <c>Kind</c>).</param>
internal sealed record DaySchedule(
    Guid AssignmentId,
    ScheduleAssignmentTarget Level,
    Guid? TargetId,
    bool Ambiguous,
    Guid WorkScheduleId,
    Guid VersionId,
    int VersionNumber,
    bool Unscheduled,
    string TemplateKind);

/// <summary>A mandatory rest day that applies to the worker on a day (RN-048), with where it comes from, as <c>GET /holidays</c> shows it.</summary>
/// <param name="Source"><c>National</c> (art. 74, from the catalogue) or <c>Calendar</c>.</param>
/// <param name="Kind"><c>Statutory</c>, <c>Election</c>, <c>Company</c>, <c>Cct</c> or <c>ElectionLocal</c>.</param>
/// <param name="Key">The key of the catalogue (<c>holiday.new_year</c>…), for a day of art. 74.</param>
/// <param name="HolidayCalendarId">The calendar, for a day of a calendar or a local election it includes.</param>
internal sealed record DayHoliday(string Source, string Kind, string? Key, Guid? HolidayCalendarId);

/// <summary>The legal values a scheduled day is resolved with, in force on its date (AI-01 §4, invariant 7: never constants).</summary>
/// <param name="WeekStart">The first day of the week (<c>week_start_day</c>, RN-006).</param>
/// <param name="RestDaysPerWeek">The designated rest days a week needs (<c>weekly_rest_days_per_6_worked</c>, RN-041).</param>
/// <param name="Night">The night window (<c>shift_window.night</c>, RN-045).</param>
/// <param name="MixedNightThreshold">The threshold of a mixed workday (<c>mixed_night_threshold_hours</c>, RN-045).</param>
internal sealed record DayRules(IsoDayOfWeek WeekStart, int RestDaysPerWeek, NightWindow Night, Duration MixedNightThreshold);

/// <summary>
/// The effective schedule of a worker on a day (RN-040), with its kind (RN-041) and its holidays (RN-048).
/// </summary>
/// <param name="Date">The day (<c>WorkdayDate</c>).</param>
/// <param name="Zone">The reference zone its hours are converted in (RN-002, RN-003).</param>
/// <param name="Schedule">The assignment and version that govern it; null when no assignment does (RN-040 step 3).</param>
/// <param name="Kind">Its kind (RN-041).</param>
/// <param name="IsHoliday">Whether a mandatory rest day applies (RN-041 <c>IsHoliday</c>): also on a <see cref="DayKind.RestDay"/>, which stays a rest day.</param>
/// <param name="DesignatedToWork">
/// Whether the worker is designated to work on that holiday (art. 75, RN-041 <c>DesignatedToWork</c>). Always false until the overrides of a day
/// (06 ENT-ShiftOverride) exist.
/// </param>
/// <param name="Holidays">The mandatory rest days that apply, national first and then by calendar.</param>
/// <param name="Scheduled">
/// The scheduled day (segments, breaks, <c>S_d</c>, <c>ExpectedStart</c>, <c>ExpectedEnd</c>, <c>ContinuousShift</c>): only on a programmed day, a
/// <see cref="DayKind.Workday"/> of a fixed or weekly schedule. Null on a free day, a holiday without designation, a day without schedule and a day of a
/// flexible schedule.
/// </param>
/// <param name="Classification">The classification of the scheduled day (RN-045) with the values in force on its date; null with no scheduled day.</param>
/// <param name="Flexible">
/// The day of a flexible schedule (band, <c>LateRef</c>, <c>S_d</c>; RN-043, <see cref="FlexibleSchedule.Resolve"/>): only on a
/// <see cref="DayKind.Workday"/> of a flexible schedule (BLK-F2-003 part 3g), with its classification in <paramref name="Classification"/>; null otherwise.
/// </param>
internal sealed record EffectiveDay(
    LocalDate Date,
    DateTimeZone Zone,
    DaySchedule? Schedule,
    DayKind Kind,
    bool IsHoliday,
    bool DesignatedToWork,
    IReadOnlyList<DayHoliday> Holidays,
    ScheduledDay? Scheduled,
    WorkdayClassification? Classification,
    FlexibleDay? Flexible = null)
{
    /// <summary>
    /// Whether the day is "sin horario" (RN-044): no assignment governs it, or the template assigned is <c>Unscheduled</c>. Entries and exits are recorded
    /// and <c>W_d</c> computed, without lateness, early exits, automatic absences or reminders of entry.
    /// </summary>
    public bool Unscheduled => Schedule is null || Schedule.Unscheduled;
}

/// <summary>Steps 2 and 3 of RN-040 on a day, once the assignment and the version are chosen, with the kinds of RN-041.</summary>
internal static class EffectiveDays
{
    /// <summary>
    /// The effective day.
    /// <list type="bullet">
    /// <item>With a fixed or weekly definition, the kind of the day of the week without holidays (<see cref="ScheduleDefinition.KindOf"/>); a mandatory
    /// rest day makes a <see cref="DayKind.Workday"/> or a <see cref="DayKind.NonWorkingDay"/> a <see cref="DayKind.Holiday"/> and leaves a
    /// <see cref="DayKind.RestDay"/> as it is, with <c>IsHoliday</c>.</item>
    /// <item>Only a <see cref="DayKind.Workday"/> is resolved in the zone (<see cref="DayDefinition.Resolve"/>) and classified (RN-045). A holiday designated to
    /// work would be too, but none is designated yet.</item>
    /// <item><c>SUPUESTO:</c> a day "sin horario" (RN-044) is a <see cref="DayKind.Workday"/> with nothing scheduled, or a <see cref="DayKind.Holiday"/> when one
    /// applies (RN-049 counts the work on it). RN-044 speaks of "días de descanso declarados", but nothing declares them yet: no day of a worker without
    /// schedule is a rest day.</item>
    /// </list>
    /// </summary>
    /// <param name="date">The day.</param>
    /// <param name="zone">The reference zone.</param>
    /// <param name="schedule">The assignment and version that govern it; null without one.</param>
    /// <param name="definition">The definition of that version; null without schedule or for an <c>Unscheduled</c> template.</param>
    /// <param name="holidays">The mandatory rest days that apply to the worker on the day.</param>
    /// <param name="rules">The legal values in force on the day; needed only with a definition.</param>
    public static EffectiveDay Resolve(
        LocalDate date, DateTimeZone zone, DaySchedule? schedule, ScheduleDefinition? definition, IReadOnlyList<DayHoliday> holidays, DayRules? rules)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(holidays);
        if ((definition is null) != (schedule is null || schedule.Unscheduled))
        {
            throw new ArgumentException("A definition goes with a fixed or weekly schedule, and only with one.", nameof(definition));
        }

        var isHoliday = holidays.Count > 0;
        if (definition is null)
        {
            return new EffectiveDay(date, zone, schedule, isHoliday ? DayKind.Holiday : DayKind.Workday, isHoliday, false, holidays, null, null);
        }

        ArgumentNullException.ThrowIfNull(rules);
        var weekday = date.DayOfWeek;
        var kind = WithHolidays(definition.KindOf(weekday, rules.WeekStart, rules.RestDaysPerWeek), isHoliday);
        var scheduled = kind == DayKind.Workday ? definition.Days[weekday].Resolve(date, zone) : null;
        return new EffectiveDay(
            date, zone, schedule, kind, isHoliday, false, holidays, scheduled, scheduled?.Classify(rules.Night, rules.MixedNightThreshold));
    }

    /// <summary>
    /// The effective day of a flexible schedule (RN-043; BLK-F2-003 part 3g), with the rules of a weekly template: the kind of its day of the week
    /// (<see cref="FlexibleSchedule.KindOf"/>, <c>SUPUESTO</c> 27) with the holidays of RN-048 over it, and only a <see cref="DayKind.Workday"/> resolved in
    /// the zone (<see cref="FlexibleSchedule.Resolve"/>) with the legal values in force on the day (<c>SUPUESTO</c> 42). <c>SUPUESTO</c> 46: no worker is
    /// under 16 until part 3i passes their age, so <c>S_d</c> of a weekly target has no cap of a minor.
    /// </summary>
    /// <param name="date">The day.</param>
    /// <param name="zone">The reference zone.</param>
    /// <param name="schedule">The assignment and the version that govern it, of a <c>Flexible</c> template.</param>
    /// <param name="flexible">The flexible schedule of that version.</param>
    /// <param name="holidays">The mandatory rest days that apply to the worker on the day.</param>
    /// <param name="rules">The legal values of the kinds of day in force on the day.</param>
    /// <param name="limits">The legal values that classify the day and give its daily maximum, in force on the day.</param>
    public static EffectiveDay Resolve(
        LocalDate date,
        DateTimeZone zone,
        DaySchedule schedule,
        FlexibleSchedule flexible,
        IReadOnlyList<DayHoliday> holidays,
        DayRules rules,
        ScheduleLimits limits)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(flexible);
        ArgumentNullException.ThrowIfNull(holidays);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(limits);
        if (schedule.Unscheduled)
        {
            throw new ArgumentException("A flexible schedule goes with a template that schedules hours.", nameof(schedule));
        }

        var isHoliday = holidays.Count > 0;
        var kind = WithHolidays(flexible.KindOf(date.DayOfWeek, rules.WeekStart, rules.RestDaysPerWeek), isHoliday);
        var day = kind == DayKind.Workday ? flexible.Resolve(date, zone, limits) : null;
        return new EffectiveDay(date, zone, schedule, kind, isHoliday, false, holidays, null, day?.Classification, day);
    }

    /// <summary>
    /// The kind of a day once its holidays are known (RN-041, RN-048): a mandatory rest day makes a <see cref="DayKind.Workday"/> or a
    /// <see cref="DayKind.NonWorkingDay"/> a <see cref="DayKind.Holiday"/>, and leaves a <see cref="DayKind.RestDay"/> as it is.
    /// </summary>
    private static DayKind WithHolidays(DayKind kind, bool isHoliday) => kind switch
    {
        DayKind.Workday or DayKind.NonWorkingDay when isHoliday => DayKind.Holiday,
        var other => other,
    };
}
