using Jornada.Modules.TimeTracking.Domain;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>
/// <c>ImpossibleTravel</c> (BLK-F1-018 part 18d; RN-147, RF-VER-012 CA2, TST-065): the great-circle distance between two readings, less their accuracies,
/// over the time between the punches, above <c>Verification.impossible_travel_kmh</c>; and the reading as the punch path keeps it, read back.
/// </summary>
public sealed class ImpossibleTravelTests
{
    private static readonly Instant Eight = Instant.FromUtc(2027, 1, 15, 14, 0);

    [Fact]
    public void RF_VER_012_CA2_a_punch_in_Mexico_City_at_0800_and_another_in_Monterrey_at_0830_is_an_impossible_trip()
    {
        var mexicoCity = Point(19.4326, -99.1332, 15, Eight);
        var monterrey = Point(25.6714, -100.3093, 20, Eight + Duration.FromMinutes(30));
        ImpossibleTravel.DistanceKm(mexicoCity, monterrey).ShouldBe(704.14, 0.01);
        ImpossibleTravel.Exceeds(mexicoCity, monterrey, 250).ShouldBeTrue("about 1,408 km/h");

        // The same trip over three hours is 235 km/h: under 250, over 200.
        var later = monterrey with { At = Eight + Duration.FromHours(3) };
        ImpossibleTravel.Exceeds(mexicoCity, later, 250).ShouldBeFalse();
        ImpossibleTravel.Exceeds(mexicoCity, later, 200).ShouldBeTrue();
    }

    [Fact]
    public void The_distance_is_the_haversine_on_the_mean_radius_of_the_Earth()
    {
        ImpossibleTravel.DistanceKm(Point(0, 0, 0, Eight), Point(0, 1, 0, Eight)).ShouldBe(111.195, 0.001, "one degree of the equator");
        ImpossibleTravel.DistanceKm(Point(19.4326, -99.1332, 0, Eight), Point(19.4326, -99.1332, 0, Eight)).ShouldBe(0);
        ImpossibleTravel.DistanceKm(Point(0, 179.5, 0, Eight), Point(0, -179.5, 0, Eight)).ShouldBe(111.195, 0.001, "across the antimeridian");
    }

    [Fact]
    public void The_accuracies_of_both_readings_are_taken_off_the_distance_so_two_circles_that_touch_are_never_a_trip()
    {
        // 5 km in one minute is 300 km/h with precise readings; with 2 km of accuracy each, only 1 km is certain: 60 km/h.
        var here = Point(19.4326, -99.1332, 10, Eight);
        var there = Point(19.4326, -99.0856, 10, Eight + Duration.FromMinutes(1));
        ImpossibleTravel.Exceeds(here, there, 250).ShouldBeTrue();
        ImpossibleTravel.Exceeds(here with { AccuracyM = 2_000 }, there with { AccuracyM = 2_000 }, 250).ShouldBeFalse();

        // A walk across town: 2 km in a minute with precise readings is 120 km/h.
        ImpossibleTravel.Exceeds(here, Point(19.4326, -99.1142, 10, Eight + Duration.FromMinutes(1)), 250).ShouldBeFalse();
    }

    [Fact]
    public void A_second_more_or_less_than_the_threshold_decides_and_the_order_of_the_two_punches_does_not_matter()
    {
        // One degree of the equator at 250 km/h takes about 1,601 s.
        var start = Point(0, 0, 0, Eight);
        var end = Point(0, 1, 0, Eight);
        var atThreshold = Eight + Duration.FromSeconds(ImpossibleTravel.DistanceKm(start, end) / 250 * 3600);
        ImpossibleTravel.Exceeds(start, end with { At = atThreshold + Duration.FromSeconds(1) }, 250).ShouldBeFalse();
        ImpossibleTravel.Exceeds(start, end with { At = atThreshold - Duration.FromSeconds(1) }, 250).ShouldBeTrue();
        ImpossibleTravel.Exceeds(end with { At = atThreshold - Duration.FromSeconds(1) }, start, 250).ShouldBeTrue();
    }

    [Fact]
    public void Two_punches_at_the_same_instant_are_impossible_as_soon_as_their_circles_are_apart()
    {
        var here = Point(19.4326, -99.1332, 100, Eight);
        ImpossibleTravel.Exceeds(here, Point(19.4326, -99.1237, 100, Eight), 2_000).ShouldBeTrue("1 km apart, 200 m of accuracies");
        ImpossibleTravel.Exceeds(here, Point(19.4326, -99.1323, 100, Eight), 1).ShouldBeFalse("90 m apart: the circles overlap");
    }

    [Fact]
    public void The_threshold_is_at_least_1_km_per_hour() =>
        Should.Throw<ArgumentOutOfRangeException>(() => ImpossibleTravel.Exceeds(Point(0, 0, 0, Eight), Point(0, 1, 0, Eight), 0));

    [Fact]
    public void The_reading_kept_by_the_punch_path_is_read_back_from_its_text()
    {
        var kept = LocationReading.Parse("19.4326077", "-99.1332080", 12, "2027-01-15T14:00:00.000Z", mocked: false, approximate: false, out _)!;
        var read = LocationReading.FromMessage(kept.Message, mocked: false, approximate: true).ShouldNotBeNull();
        (read.Latitude, read.Longitude, read.AccuracyM, read.FixAt, read.Approximate).ShouldBe((19.4326077m, -99.1332080m, 12, Eight, true));
        read.Message.ShouldBe(kept.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("lat=19.4326077|lon=-99.1332080|acc=12")]
    [InlineData("lon=-99.1332080|lat=19.4326077|acc=12|fix=2027-01-15T14:00:00.000Z")]
    [InlineData("lat=19.4326077|lon=-99.1332080|acc=+12|fix=2027-01-15T14:00:00.000Z")]
    [InlineData("lat=19.4326077|lon=-99.1332080|acc=012|fix=2027-01-15T14:00:00.000Z")]
    [InlineData("lat=91.0000000|lon=-99.1332080|acc=12|fix=2027-01-15T14:00:00.000Z")]
    [InlineData("lat=19.4326077|lon=-99.1332080|acc=12|fix=2027-01-15T14:00:00Z")]
    [InlineData("lat=19.4326077|lon=-99.1332080|acc=12|fix=2027-01-15T14:00:00.000Z|x=1")]
    public void A_text_that_is_not_a_reading_of_the_punch_path_is_not_read(string message) =>
        LocationReading.FromMessage(message, mocked: false, approximate: false).ShouldBeNull();

    private static TravelPoint Point(double latitude, double longitude, int accuracyM, Instant at) => new(latitude, longitude, accuracyM, at);
}
