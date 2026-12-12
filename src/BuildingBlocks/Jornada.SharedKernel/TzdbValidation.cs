using System.Collections.Frozen;
using NodaTime;
using NodaTime.TimeZones;

namespace Jornada.SharedKernel;

/// <summary>
/// The suite of the zones of Mexico a new time-zone database must pass before a process loads it (TST-116, RNF-010, 05 §12): the table of TST-078 and the
/// rules of the Ley de los Husos Horarios en los Estados Unidos Mexicanos (DOF 28-oct-2022) in force today. A database that fails it is rejected with
/// the reasons and the processes keep the one they use, until a person reviews the change (a new zone, or a change of the law, changes the table here
/// and the tests of TST-078 with it).
/// </summary>
public static class TzdbValidation
{
    /// <summary>
    /// The zones of Mexico and their offsets: the table of TST-078 (02 §4.3). Without daylight saving time since 30-oct-2022 except the border ones, which
    /// follow the dates of the United States: from the second Sunday of March to the first Sunday of November, at 02:00 local time.
    /// </summary>
    public static FrozenDictionary<string, ZoneRule> Rules { get; } = new Dictionary<string, ZoneRule>(StringComparer.Ordinal)
    {
        ["America/Mexico_City"] = new(-6, BorderDaylightSaving: false),
        ["America/Cancun"] = new(-5, BorderDaylightSaving: false),
        ["America/Merida"] = new(-6, BorderDaylightSaving: false),
        ["America/Monterrey"] = new(-6, BorderDaylightSaving: false),
        ["America/Matamoros"] = new(-6, BorderDaylightSaving: true),
        ["America/Chihuahua"] = new(-6, BorderDaylightSaving: false),
        ["America/Ciudad_Juarez"] = new(-7, BorderDaylightSaving: true),
        ["America/Ojinaga"] = new(-6, BorderDaylightSaving: true),
        ["America/Hermosillo"] = new(-7, BorderDaylightSaving: false),
        ["America/Mazatlan"] = new(-7, BorderDaylightSaving: false),
        ["America/Bahia_Banderas"] = new(-6, BorderDaylightSaving: false),
        ["America/Tijuana"] = new(-8, BorderDaylightSaving: true),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The reasons <paramref name="candidate"/> fails the suite in the years from <paramref name="firstYear"/>; empty when it passes.</summary>
    /// <param name="candidate">The database to check, read from its <c>.nzd</c>.</param>
    /// <param name="firstYear">The first year checked: the current one.</param>
    /// <param name="years">How many years are checked.</param>
    public static IReadOnlyList<string> Check(TzdbDateTimeZoneSource candidate, int firstYear, int years = 5)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return Check(new DateTimeZoneCache(candidate), MexicoTimeZones.Of(candidate), firstYear, years);
    }

    /// <summary>The suite over any set of zones (the tests use one with a zone changed or missing).</summary>
    /// <param name="zones">The zones of the database.</param>
    /// <param name="mexicanZones">The zones the database places in Mexico (<c>zone1970.tab</c>).</param>
    /// <param name="firstYear">The first year checked.</param>
    /// <param name="years">How many years are checked.</param>
    internal static IReadOnlyList<string> Check(IDateTimeZoneProvider zones, IReadOnlyCollection<string> mexicanZones, int firstYear, int years)
    {
        ArgumentNullException.ThrowIfNull(zones);
        ArgumentNullException.ThrowIfNull(mexicanZones);
        ArgumentOutOfRangeException.ThrowIfLessThan(years, 1);
        List<string> failures = [];
        failures.AddRange(mexicanZones.Where(static id => !Rules.ContainsKey(id)).Order(StringComparer.Ordinal).Select(static id => $"{id}: a zone of Mexico not in the table of TST-078."));
        failures.AddRange(Rules.Keys.Where(id => !mexicanZones.Contains(id)).Order(StringComparer.Ordinal).Select(static id => $"{id}: no longer a zone of Mexico in zone1970.tab."));
        foreach (var (id, rule) in Rules.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            if (zones.GetZoneOrNull(id) is not { } zone)
            {
                failures.Add($"{id}: missing.");
                continue;
            }

            for (var year = firstYear; year < firstYear + years; year++)
            {
                failures.AddRange(CheckYear(id, zone, rule, year));
            }
        }

        return failures;
    }

    private static IEnumerable<string> CheckYear(string id, DateTimeZone zone, ZoneRule rule, int year)
    {
        var standard = Offset.FromHours(rule.StandardHours);
        var start = new LocalDateTime(year, 1, 1, 0, 0).WithOffset(standard).ToInstant();
        var end = new LocalDateTime(year + 1, 1, 1, 0, 0).WithOffset(standard).ToInstant();
        var intervals = zone.GetZoneIntervals(start, end).ToList();
        if (!rule.BorderDaylightSaving)
        {
            if (intervals.Exists(interval => interval.WallOffset != standard))
            {
                yield return $"{id} {year}: expected UTC{standard} all year, without daylight saving time.";
            }

            yield break;
        }

        // Second Sunday of March at 02:00 standard time and first Sunday of November at 02:00 daylight time.
        var daylight = standard + Offset.FromHours(1);
        var twoInTheMorning = new LocalTime(2, 0);
        var springForward = FirstSunday(year, 3).PlusWeeks(1).At(twoInTheMorning).WithOffset(standard).ToInstant();
        var fallBack = FirstSunday(year, 11).At(twoInTheMorning).WithOffset(daylight).ToInstant();
        var expected = new[] { (start, standard), (springForward, daylight), (fallBack, standard) };
        var actual = intervals.Select(interval => (Start: interval.HasStart && interval.Start > start ? interval.Start : start, interval.WallOffset)).ToArray();
        if (!actual.SequenceEqual(expected))
        {
            yield return $"{id} {year}: expected UTC{standard}, UTC{daylight} from {springForward} and UTC{standard} from {fallBack}.";
        }
    }

    private static LocalDate FirstSunday(int year, int month) => new LocalDate(year, month, 1).PlusDays(-1).Next(IsoDayOfWeek.Sunday);

    /// <summary>The offsets of a zone of Mexico.</summary>
    /// <param name="StandardHours">Its offset from UTC, in hours, outside daylight saving time.</param>
    /// <param name="BorderDaylightSaving">Whether it is a border zone with daylight saving time on the dates of the United States (one hour more).</param>
    public sealed record ZoneRule(int StandardHours, bool BorderDaylightSaving);
}
