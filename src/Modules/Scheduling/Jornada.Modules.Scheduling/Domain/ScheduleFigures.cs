using System.Collections.Frozen;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>What a version stores from its definition (06 ENT-WorkScheduleVersion): its type of workday, its weekly minutes and the minutes of each day.</summary>
/// <param name="ScheduledWorkdayType">The most restrictive type of its days (<see cref="ScheduleFigures.Of"/>).</param>
/// <param name="WeeklyScheduledMinutes">Σ S_d of the days of the week.</param>
/// <param name="DailyScheduledMinutes">S_d of each day worked, in minutes.</param>
internal sealed record VersionFigures(WorkdayType ScheduledWorkdayType, int WeeklyScheduledMinutes, FrozenDictionary<IsoDayOfWeek, int> DailyScheduledMinutes);

/// <summary>The figures of a template version, computed once when it is saved.</summary>
internal static class ScheduleFigures
{
    /// <summary>A template with no day worked (<c>Unscheduled</c>, RN-044): <c>{"days":{}}</c>.</summary>
    public static ScheduleDefinition Unscheduled { get; } = new(FrozenDictionary<IsoDayOfWeek, DayDefinition>.Empty);

    /// <summary>
    /// The figures of <paramref name="definition"/>. A template has no zone: its days are read in wall-clock time (UTC, which has no change of hour), so a
    /// day is what its hours say; the day of a worker in a zone with a change of hour is the business of RN-040 on that date (RN-003). Each day is
    /// classified with RN-045 and the parameters in force on the first day of the version (<paramref name="night"/>,
    /// <paramref name="mixedNightThreshold"/>), and the version takes the most restrictive type of its days (<c>Night</c>, then <c>Mixed</c>, then
    /// <c>Day</c>: the one with the shortest legal maximum, art. 61). SUPUESTO (PREGUNTA ABIERTA of the block): a type per version, not per day; a
    /// template with no day worked is <c>Day</c> (no night minute, RN-045).
    /// </summary>
    /// <param name="definition">The definition of the version.</param>
    /// <param name="validFrom">The first day of the version: the week that starts on it gives each day a date.</param>
    /// <param name="night">The night window (<c>L.shift_window.night</c>) in force on <paramref name="validFrom"/>.</param>
    /// <param name="mixedNightThreshold">The night time from which a workday is night (<c>L.mixed_night_threshold_hours</c>) in force on <paramref name="validFrom"/>.</param>
    public static VersionFigures Of(ScheduleDefinition definition, LocalDate validFrom, NightWindow night, Duration mixedNightThreshold)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(night);
        var type = WorkdayType.Day;
        foreach (var day in Resolve(definition, validFrom))
        {
            type = Restrictive(type, day.Classify(night, mixedNightThreshold).Type);
        }

