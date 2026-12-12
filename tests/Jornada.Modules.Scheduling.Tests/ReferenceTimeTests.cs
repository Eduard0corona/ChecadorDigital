using Jornada.Modules.Scheduling.Contracts.Workdays;
using NodaTime;
using NodaTime.TimeZones;
using static Jornada.Modules.Scheduling.Tests.Fixtures;

namespace Jornada.Modules.Scheduling.Tests;

/// <summary>A scheduled hour as an instant (RN-003): the example of Ciudad Juárez, the skipped hour and the repeated one.</summary>
public sealed class ReferenceTimeTests
{
    private static readonly DateTimeZone Juarez = Zone("America/Ciudad_Juarez");

    [Fact]
    [Trait("TST", "TST-078")]
    public void RN_003_the_shift_of_22_to_06_in_Ciudad_Juarez_lasts_7_real_hours_in_spring_and_9_in_autumn()
    {
        var spring = Day("22:00", "06:00").Resolve(new LocalDate(2027, 3, 13), Juarez);
        spring.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 3, 14, 5, 0));
        spring.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 3, 14, 12, 0));
        spring.Scheduled.ShouldBe(Duration.FromHours(7));

        var autumn = Day("22:00", "06:00").Resolve(new LocalDate(2027, 11, 6), Juarez);
        autumn.ExpectedStart.ShouldBe(Instant.FromUtc(2027, 11, 7, 4, 0));
        autumn.ExpectedEnd.ShouldBe(Instant.FromUtc(2027, 11, 7, 13, 0));
        autumn.Scheduled.ShouldBe(Duration.FromHours(9));
    }

    [Fact]
    [Trait("TST", "TST-078")]
    public void CP_03_the_scheduled_time_of_22_to_05_is_480_minutes_in_autumn_and_360_in_spring()
    {
        Day("22:00", "05:00").Resolve(new LocalDate(2027, 11, 6), Juarez).Scheduled.ShouldBe(Duration.FromMinutes(480));
        Day("22:00", "05:00").Resolve(new LocalDate(2027, 3, 13), Juarez).Scheduled.ShouldBe(Duration.FromMinutes(360));
    }

    [Fact]
    [Trait("TST", "TST-078")]
    public void A_skipped_hour_takes_the_first_valid_instant_after_it_and_a_repeated_hour_its_first_occurrence()
    {
        // 14-mar-2027 02:30 does not exist in Ciudad Juárez (02:00 MST → 03:00 MDT): the first valid instant after it is 03:00 MDT (09:00Z), not 03:30.
        ReferenceTime.InZone(new LocalDateTime(2027, 3, 14, 2, 30), Juarez).ToInstant().ShouldBe(Instant.FromUtc(2027, 3, 14, 9, 0));
        new LocalDateTime(2027, 3, 14, 2, 30).InZone(Juarez, Resolvers.LenientResolver).ToInstant().ShouldBe(Instant.FromUtc(2027, 3, 14, 9, 30));

        // 7-nov-2027 01:30 happens twice (MDT 07:30Z and MST 08:30Z): the first occurrence.
        var repeated = ReferenceTime.InZone(new LocalDateTime(2027, 11, 7, 1, 30), Juarez);
        repeated.ToInstant().ShouldBe(Instant.FromUtc(2027, 11, 7, 7, 30));
        repeated.Offset.ShouldBe(Offset.FromHours(-6));

        // An ordinary hour is the only one it can be.
        ReferenceTime.InZone(new LocalDateTime(2027, 1, 15, 22, 3, 11), Zone("America/Tijuana")).ToInstant().ShouldBe(Instant.FromUtc(2027, 1, 16, 6, 3, 11));
    }

    [Fact]
    public void A_segment_inside_the_skipped_hour_lasts_nothing_and_leaves_the_day_valid()
    {
        var day = Fixtures.Definition("""{"days":{"Sun":{"segments":[{"start":"00:00","end":"02:00"},{"start":"02:15","end":"02:45"},{"start":"03:00","end":"04:00"}]}}}""")
            .Days[IsoDayOfWeek.Sunday]
            .Resolve(new LocalDate(2027, 3, 14), Juarez);
        day.Segments[1].Duration.ShouldBe(Duration.Zero);
        day.Effective.Count.ShouldBe(2);
        day.Scheduled.ShouldBe(Duration.FromHours(3));
    }
}
