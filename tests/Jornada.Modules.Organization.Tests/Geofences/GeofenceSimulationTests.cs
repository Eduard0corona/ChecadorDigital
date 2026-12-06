using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Domain.Geofences;
using Jornada.Modules.Organization.Geofences;
using Jornada.SharedKernel;
using NodaTime;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Geofences;

/// <summary>
/// What the punch and the simulation share (BLK-F1-010 part 10b-2): a stored version rebuilt into the shape the evaluation measures, the reading that never
/// shows its degrees, and the point of a simulation read field by field (07 <c>POST /geofences/evaluate</c>).
/// </summary>
public sealed class GeofenceSimulationTests
{
    private static readonly Guid VersionId = Guid.Parse("00000000-0000-7000-8000-0000000000a2");
    private static readonly Guid GeofenceId = Guid.Parse("00000000-0000-7000-8000-0000000000b2");
    private static readonly UserId Author = UserId.From(Guid.Parse("00000000-0000-7000-8000-0000000000c2"));
    private static readonly DateTime From = new(2026, 12, 5, 18, 30, 15, 123, DateTimeKind.Utc);

    // The octagon of GeofenceRulesTests, clockwise as [longitude, latitude].
    private static readonly decimal[][] Clockwise =
    [
        [-100.3161m, 25.6876m], [-100.3154m, 25.6873m], [-100.3151m, 25.6866m], [-100.3154m, 25.6859m],
        [-100.3161m, 25.6856m], [-100.3168m, 25.6859m], [-100.3171m, 25.6866m], [-100.3168m, 25.6873m],
    ];

    [Fact]
    public void A_stored_circle_is_rebuilt_with_its_center_and_radius()
    {
        var drawn = Drawn(new GeofenceDraft("Edificio", "Circle", new GeoJsonPoint("Point", [-100.3161m, 25.6866m]), 150));
        var version = GeofenceRules.Version(VersionId, GeofenceId, drawn, From, Author);

        var shape = GeofenceRules.ShapeOf(version.Shape, version.CenterLatitude, version.CenterLongitude, version.RadiusM, version.GeoJson);

        shape.ShouldBe(drawn.Shape);
        var circle = shape.ShouldBeOfType<GeofenceShape.Circle>();
        (circle.Center.Latitude, circle.Center.Longitude, circle.RadiusM).ShouldBe((25.6866, -100.3161, 150));
    }

    [Fact]
    public void A_stored_polygon_is_rebuilt_counter_clockwise_from_its_GeoJSON_and_measures_as_it_was_drawn()
    {
        var drawn = Drawn(new GeofenceDraft("Edificio", "Polygon", Polygon: new GeoJsonPolygon("Polygon", [Ring([.. Clockwise, Clockwise[0]])])));
        var version = GeofenceRules.Version(VersionId, GeofenceId, drawn, From, Author);

        var shape = GeofenceRules.ShapeOf(version.Shape, version.CenterLatitude, version.CenterLongitude, version.RadiusM, version.GeoJson);

        var polygon = shape.ShouldBeOfType<GeofenceShape.Polygon>();
        polygon.Vertices.ShouldBe(drawn.Shape.ShouldBeOfType<GeofenceShape.Polygon>().Vertices);
        polygon.Vertices.Count.ShouldBe(8);

        // The same distance to its edge as the shape drawn: inside, at its center, and outside, about 300 m east of it.
        var center = new GeoCoordinate(25.6866, -100.3161);
        var east = new GeoCoordinate(25.6866, -100.3121);
        EdgeDistance.SignedM(shape, center).ShouldBe(EdgeDistance.SignedM(drawn.Shape, center));
        EdgeDistance.SignedM(shape, center).ShouldBeNegative();
        EdgeDistance.SignedM(shape, east).ShouldBe(EdgeDistance.SignedM(drawn.Shape, east));
        EdgeDistance.SignedM(shape, east).ShouldBeInRange(250, 350);
    }

    [Fact]
    public void A_stored_version_that_is_not_a_shape_is_a_fault_of_the_store_without_its_degrees()
    {
        var radiusTooSmall = Should.Throw<InvalidOperationException>(() => GeofenceRules.ShapeOf("Circle", 25.6866m, -100.3161m, 30, "{}"));
        var noCenter = Should.Throw<InvalidOperationException>(() => GeofenceRules.ShapeOf("Circle", null, null, 150, "{}"));
        var unknown = Should.Throw<InvalidOperationException>(() => GeofenceRules.ShapeOf("Square", 25.6866m, -100.3161m, 150, "{}"));

        foreach (var exception in new[] { radiusTooSmall, noCenter, unknown })
        {
            exception.Message.ShouldNotContain("25.6866");
            exception.Message.ShouldNotContain("100.3161");
        }
    }

