using System.Text.Json;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Domain.Regulatory;
using NodaTime;

namespace Jornada.Modules.Platform.Tests.Regulatory;

/// <summary>Versions of the catalogue like the ones of the seed <c>LFT-2026-05</c> (01 §5), for the tests.</summary>
internal static class CatalogFixtures
{
    public static readonly LocalDate Open = new(1970, 1, 1);
    public static readonly Instant SeedPublished = Instant.FromUtc(2026, 12, 3, 0, 0);

    public static ParameterVersion Version(
        string key,
        string json,
        LocalDate from,
        LocalDate? to = null,
        LegalLevel level = LegalLevel.Minimum,
        ImprovementDirection direction = ImprovementDirection.Lower,
        string set = "LFT-2026-05",
        Instant? published = null) =>
        new(Guid.NewGuid(), key, JsonDocument.Parse(json).RootElement.Clone(), from, to, level, direction, "LFT 59; T2", set, published ?? SeedPublished);

    /// <summary>01 §5.1: <c>weekly_max_ordinary_hours</c> 48 → 40 and <c>overtime_double_weekly_cap_hours</c> 9, 9, 10, 11, 12.</summary>
    public static IEnumerable<ParameterVersion> Lft202605()
    {
        int[] weekly = [48, 46, 44, 42, 40];
        int[] doubleCap = [9, 9, 10, 11, 12];
        for (var index = 0; index < 5; index++)
        {
            var from = new LocalDate(2026 + index, 1, 1);
            LocalDate? to = index < 4 ? new LocalDate(2027 + index, 1, 1) : null;
            yield return Version(LegalParameterKeys.WeeklyMaxOrdinaryHours, weekly[index].ToString(System.Globalization.CultureInfo.InvariantCulture), from, to);
            yield return Version(LegalParameterKeys.OvertimeDoubleWeeklyCapHours, doubleCap[index].ToString(System.Globalization.CultureInfo.InvariantCulture), from, to, LegalLevel.Fixed);
        }

        yield return Version("overtime_max_hours_per_day", "3", Open, new LocalDate(2026, 5, 1), LegalLevel.Fixed, ImprovementDirection.None);
        yield return Version("overtime_max_hours_per_day", "4", new LocalDate(2026, 5, 1), null, LegalLevel.Fixed, ImprovementDirection.None);
        yield return Version(LegalParameterKeys.OvertimeTripleWeeklyCapHours, "null", Open, new LocalDate(2026, 5, 1), LegalLevel.Fixed);
        yield return Version(LegalParameterKeys.OvertimeTripleWeeklyCapHours, "4", new LocalDate(2026, 5, 1), null, LegalLevel.Fixed);
    }
}
