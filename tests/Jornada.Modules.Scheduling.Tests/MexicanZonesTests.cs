using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests;

/// <summary>
/// The part of TST-078 that BLK-F1-004 covers: the scheduled hours of the twelve zones of Mexico become instants, and every duration is a difference of
/// instants, so it does not depend on the zone. The date of the workday (RN-004), the travellers and the export (RN-001) belong to BLK-F1-016 and BLK-F2-006.
/// </summary>
public sealed class MexicanZonesTests
{
    [Fact]
    [Trait("TST", "TST-078")]
    public void The_table_of_TST_078_is_every_zone_of_Mexico_in_the_tzdb_in_use()
    {
        MexicoTimeZones.All.Order(StringComparer.Ordinal).ShouldBe(MexicanZones.Order(StringComparer.Ordinal));
    }

    [Theory]
    [Trait("TST", "TST-078")]
    [MemberData(nameof(Zones), MemberType = typeof(Fixtures))]
    public void A_shift_that_crosses_midnight_on_an_ordinary_day_lasts_its_wall_clock_hours_in_every_zone(string id)
    {
        var zone = Zone(id);
        var day = Day("22:00", "06:00", """{"type":"Meal","window":["02:00","02:30"],"expectedMinutes":30}""").Resolve(new LocalDate(2027, 1, 15), zone);
        day.Scheduled.ShouldBe(Duration.FromMinutes(450));
        (day.ExpectedEnd - day.ExpectedStart).ShouldBe(Duration.FromHours(8));
        day.ExpectedStart.InZone(zone).LocalDateTime.ShouldBe(new LocalDateTime(2027, 1, 15, 22, 0));
        day.ExpectedEnd.InZone(zone).LocalDateTime.ShouldBe(new LocalDateTime(2027, 1, 16, 6, 0));
    }

    [Theory]
    [Trait("TST", "TST-078")]
    [InlineData("America/Tijuana", 2027, 3, 13, 7)]
    [InlineData("America/Tijuana", 2027, 11, 6, 9)]
    [InlineData("America/Ciudad_Juarez", 2027, 3, 13, 7)]
    [InlineData("America/Ojinaga", 2027, 11, 6, 9)]
    [InlineData("America/Matamoros", 2027, 3, 13, 7)]
    [InlineData("America/Matamoros", 2027, 11, 6, 9)]
    [InlineData("America/Mexico_City", 2027, 3, 13, 8)]
    [InlineData("America/Chihuahua", 2027, 11, 6, 8)]
    public void On_the_nights_the_border_changes_its_offset_the_shift_of_22_to_06_lasts_the_real_hours_and_elsewhere_8(string id, int year, int month, int dayOfMonth, int hours)
    {
        Day("22:00", "06:00").Resolve(new LocalDate(year, month, dayOfMonth), Zone(id)).Scheduled.ShouldBe(Duration.FromHours(hours));
    }

    /// <summary>
    /// The property of TST-078: for random shifts on random dates of 2026 to 2030 in every zone (many of them on the nights of a change of offset), the
    /// scheduled time is the wall-clock time minus the change of offset between its start and its end, with the instants mapped directly by the tzdb
    /// (the first one for a repeated hour); a shift that starts or ends in a skipped hour starts or ends when the jump ends.
    /// </summary>
    [Fact]
    [Trait("TST", "TST-078")]
    public void Property_the_scheduled_time_is_the_wall_clock_time_minus_the_change_of_offset_and_does_not_depend_on_the_zone_otherwise()
    {
        var random = new Random(20_261_204);
        var changes = MexicanZones.ToDictionary(static id => id, static id => Zone(id)
            .GetZoneIntervals(Instant.FromUtc(2026, 1, 1, 0, 0), Instant.FromUtc(2031, 1, 1, 0, 0))
            .Where(static interval => interval.HasStart && interval.Start > Instant.FromUtc(2026, 1, 1, 0, 0))
            .Select(static interval => interval.Start)
            .ToArray());
        var skipped = 0;
        for (var trial = 0; trial < 3_000; trial++)
        {
            var id = MexicanZones[random.Next(MexicanZones.Length)];
            var zone = Zone(id);
            var date = changes[id] is { Length: > 0 } near && random.Next(2) == 0
                ? near[random.Next(near.Length)].InZone(zone).Date.PlusDays(-random.Next(0, 2))
                : new LocalDate(2026, 1, 1).PlusDays(random.Next(0, 5 * 365));
            var start = new LocalTime(random.Next(0, 24), random.Next(0, 4) * 15);
            var end = start.PlusMinutes(random.Next(1, 24 * 4) * 15);
            if (end == start)
            {
                continue;
            }

            var day = Day(Text(start), Text(end)).Resolve(date, zone);
            var localStart = date.At(start);
            var localEnd = (end > start ? date : date.PlusDays(1)).At(end);
            var context = $"{id} {localStart:uuuu-MM-dd HH:mm} → {localEnd:uuuu-MM-dd HH:mm}";
            var startMapping = zone.MapLocal(localStart);
            var endMapping = zone.MapLocal(localEnd);
            if (startMapping.Count == 0 || endMapping.Count == 0)
            {
                // In the skipped hour: it becomes the instant where the jump ends, and the shift is shorter than its wall-clock time.
                skipped++;
                var jumpEnds = (startMapping.Count == 0 ? startMapping : endMapping).LateInterval.Start;
                (startMapping.Count == 0 ? day.ExpectedStart : day.ExpectedEnd).ShouldBe(jumpEnds, context);
                continue;
            }

            var first = startMapping.First();
            var last = endMapping.First();
            var wall = Period.Between(localStart, localEnd, PeriodUnits.Minutes).Minutes;
            day.ExpectedStart.ShouldBe(first.ToInstant(), context);
            day.ExpectedEnd.ShouldBe(last.ToInstant(), context);
            day.Scheduled.ShouldBe(Duration.FromMinutes(wall) - Duration.FromSeconds((last.Offset - first.Offset).Seconds), context);
        }

        skipped.ShouldBeGreaterThan(0, "the trials reach the skipped hours too");
    }

    private static string Text(LocalTime time) => time.ToString("HH':'mm", System.Globalization.CultureInfo.InvariantCulture);
}
