using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// The designation of the weekly rest among the free days of a week (RN-041, art. 69 and 71), shared by the weekly templates
/// (<see cref="ScheduleDefinition.RestDays"/>) and the rotations (<see cref="ShiftRotationCycle.RestDays"/>).
/// </summary>
internal static class WeeklyRest
{
    /// <summary>
    /// The designated rest days among <paramref name="freeDays"/>, which come in the order of the week (from <c>week_start_day</c>, RN-006): Sunday first
    /// when it is free (art. 71), then the other free days in that order, as many as <paramref name="restDaysPerWeek"/>
    /// (<c>weekly_rest_days_per_6_worked</c>), or fewer when the week has fewer free days (RN-047 warns of that week).
    /// </summary>
    /// <typeparam name="T">A day of the week or a date.</typeparam>
    /// <param name="freeDays">The free days of the week, in the order of the week.</param>
    /// <param name="dayOfWeek">The day of the week of each one.</param>
    /// <param name="restDaysPerWeek">The designated rest days a week needs, at least one.</param>
    public static IReadOnlyList<T> Designate<T>(IReadOnlyList<T> freeDays, Func<T, IsoDayOfWeek> dayOfWeek, int restDaysPerWeek)
    {
        ArgumentNullException.ThrowIfNull(freeDays);
        ArgumentNullException.ThrowIfNull(dayOfWeek);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restDaysPerWeek);
        IEnumerable<T> designated = freeDays.Any(day => dayOfWeek(day) == IsoDayOfWeek.Sunday)
            ? [.. freeDays.Where(day => dayOfWeek(day) == IsoDayOfWeek.Sunday), .. freeDays.Where(day => dayOfWeek(day) != IsoDayOfWeek.Sunday)]
            : freeDays;
        return [.. designated.Take(restDaysPerWeek)];
    }

    /// <summary>
    /// The designated rest days of a week whose days worked are those for which <paramref name="worked"/> is true (<see cref="Designate{T}"/> over the
    /// free days in the order of the week from <paramref name="weekStart"/>): the same rule for a weekly template (<see cref="ScheduleDefinition.RestDays"/>)
    /// and a flexible one (<see cref="FlexibleSchedule.RestDays"/>).
    /// </summary>
    /// <param name="weekStart">The first day of the week (<c>week_start_day</c>, RN-006).</param>
    /// <param name="restDaysPerWeek">The designated rest days a week needs (<c>weekly_rest_days_per_6_worked</c>), at least one.</param>
    /// <param name="worked">Whether a day of the week is worked.</param>
    public static IReadOnlyList<IsoDayOfWeek> OfWeek(IsoDayOfWeek weekStart, int restDaysPerWeek, Func<IsoDayOfWeek, bool> worked)
    {
        CheckWeekStart(weekStart);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restDaysPerWeek);
        ArgumentNullException.ThrowIfNull(worked);
        var free = Enumerable.Range(0, 7)
            .Select(day => (IsoDayOfWeek)((((int)weekStart - 1 + day) % 7) + 1))
            .Where(day => !worked(day))
            .ToList();
        return Designate(free, static day => day, restDaysPerWeek);
    }

    /// <summary>Refuses a first day of the week that is not a day of the week (<see cref="IsoDayOfWeek.None"/> or out of range).</summary>
    public static void CheckWeekStart(IsoDayOfWeek weekStart)
    {
        if (weekStart is < IsoDayOfWeek.Monday or > IsoDayOfWeek.Sunday)
        {
            throw new ArgumentOutOfRangeException(nameof(weekStart), weekStart, "The week starts on a day of the week.");
        }
    }
}
