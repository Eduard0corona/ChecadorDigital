using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// The schedule that governs a day (RN-040 step 2): the assignment chosen and the version of its template in force on the day or, for an assignment of a
/// rotation (BLK-F2-003 part 3e), the version the position of the day names.
/// </summary>
/// <param name="AssignmentId">The assignment.</param>
/// <param name="Level">Its level.</param>
/// <param name="TargetId">Its target; null for the whole tenant.</param>
/// <param name="Ambiguous">
/// Whether it won among the assignments of several teams, or of several groups of policies with the same priority, by the tie-break
/// (<see cref="ChosenAssignment.Ambiguous"/>).
/// </param>
/// <param name="WorkScheduleId">The template; null on a rest position of a rotation.</param>
/// <param name="VersionId">
/// The version of the template in force on the day (RN-040: "se usa la versión de la plantilla vigente en d") or, with a rotation, the version of the shift
/// of the day; null on a rest position of a rotation.
/// </param>
/// <param name="VersionNumber">Its number; null on a rest position of a rotation.</param>
/// <param name="Unscheduled">Whether the template is <c>Unscheduled</c> (RN-044); never with a rotation.</param>
/// <param name="TemplateKind">The kind of the template (06 ENT-WorkSchedule <c>Kind</c>); null on a rest position of a rotation.</param>
internal sealed record DaySchedule(
    Guid AssignmentId,
    ScheduleAssignmentTarget Level,
    Guid? TargetId,
    bool Ambiguous,
    Guid? WorkScheduleId,
    Guid? VersionId,
    int? VersionNumber,
    bool Unscheduled,
    string? TemplateKind)
{
    /// <summary>The rotation of the assignment (06 ENT-ShiftRotation); null for an assignment of a template.</summary>
    public Guid? ShiftRotationId { get; init; }

    /// <summary>The crew of the rotation the worker follows; null for an assignment of a template.</summary>
    public string? CrewCode { get; init; }

    /// <summary>RN-042 <c>pos(d)</c>, from 0 (position 15 of the cycle of RF-TUR-003 CA1 is 14); null for an assignment of a template.</summary>
    public int? RotationPosition { get; init; }
}

