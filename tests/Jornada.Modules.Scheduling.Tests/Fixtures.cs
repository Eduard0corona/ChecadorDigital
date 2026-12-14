using System.Text.Json;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.Scheduling.Domain;
using NodaTime;

namespace Jornada.Modules.Scheduling.Tests;

/// <summary>The values of the seed <c>LFT-2026-05</c> (<c>db/seed/plat/010_lft_2026_05.sql</c>) and the zones of Mexico, for the tests.</summary>
internal static class Fixtures
{
    /// <summary><c>shift_window.night</c> of the seed, read as the catalog gives it.</summary>
    public static readonly NightWindow Night = NightWindow.FromParameter(JsonDocument.Parse("""{"from":"20:00","to":"06:00"}""").RootElement);

    /// <summary><c>mixed_night_threshold_hours</c> of the seed (3.5).</summary>
    public static readonly Duration MixedThreshold = Duration.FromHours(3) + Duration.FromMinutes(30);

    /// <summary>The twelve zones of Mexico of TST-078 (02 §4.3), in its order.</summary>
    public static readonly string[] MexicanZones =
    [
        "America/Mexico_City", "America/Cancun", "America/Merida", "America/Monterrey", "America/Matamoros", "America/Chihuahua",
        "America/Ciudad_Juarez", "America/Ojinaga", "America/Hermosillo", "America/Mazatlan", "America/Bahia_Banderas", "America/Tijuana",
    ];

    public static TheoryData<string> Zones() => [.. MexicanZones];

    public static DateTimeZone Zone(string id) => DateTimeZoneProviders.Tzdb[id];

    /// <summary>A definition that must be valid.</summary>
    public static ScheduleDefinition Definition(string json)
    {
        var reading = ScheduleDefinitionJson.Parse(json);
        reading.Errors.ShouldBeEmpty(string.Join("; ", reading.Errors.Select(static error => $"{error.Path}: {error.Message}")));
        return reading.Definition!;
    }

    /// <summary>A flexible schedule that must be valid, from the object of its <c>flex</c> (RN-043; <see cref="FlexibleScheduleJson"/>).</summary>
    public static FlexibleSchedule Flex(string flex)
    {
        var reading = FlexibleScheduleJson.Parse("""{"flex":""" + flex + "}");
        reading.Errors.ShouldBeEmpty(string.Join("; ", reading.Errors.Select(static error => $"{error.Path}: {error.Message}")));
        return reading.Schedule!;
    }

    /// <summary>A day of one segment, with optional breaks, as a definition of Monday.</summary>
    public static DayDefinition Day(string start, string end, string breaks = "", bool continuous = false) =>
        Definition("""{"days":{"Mon":{"segments":[{"start":""" + $"\"{start}\",\"end\":\"{end}\"}}],\"breaks\":[{breaks}],\"continuous\":{(continuous ? "true" : "false")}}}}}}}")
            .Days[IsoDayOfWeek.Monday];
}
