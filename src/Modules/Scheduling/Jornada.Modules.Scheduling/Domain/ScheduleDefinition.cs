using System.Collections.Frozen;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;

namespace Jornada.Modules.Scheduling.Domain;

/// <summary>
/// The definition of a fixed or weekly-variable schedule (<c>DefinitionJson</c> of 06 ENT-WorkScheduleVersion, read by
/// <see cref="ScheduleDefinitionJson.Parse"/>): a <see cref="DayDefinition"/> for each day of the week that is worked; the other days are free.
/// </summary>
/// <param name="Days">The days worked.</param>
internal sealed record ScheduleDefinition(FrozenDictionary<IsoDayOfWeek, DayDefinition> Days)
{
    /// <summary>
    /// The kind of a day of the week without holidays (RN-041): a day worked is a <see cref="DayKind.Workday"/>; of the free days,
    /// <paramref name="restDaysPerWeek"/> are designated rest (<see cref="DayKind.RestDay"/>, <see cref="RestDays"/>) and the others are
    /// <see cref="DayKind.NonWorkingDay"/>.
    /// </summary>
    public DayKind KindOf(IsoDayOfWeek day, IsoDayOfWeek weekStart, int restDaysPerWeek) =>
        Days.ContainsKey(day) ? DayKind.Workday
        : RestDays(weekStart, restDaysPerWeek).Contains(day) ? DayKind.RestDay
        : DayKind.NonWorkingDay;

    /// <summary>
    /// The designated rest days of a week (RN-041, art. 69 and 71): Sunday first when it is free, then the other free days from the first day of the week
    /// (<c>week_start_day</c>, RN-006), as many as <c>weekly_rest_days_per_6_worked</c> asks, or fewer when the week has fewer free days (RN-047 warns of
    /// that week).
    /// </summary>
    public IReadOnlyList<IsoDayOfWeek> RestDays(IsoDayOfWeek weekStart, int restDaysPerWeek)
    {
        if (weekStart is < IsoDayOfWeek.Monday or > IsoDayOfWeek.Sunday)
        {
            throw new ArgumentOutOfRangeException(nameof(weekStart), weekStart, "The week starts on a day of the week.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(restDaysPerWeek);
        var free = Enumerable.Range(0, 7)
            .Select(day => (IsoDayOfWeek)((((int)weekStart - 1 + day) % 7) + 1))
            .Where(day => !Days.ContainsKey(day))
            .ToList();
        IEnumerable<IsoDayOfWeek> designated = free.Contains(IsoDayOfWeek.Sunday)
            ? [IsoDayOfWeek.Sunday, .. free.Where(static day => day != IsoDayOfWeek.Sunday)]
            : free;
        return [.. designated.Take(restDaysPerWeek)];
    }
}