/// <summary>
/// The change of shift of a day (RN-040 step 1; 06 ENT-ShiftOverride; BLK-F2-003 part 3f): the shift of a day of a version of a template, or rest, that
/// the day schedules instead of what its assignment says, and whether it designates a holiday to be worked (art. 75).
/// </summary>
/// <param name="OverrideId">The change (06 ENT-ShiftOverride).</param>
/// <param name="WorkScheduleId">The template of the shift; null for rest.</param>
/// <param name="VersionId">The version of the shift; null for rest.</param>
/// <param name="VersionNumber">Its number; null for rest.</param>
/// <param name="TemplateKind">The kind of its template (<c>Fixed</c> or <c>WeeklyVariable</c>); null for rest.</param>
/// <param name="IsHolidayWorkDesignation">Whether it designates a holiday of the day to be worked (06 <c>IsHolidayWorkDesignation</c>).</param>
internal sealed record DayOverride(Guid OverrideId, Guid? WorkScheduleId, Guid? VersionId, int? VersionNumber, string? TemplateKind, bool IsHolidayWorkDesignation)
{
    /// <summary>Whether the change gives the day rest.</summary>
    public bool IsRest => VersionId is null;
}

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
/// <param name="Schedule">
/// The assignment and version of RN-040 step 2 (or the rotation, its crew and its position); null when no assignment does (step 3). With a change of shift
/// (<see cref="Override"/>), the assignment it replaces on that day.
/// </param>
/// <param name="Kind">Its kind (RN-041).</param>
/// <param name="IsHoliday">Whether a mandatory rest day applies (RN-041 <c>IsHoliday</c>): also on a <see cref="DayKind.RestDay"/>, which stays a rest day.</param>
/// <param name="DesignatedToWork">
/// Whether the worker is designated to work on that holiday (art. 75, RN-041 <c>DesignatedToWork</c>): only by a change of shift of the day that
/// designates it (<see cref="EffectiveDays.Override"/>), and only on a holiday.
/// </param>
/// <param name="Holidays">The mandatory rest days that apply, national first and then by calendar.</param>
/// <param name="Scheduled">
/// The scheduled day (segments, breaks, <c>S_d</c>, <c>ExpectedStart</c>, <c>ExpectedEnd</c>, <c>ContinuousShift</c>): only on a programmed day, a
/// <see cref="DayKind.Workday"/> of a fixed or weekly schedule, a shift of a rotation or of a change of shift (also on a <see cref="DayKind.RestDay"/>,
/// which stays a rest day), or a holiday a change of shift designates to be worked. Null on a free day, a holiday without designation, a day without
/// schedule and a day of a flexible schedule.
/// </param>
/// <param name="Classification">The classification of the scheduled day (RN-045) with the values in force on its date; null with no scheduled day.</param>
/// <param name="Flexible">
/// The day of a flexible schedule (band, <c>LateRef</c>, <c>S_d</c>; RN-043, <see cref="FlexibleSchedule.Resolve"/>): only on a
/// <see cref="DayKind.Workday"/> of a flexible schedule (BLK-F2-003 part 3g) without a change of shift, which replaces it on that day, with its
/// classification in <paramref name="Classification"/>; null otherwise.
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
    /// <summary>The change of shift of the day (RN-040 step 1), which wins over <see cref="Schedule"/>; null without one.</summary>
    public DayOverride? Override { get; init; }

    /// <summary>
    /// Whether the day is "sin horario" (RN-044): no change of shift and no assignment govern it, or the template assigned is <c>Unscheduled</c>. Entries
    /// and exits are recorded and <c>W_d</c> computed, without lateness, early exits, automatic absences or reminders of entry.
    /// </summary>
    public bool Unscheduled => Override is null && (Schedule is null || Schedule.Unscheduled);

    /// <summary>
    /// Whether the day is programmed (RN-047): it schedules hours, those of a fixed, weekly or rotating day or of a change of shift (<see cref="Scheduled"/>)
    /// or those of a day of a flexible schedule (<see cref="Flexible"/>).
    /// </summary>
    public bool IsProgrammed => Scheduled is not null || Flexible is not null;

    /// <summary>
    /// <c>S_d</c>, what the day programs (RN-047 "Σ S_d de la semana"): <see cref="ScheduledDay.Scheduled"/>, or <see cref="FlexibleDay.Scheduled"/> on a
    /// day of a flexible schedule (RN-043: <c>T_d</c>, or <c>L_d</c> with a weekly target); zero on a day not programmed.
    /// </summary>
    public Duration ProgrammedTime => Scheduled?.Scheduled ?? Flexible?.Scheduled ?? Duration.Zero;
}

