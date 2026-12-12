using Jornada.Modules.Platform.Contracts.Regulatory;
using NodaTime;

namespace Jornada.Modules.Platform.Domain.Regulatory;

/// <summary>
/// The published catalogue at one moment (the versions of the published sets and the days of mandatory rest), resolved by date (RN-222). Immutable:
/// the cache replaces it whole when it refreshes.
/// </summary>
internal sealed class CatalogSnapshot
{
    private readonly Dictionary<string, ParameterVersion[]> _byKey;
    private readonly Dictionary<int, StatutoryHoliday[]> _holidaysByYear;

    public CatalogSnapshot(IEnumerable<ParameterVersion> versions, IEnumerable<HolidayVersion> holidays)
    {
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(holidays);
        _byKey = versions
            .GroupBy(static version => version.Key, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.OrderBy(static version => version.ValidFrom).ToArray(), StringComparer.Ordinal);

        // As with the parameters, a correction is a new set: for a year, a key and a state, only the days of the set published last count, so a corrected
        // date (the federal election of 2027, to verify with the INE) replaces the old one instead of adding a second day of rest (MAJOR of #98).
        _holidaysByYear = holidays
            .GroupBy(static version => (version.Holiday.Date.Year, version.Holiday.Key, version.Holiday.StateCode))
            .SelectMany(static group =>
            {
                var latest = group.Max(static version => version.PublishedAt);
                return group.Where(version => version.PublishedAt == latest).Select(static version => version.Holiday);
            })
            .GroupBy(static holiday => holiday.Date.Year)
            .ToDictionary(
                static group => group.Key,
                static group => group.OrderBy(static holiday => holiday.Date).ThenBy(static holiday => holiday.Key, StringComparer.Ordinal).ThenBy(static holiday => holiday.StateCode, StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// The version of <paramref name="key"/> in force on <paramref name="date"/>; of two published sets with a version for that day, the one published
    /// later wins (a correction of the catalogue is a new set, never an edit). Null when none covers the day.
    /// </summary>
    public ParameterVersion? Find(string key, LocalDate date)
    {
        if (!_byKey.TryGetValue(key, out var versions))
        {
            return null;
        }

        ParameterVersion? found = null;
        foreach (var version in versions)
        {
            if (version.Covers(date) && (found is null || version.PublishedAt > found.PublishedAt))
            {
                found = version;
            }
        }

        return found;
    }

    /// <summary>
    /// The first day after <paramref name="date"/> on which <see cref="Find"/> gives another version of <paramref name="key"/> (or none, or the first
    /// one); null when it never changes. <see cref="Find"/> only changes where a version of the key starts or ends, so the first of those days after
    /// <paramref name="date"/> with another version is exact, including a set published later that opens inside the validity of another (RN-222).
    /// </summary>
    public LocalDate? NextChange(string key, LocalDate date)
    {
        if (!_byKey.TryGetValue(key, out var versions))
        {
            return null;
        }

        var current = Find(key, date)?.Id;
        var bounds = versions
            .Select(static version => version.ValidFrom)
            .Concat(versions.Select(static version => version.ValidTo).OfType<LocalDate>())
            .Where(bound => bound > date)
            .Distinct()
            .Order();
        foreach (var bound in bounds)
        {
            if (Find(key, bound)?.Id != current)
            {
                return bound;
            }
        }

        return null;
    }

    /// <summary>The version in force on <paramref name="date"/> of every key that has one, in the ordinal order of the keys.</summary>
    public IReadOnlyList<ParameterVersion> InForce(LocalDate date) =>
        [.. _byKey.Keys.Order(StringComparer.Ordinal).Select(key => Find(key, date)).OfType<ParameterVersion>()];

    /// <summary>The weekly value of <paramref name="key"/> for the week of <paramref name="weekStart"/> (RN-006).</summary>
    /// <exception cref="InvalidOperationException">A day of the week has no version, or a value that is not a number.</exception>
    public WeeklyLegalValue Weekly(string key, LocalDate weekStart, WeekCrossingRule rule)
    {
        var days = Enumerable.Range(0, 7)
            .Select(offset => weekStart.PlusDays(offset))
            .Select(date => Find(key, date) ?? throw new InvalidOperationException($"The catalogue has no version of {key} for {date:uuuu-MM-dd}."))
            .ToList();
        var used = days.DistinctBy(static version => version.Id).Select(static version => version.ToValue()).ToList();
        var direction = days[0].Direction;
        var minutes = WeekCrossing.Minutes([.. days.Select(static version => version.ToValue().AsDecimal())], rule, direction);
        return new WeeklyLegalValue(key, weekStart, rule, minutes, used);
    }

    /// <summary>The days of mandatory rest of a year in force (of each year, key and state, the ones of the set published last), in the order of their dates.</summary>
    public IReadOnlyList<StatutoryHoliday> Holidays(int year) =>
        _holidaysByYear.TryGetValue(year, out var holidays) ? holidays : [];
}