        var daily = DailyMinutes(definition, validFrom);
        return new VersionFigures(type, daily.Values.Sum(), daily);
    }

    /// <summary>S_d of each day worked, in minutes, in wall-clock time (<see cref="Of"/>): what the hours of the day say, with no parameter.</summary>
    /// <param name="definition">The definition of the version.</param>
    /// <param name="validFrom">The first day of the version.</param>
    public static FrozenDictionary<IsoDayOfWeek, int> DailyMinutes(ScheduleDefinition definition, LocalDate validFrom)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Resolve(definition, validFrom).ToFrozenDictionary(static day => day.Date.DayOfWeek, static day => (int)day.Scheduled.TotalMinutes);
    }

    /// <summary>
    /// The figures of a version of a flexible schedule (RN-043; BLK-F2-003 part 3g), read in UTC on the week that starts on <paramref name="validFrom"/>, as
    /// those of a template:
    /// <list type="bullet">
    /// <item>Its type is the most restrictive of its days classified by <see cref="FlexibleSchedule.Resolve"/> (from <c>bandStart</c>, <c>SUPUESTO</c> 10 and
    /// 24) with the legal values in force on <paramref name="validFrom"/> (<c>SUPUESTO</c> 39).</item>
    /// <item>Its weekly minutes are what it schedules in a week: <c>T_d</c> × its days with a daily target, <c>T_w</c> with a weekly one (<c>SUPUESTO</c> 37:
    /// RN-081 takes <c>T_w</c> as the ordinary week, and <c>S_d = L_d</c> is the daily cap of RN-080).</item>
    /// <item>Its minutes of each day are <see cref="DailyMinutes(FlexibleSchedule)"/>.</item>
    /// </list>
    /// </summary>
    /// <param name="schedule">The flexible schedule of the version.</param>
    /// <param name="validFrom">The first day of the version.</param>
    /// <param name="limits">The legal values in force on <paramref name="validFrom"/>.</param>
    public static VersionFigures Of(FlexibleSchedule schedule, LocalDate validFrom, ScheduleLimits limits)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        ArgumentNullException.ThrowIfNull(limits);
        var type = WorkdayType.Day;
        foreach (var weekday in schedule.Days)
        {
            type = Restrictive(type, schedule.Resolve(OnOrAfter(validFrom, weekday), DateTimeZone.Utc, limits).Classification.Type);
        }

        return new VersionFigures(type, (int)Weekly(schedule).TotalMinutes, DailyMinutes(schedule));
    }

    /// <summary>
    /// <c>S_d</c> of each day worked of a flexible schedule, in minutes, with no parameter: <c>T_d</c> with a daily target. With a weekly target there is
    /// none, because <c>S_d = L_d</c> is a legal value of the date and of the type of the day (RN-043, RN-046; <c>SUPUESTO</c> 38).
    /// </summary>
    public static FrozenDictionary<IsoDayOfWeek, int> DailyMinutes(FlexibleSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return schedule.DailyTarget is { } target
            ? schedule.Days.ToFrozenDictionary(static weekday => weekday, _ => (int)target.TotalMinutes)
            : FrozenDictionary<IsoDayOfWeek, int>.Empty;
    }

    /// <summary>What a flexible schedule programs in a week: <c>T_d</c> × its days, or <c>T_w</c> (<c>SUPUESTO</c> 37).</summary>
    public static Duration Weekly(FlexibleSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return schedule.WeeklyTarget ?? schedule.DailyTarget!.Value * schedule.Days.Count;
    }

    /// <summary>
    /// Whether every day worked has the same segments, breaks and continuity: a <c>Fixed</c> template (SUPUESTO, PREGUNTA ABIERTA of the block: fixed is
    /// the same hours each day worked; days that differ are <c>WeeklyVariable</c>).
    /// </summary>
    public static bool SameEveryDay(ScheduleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var first = definition.Days.Values.FirstOrDefault();
        return first is null || definition.Days.Values.All(day =>
            day.Continuous == first.Continuous && day.Segments.SequenceEqual(first.Segments) && day.Breaks.SequenceEqual(first.Breaks));
    }

    /// <summary>Each day worked of the week that starts on <paramref name="validFrom"/>, in UTC.</summary>
    private static IEnumerable<ScheduledDay> Resolve(ScheduleDefinition definition, LocalDate validFrom) =>
        definition.Days.Select(pair => pair.Value.Resolve(OnOrAfter(validFrom, pair.Key), DateTimeZone.Utc));

    /// <summary>The first date on or after <paramref name="date"/> that falls on <paramref name="weekday"/>.</summary>
    internal static LocalDate OnOrAfter(LocalDate date, IsoDayOfWeek weekday) => date.PlusDays(((int)weekday - (int)date.DayOfWeek + 7) % 7);

    private static WorkdayType Restrictive(WorkdayType current, WorkdayType day) => (current, day) switch
    {
        (WorkdayType.Night, _) or (_, WorkdayType.Night) => WorkdayType.Night,
        (WorkdayType.Mixed, _) or (_, WorkdayType.Mixed) => WorkdayType.Mixed,
        _ => WorkdayType.Day,
    };
}