/// <summary>The steps of RN-040 on a day, once the change of shift, or the assignment and the version, are chosen, with the kinds of RN-041.</summary>
internal static class EffectiveDays
{
    /// <summary>
    /// The effective day with its change of shift (RN-040 step 1, RN-042: "las sobrescrituras por fecha prevalecen"; BLK-F2-003 part 3f) on top of the day
    /// that steps 2 and 3 give (<paramref name="day"/>). RF-TUR-003 CA2: it changes only that day; the kind of every other day stays.
    /// <list type="bullet">
    /// <item>A shift makes the day a <see cref="DayKind.Workday"/>, resolved in the zone of the date (RN-003) and classified (RN-045). On a holiday it is a
    /// <see cref="DayKind.Holiday"/>: with the designation of art. 75 (RN-041 <c>DesignatedToWork</c>) it is resolved and evaluated as a programmed day;
    /// without it (a holiday of a calendar published after the change), nothing is scheduled, as on a holiday of a template.</item>
    /// <item><c>SUPUESTO</c> of part 3f: the change does not move the designated rest day of the week (RN-041). A shift on a
    /// <see cref="DayKind.RestDay"/> leaves it a rest day, with the shift scheduled (and with the designation of art. 75 when a holiday falls on it), so
    /// that the work on it stays rest day work (RN-049 <c>RestDayWorkMinutes</c>, art. 73). Rest leaves a <see cref="DayKind.RestDay"/> as it is, and makes
    /// any other day a <see cref="DayKind.NonWorkingDay"/>, or a <see cref="DayKind.Holiday"/> when one applies: an additional free day.</item>
    /// <item>On a day of a flexible schedule (part 3g) the change replaces the flexible day as it replaces a fixed one: the day keeps no
    /// <see cref="EffectiveDay.Flexible"/>, so that rest programs nothing and a shift programs only its own hours.</item>
    /// </list>
    /// </summary>
    /// <param name="day">The day without the change (RN-040 steps 2 and 3), with its zone and its holidays.</param>
    /// <param name="change">The change of shift of the day.</param>
    /// <param name="shift">The day of the version the change names; null for rest.</param>
    /// <param name="rules">The legal values in force on the day; needed only with a shift.</param>
    public static EffectiveDay Override(EffectiveDay day, DayOverride change, DayDefinition? shift, DayRules? rules)
    {
        ArgumentNullException.ThrowIfNull(day);
        ArgumentNullException.ThrowIfNull(change);
        if (day.Override is not null)
        {
            throw new ArgumentException("A day has one change of shift at most (UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate).", nameof(day));
        }

        if ((shift is null) != change.IsRest)
        {
            throw new ArgumentException("The day of a version goes with a change to a shift, and only with one.", nameof(shift));
        }

        if (shift is null)
        {
            var free = day.Kind == DayKind.RestDay ? DayKind.RestDay : day.IsHoliday ? DayKind.Holiday : DayKind.NonWorkingDay;
            return day with { Kind = free, DesignatedToWork = false, Scheduled = null, Classification = null, Flexible = null, Override = change };
        }

        ArgumentNullException.ThrowIfNull(rules);
        var designated = day.IsHoliday && change.IsHolidayWorkDesignation;
        var scheduled = !day.IsHoliday || designated ? shift.Resolve(day.Date, day.Zone) : null;
        return day with
        {
            Kind = day.Kind == DayKind.RestDay ? DayKind.RestDay : day.IsHoliday ? DayKind.Holiday : DayKind.Workday,
            DesignatedToWork = designated,
            Scheduled = scheduled,
            Classification = scheduled?.Classify(rules.Night, rules.MixedNightThreshold),
            Flexible = null,
            Override = change,
        };
    }

    /// <summary>
    /// The effective day of a worker who follows a rotation (RN-040 step 2 with an assignment of a rotation, RN-042; BLK-F2-003 part 3e).
    /// <list type="bullet">
    /// <item>The kind of the day without holidays is the one of the cycle for the offset of the crew (<see cref="ShiftRotationCycle.KindOf"/>, part 3a):
    /// a shift is a <see cref="DayKind.Workday"/>; of the rest positions of its calendar week, the designated ones are <see cref="DayKind.RestDay"/>
    /// (<c>SUPUESTO</c> 5 of the block, <c>PA-F2-003-1</c>). The holidays come on top as for a template: a mandatory rest day makes a
    /// <see cref="DayKind.Workday"/> or a <see cref="DayKind.NonWorkingDay"/> a <see cref="DayKind.Holiday"/> and leaves a <see cref="DayKind.RestDay"/>
    /// as it is.</item>
    /// <item>Only a <see cref="DayKind.Workday"/> is resolved: the day of the version its position names (<see cref="RotationShift"/>), in the zone of the
    /// date (RN-003), and classified (RN-045). <c>SUPUESTO</c> of part 3e: the position names a version and a day of the week of it, so the shift is that
    /// day of that version whatever the day of the week of the date and whatever version of its template is in force on it.</item>
    /// </list>
    /// </summary>
    /// <param name="date">The day.</param>
    /// <param name="zone">The reference zone.</param>
    /// <param name="schedule">The assignment of the rotation and what the position of the day names.</param>
    /// <param name="cycle">The cycle of the rotation.</param>
    /// <param name="offset">The offset of the crew.</param>
    /// <param name="versions">The definition of each version the shifts of the cycle name.</param>
    /// <param name="holidays">The mandatory rest days that apply to the worker on the day.</param>
    /// <param name="rules">The legal values in force on the day.</param>
    public static EffectiveDay Resolve(
        LocalDate date,
        DateTimeZone zone,
        DaySchedule schedule,
        ShiftRotationCycle cycle,
        int offset,
        IReadOnlyDictionary<Guid, ScheduleDefinition> versions,
        IReadOnlyList<DayHoliday> holidays,
        DayRules rules)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(cycle);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(holidays);
        ArgumentNullException.ThrowIfNull(rules);
        if (schedule.ShiftRotationId is null || schedule.Unscheduled)
        {
            throw new ArgumentException("A day of a rotation goes with an assignment of a rotation.", nameof(schedule));
        }