    [Fact]
    public void PRV_015_a_reading_never_shows_its_degrees_nor_repeats_a_value_out_of_range()
    {
        var reading = new GeofenceReading(25.686612, -100.316145, 12);

        (reading.Latitude, reading.Longitude, reading.AccuracyM).ShouldBe((25.686612, -100.316145, 12));
        reading.ToString().ShouldBe("GeofenceReading");
        $"{reading}".ShouldNotContain("25.6866");

        var latitude = Should.Throw<ArgumentOutOfRangeException>(() => new GeofenceReading(90.000001, -100.316145, 12));
        var longitude = Should.Throw<ArgumentOutOfRangeException>(() => new GeofenceReading(25.686612, -180.000001, 12));
        var accuracy = Should.Throw<ArgumentOutOfRangeException>(() => new GeofenceReading(25.686612, -100.316145, 100_001));
        (latitude.ParamName, longitude.ParamName, accuracy.ParamName).ShouldBe(("latitude", "longitude", "accuracyM"));
        foreach (var exception in new[] { latitude, longitude, accuracy })
        {
            exception.Message.ShouldNotContain("90.000001");
            exception.Message.ShouldNotContain("180.000001");
            exception.Message.ShouldNotContain("100001");
            exception.ActualValue.ShouldBeNull();
        }

        new GeofenceReading(-90, 180, 0).AccuracyM.ShouldBe(0);
        new GeofenceReading(90, -180, GeofenceReading.MaxAccuracyM).AccuracyM.ShouldBe(100_000);
    }

    [Fact]
    public void RF_ADM_004_a_simulation_needs_a_work_site_a_point_on_the_globe_an_accuracy_and_an_instant_of_07_if_any()
    {
        var site = Guid.CreateVersion7();
        GeofenceRules.SimulationErrors(new GeofenceSimulation(site, 25.6866m, -100.3161m, 15, null)).ShouldBeEmpty();
        GeofenceRules.SimulationErrors(new GeofenceSimulation(site, -90m, 180m, 0, "2027-01-15T15:01:55.000Z")).ShouldBeEmpty();
        GeofenceRules.SimulationErrors(new GeofenceSimulation(site, 90m, -180m, 100_000, null)).ShouldBeEmpty();

        Fields(GeofenceRules.SimulationErrors(null)).ShouldBe(["body"]);
        Fields(GeofenceRules.SimulationErrors(new GeofenceSimulation(null, null, null, null, null)))
            .ShouldBe(["workSiteId", "lat", "lon", "accuracyM"], ignoreOrder: true);
        Fields(GeofenceRules.SimulationErrors(new GeofenceSimulation(Guid.Empty, 90.000001m, -180.000001m, -1, "2027-01-15T15:01:55Z")))
            .ShouldBe(["workSiteId", "lat", "lon", "accuracyM", "at"], ignoreOrder: true);
        Fields(GeofenceRules.SimulationErrors(new GeofenceSimulation(site, 25.6866m, -100.3161m, 100_001, "2027-01-15T09:01:55.000-06:00")))
            .ShouldBe(["accuracyM", "at"], ignoreOrder: true);

        // No message repeats the point.
        var messages = GeofenceRules.SimulationErrors(new GeofenceSimulation(site, 91.123456m, -181.654321m, 123_456, "ayer"))
            .SelectMany(static error => error.FieldErrors!.Values.SelectMany(static messages => messages))
            .ToList();
        messages.Count.ShouldBe(4);
        messages.ShouldAllBe(message => !message.Contains("91.123456") && !message.Contains("181.654321") && !message.Contains("123456") && !message.Contains("ayer"));
    }

    [Fact]
    public void An_instant_of_07_is_read_and_written_with_its_milliseconds_in_UTC()
    {
        var instant = GeofenceRules.ParseInstant("2027-01-15T15:01:55.120Z");

        instant.ShouldBe(Instant.FromUtc(2027, 1, 15, 15, 1, 55) + Duration.FromMilliseconds(120));
        GeofenceRules.Text(instant!.Value).ShouldBe("2027-01-15T15:01:55.120Z");
        GeofenceRules.ParseInstant("2027-01-15T15:01:55Z").ShouldBeNull();
        GeofenceRules.ParseInstant("2027-01-15").ShouldBeNull();
    }

    [Theory]
    [InlineData("0002-01-01T00:00:00.000Z")]
    [InlineData("9998-12-31T23:59:59.999Z")]
    public void An_instant_of_the_years_2_to_9998_is_one_a_simulation_can_read(string at)
    {
        GeofenceRules.ParseInstant(at).ShouldNotBeNull();
        GeofenceRules.SimulationErrors(new GeofenceSimulation(Guid.CreateVersion7(), 25.6866m, -100.3161m, 15, at)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("0000-06-01T00:00:00.000Z")] // before DateTime.MinValue
    [InlineData("0001-01-01T00:00:00.000Z")] // a millisecond before it is out of range
    [InlineData("0001-12-31T23:59:59.999Z")]
    [InlineData("9999-01-01T00:00:00.000Z")]
    [InlineData("9999-12-31T23:59:59.999Z")] // a millisecond after it is out of range
    public void An_instant_at_the_edges_of_the_years_is_refused_as_the_field_at_and_never_reaches_the_store(string at)
    {
        GeofenceRules.ParseInstant(at).ShouldBeNull();
        Fields(GeofenceRules.SimulationErrors(new GeofenceSimulation(Guid.CreateVersion7(), 25.6866m, -100.3161m, 15, at))).ShouldBe(["at"]);
    }

    private static IReadOnlyList<IReadOnlyList<decimal>> Ring(decimal[][] positions) => [.. positions.Select(static position => (IReadOnlyList<decimal>)position)];

    private static DrawnShape Drawn(GeofenceDraft draft)
    {
        List<Error> errors = [];
        var drawn = GeofenceRules.Draw(draft, errors);
        errors.ShouldBeEmpty();
        return drawn.ShouldNotBeNull();
    }

    private static string[] Fields(IEnumerable<Error> errors) => [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];
}
