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
    private static LocalDate OnOrAfter(LocalDate date, IsoDayOfWeek weekday) => date.PlusDays(((int)weekday - (int)date.DayOfWeek + 7) % 7);

    private static WorkdayType Restrictive(WorkdayType current, WorkdayType day) => (current, day) switch
    {
        (WorkdayType.Night, _) or (_, WorkdayType.Night) => WorkdayType.Night,
        (WorkdayType.Mixed, _) or (_, WorkdayType.Mixed) => WorkdayType.Mixed,
        _ => WorkdayType.Day,
    };
}