        var isHoliday = holidays.Count > 0;
        var kind = cycle.KindOf(date, offset, rules.WeekStart, rules.RestDaysPerWeek) switch
        {
            DayKind.Workday or DayKind.NonWorkingDay when isHoliday => DayKind.Holiday,
            var other => other,
        };
        ScheduledDay? scheduled = null;
        if (kind == DayKind.Workday && cycle.On(date, offset).Shift is { } shift)
        {
            if (!versions.TryGetValue(shift.WorkScheduleVersionId, out var definition) || !definition.Days.TryGetValue(shift.Day, out var day))
            {
                throw new ArgumentException($"The version {shift.WorkScheduleVersionId} of a shift is not given or does not work {shift.Day}.", nameof(versions));
            }

            scheduled = day.Resolve(date, zone);
        }

        return new EffectiveDay(
            date, zone, schedule, kind, isHoliday, false, holidays, scheduled, scheduled?.Classify(rules.Night, rules.MixedNightThreshold));
    }

    /// <summary>
    /// The effective day.
    /// <list type="bullet">
    /// <item>With a fixed or weekly definition, the kind of the day of the week without holidays (<see cref="ScheduleDefinition.KindOf"/>); a mandatory
    /// rest day makes a <see cref="DayKind.Workday"/> or a <see cref="DayKind.NonWorkingDay"/> a <see cref="DayKind.Holiday"/> and leaves a
    /// <see cref="DayKind.RestDay"/> as it is, with <c>IsHoliday</c>.</item>
    /// <item>Only a <see cref="DayKind.Workday"/> is resolved in the zone (<see cref="DayDefinition.Resolve"/>) and classified (RN-045). A holiday is
    /// designated to be worked only by a change of shift of the day (<see cref="Override"/>).</item>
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
    /// the zone (<see cref="FlexibleSchedule.Resolve"/>) with the legal values in force on the day (<c>SUPUESTO</c> 42). <c>S_d</c> of a weekly target is
    /// at most <paramref name="under16DailyMax"/> while the worker is under 16 (RN-043, RN-046; part 3i, which replaces <c>SUPUESTO</c> 46).
    /// </summary>
    /// <param name="date">The day.</param>
    /// <param name="zone">The reference zone.</param>
    /// <param name="schedule">The assignment and the version that govern it, of a <c>Flexible</c> template.</param>
    /// <param name="flexible">The flexible schedule of that version.</param>
    /// <param name="holidays">The mandatory rest days that apply to the worker on the day.</param>
    /// <param name="rules">The legal values of the kinds of day in force on the day.</param>
    /// <param name="limits">The legal values that classify the day and give its daily maximum, in force on the day.</param>
    /// <param name="under16DailyMax"><c>minors_u16_daily_max_hours</c> in force on the day when the worker is under 16 that day; null otherwise.</param>
    public static EffectiveDay Resolve(
        LocalDate date,
        DateTimeZone zone,
        DaySchedule schedule,
        FlexibleSchedule flexible,
        IReadOnlyList<DayHoliday> holidays,
        DayRules rules,
        ScheduleLimits limits,
        Duration? under16DailyMax = null)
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
        var day = kind == DayKind.Workday ? flexible.Resolve(date, zone, limits, under16DailyMax) : null;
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
