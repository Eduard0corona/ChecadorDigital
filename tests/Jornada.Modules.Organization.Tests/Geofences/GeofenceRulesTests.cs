using System.Text.Json.Nodes;
using Jornada.Modules.Organization.Geofences;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Geofences;

/// <summary>
/// A geofence as the administrator draws it and as it is kept (RF-ADM-004, 06 ENT-GeofenceVersion, BLK-F1-010 part 10b-1): the draft read field by field,
/// the row of a version with its <c>geography</c> and its RFC 7946 Feature, the view and the audit entry with the version before and after (SEC-045).
/// </summary>
public sealed class GeofenceRulesTests
{
    private static readonly Guid VersionId = Guid.Parse("00000000-0000-7000-8000-0000000000a1");
    private static readonly Guid GeofenceId = Guid.Parse("00000000-0000-7000-8000-0000000000b1");
    private static readonly UserId Author = UserId.From(Guid.Parse("00000000-0000-7000-8000-0000000000c1"));
    private static readonly DateTime From = new(2026, 12, 5, 18, 30, 15, 123, DateTimeKind.Utc);

    // An octagon of about 200 m around a point of Monterrey, as [longitude, latitude] and clockwise: N, NE, E, SE, S, SW, W, NW.
    private static readonly decimal[][] Clockwise =
    [
        [-100.3161m, 25.6876m], [-100.3154m, 25.6873m], [-100.3151m, 25.6866m], [-100.3154m, 25.6859m],
        [-100.3161m, 25.6856m], [-100.3168m, 25.6859m], [-100.3171m, 25.6866m], [-100.3168m, 25.6873m],
    ];

    [Fact]
    public void RF_ADM_004_a_circle_keeps_its_center_and_radius_its_center_as_the_area_and_a_Point_with_its_radius_as_the_GeoJSON()
    {
        var version = Saved(Circle(-100.3161m, 25.6866m, 150));

        version.Shape.ShouldBe("Circle");
        version.CenterLatitude.ShouldBe(25.6866m);
        version.CenterLongitude.ShouldBe(-100.3161m);
        version.RadiusM.ShouldBe(150);
        var area = version.Area.ShouldBeOfType<Point>();
        area.SRID.ShouldBe(4326);
        (area.X, area.Y).ShouldBe((-100.3161, 25.6866));
        version.GeoJson.ShouldBe(
            """{"type":"Feature","geometry":{"type":"Point","coordinates":[-100.3161,25.6866]},"properties":{"shape":"Circle","radiusM":150}}""");
        (version.Id, version.GeofenceId, version.ValidFromUtc, version.CreatedAtUtc, version.CreatedByUserId, version.ValidToUtc)
            .ShouldBe((VersionId, GeofenceId, From, From, (UserId?)Author, (DateTime?)null));
    }

    [Fact]
    public void RF_ADM_004_CA1_a_polygon_of_8_vertices_given_clockwise_is_kept_counter_clockwise_and_closed_in_the_area_and_the_GeoJSON()
    {
        var version = Saved(PolygonOf(Clockwise, closed: true));

        version.Shape.ShouldBe("Polygon");
        (version.CenterLatitude, version.CenterLongitude, version.RadiusM).ShouldBe((null, null, null));
        var area = version.Area.ShouldBeOfType<Polygon>();
        area.SRID.ShouldBe(4326);
        area.Holes.ShouldBeEmpty();
        area.Shell.NumPoints.ShouldBe(9);
        Orientation.IsCCW(area.Shell.CoordinateSequence).ShouldBeTrue();
        version.GeoJson.ShouldBe(
            """{"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[-100.3168,25.6873],[-100.3171,25.6866],[-100.3168,25.6859],[-100.3161,25.6856],"""
            + """[-100.3154,25.6859],[-100.3151,25.6866],[-100.3154,25.6873],[-100.3161,25.6876],[-100.3168,25.6873]]]},"properties":{"shape":"Polygon"}}""");

        var view = GeofenceRules.View(version);
        view.Polygon.ShouldNotBeNull().Type.ShouldBe("Polygon");
        var ring = view.Polygon.Coordinates.ShouldNotBeNull().ShouldHaveSingleItem().ShouldNotBeNull();
        ring.Count.ShouldBe(9);
        ring[0].ShouldBe([-100.3168m, 25.6873m]);
        ring[^1].ShouldBe([-100.3168m, 25.6873m]);
        (view.Center, view.RadiusM, view.ValidFrom, view.ValidTo).ShouldBe((null, null, "2026-12-05T18:30:15.123Z", null));
    }

    [Fact]
    public void A_polygon_given_counter_clockwise_and_open_keeps_its_order_and_gets_closed()
    {
        var counterClockwise = Clockwise.Reverse().ToArray();

        var version = Saved(PolygonOf(counterClockwise, closed: false));

        version.GeoJson.ShouldStartWith("""{"type":"Feature","geometry":{"type":"Polygon","coordinates":[[[-100.3168,25.6873],[-100.3171,25.6866],""");
        version.GeoJson.ShouldContain("""[-100.3161,25.6876],[-100.3168,25.6873]]]""");
        version.GeoJson.ShouldBe(Saved(PolygonOf(Clockwise, closed: true)).GeoJson);
    }

    [Fact]
    public void The_same_degrees_with_trailing_zeros_are_the_same_shape_and_a_new_radius_is_another()
    {
        var saved = Saved(Circle(-100.3161m, 25.6866m, 150));

        GeofenceRules.SameShape(saved, Drawn(Circle(-100.316100m, 25.686600m, 150))).ShouldBeTrue();
        Saved(Circle(-100.316100m, 25.686600m, 150)).GeoJson.ShouldBe(saved.GeoJson);
        GeofenceRules.SameShape(saved, Drawn(Circle(-100.3161m, 25.6866m, 200))).ShouldBeFalse();
        GeofenceRules.SameShape(saved, Drawn(Circle(-100.3162m, 25.6866m, 150))).ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void A_draft_that_is_not_a_valid_shape_says_why_on_its_field_without_repeating_a_degree(string invalid)
    {
        var (draft, fields) = Invalid[invalid];

        var errors = GeofenceRules.Errors(draft);

        Fields(errors).ShouldBe(fields, ignoreOrder: true);
        string[] messages = [.. errors.SelectMany(static error => error.FieldErrors!.Values.SelectMany(static texts => texts))];
        messages.ShouldAllBe(message => !message.Contains("25.") && !message.Contains("100.") && !message.Contains("19."));
    }

    public static TheoryData<string> InvalidCases() => [.. Invalid.Keys];

    // The drafts are internal: the theory names them.
    private static readonly Dictionary<string, (GeofenceDraft Draft, string[] Fields)> Invalid = new()
    {
        ["no name"] = (new GeofenceDraft(null, "Circle", Point(-100.3161m, 25.6866m), 150), ["name"]),
        ["a name of 101"] = (new GeofenceDraft(new string('a', 101), "Circle", Point(-100.3161m, 25.6866m), 150), ["name"]),
        ["another shape"] = (new GeofenceDraft("Edificio", "Square"), ["shape"]),
        ["no shape"] = (new GeofenceDraft("Edificio", null), ["shape"]),
        ["a circle without center"] = (new GeofenceDraft("Edificio", "Circle", null, 150), ["center"]),
        ["a circle without radius"] = (new GeofenceDraft("Edificio", "Circle", Point(-100.3161m, 25.6866m)), ["radiusM"]),
        ["a center of one number"] = (new GeofenceDraft("Edificio", "Circle", new GeoJsonPoint("Point", [-100.3161m]), 150), ["center"]),
        ["a center that is not a Point"] = (new GeofenceDraft("Edificio", "Circle", new GeoJsonPoint("MultiPoint", [-100.3161m, 25.6866m]), 150), ["center"]),
        ["a radius of 49"] = (new GeofenceDraft("Edificio", "Circle", Point(-100.3161m, 25.6866m), 49), ["radiusM"]),
        ["a radius of 2001"] = (new GeofenceDraft("Edificio", "Circle", Point(-100.3161m, 25.6866m), 2_001), ["radiusM"]),
        // [latitude, longitude] instead of [longitude, latitude] falls outside Mexico.
        ["latitude and longitude swapped"] = (new GeofenceDraft("Edificio", "Circle", Point(25.6866m, -100.3161m), 150), ["center"]),
        ["a circle with a polygon"] = (new GeofenceDraft("Edificio", "Circle", Point(-100.3161m, 25.6866m), 150, PolygonOf(Clockwise, closed: true).Polygon), ["polygon"]),
        ["a polygon without polygon"] = (new GeofenceDraft("Edificio", "Polygon"), ["polygon"]),
        ["a polygon with center and radius"] = (
            new GeofenceDraft("Edificio", "Polygon", Point(-100.3161m, 25.6866m), 150, PolygonOf(Clockwise, closed: true).Polygon), ["center", "radiusM"]),
        ["a polygon with a hole"] = (new GeofenceDraft("Edificio", "Polygon", Polygon: new GeoJsonPolygon("Polygon", [Ring(Clockwise), Ring(Clockwise)])), ["polygon"]),
        ["a LineString"] = (new GeofenceDraft("Edificio", "Polygon", Polygon: new GeoJsonPolygon("LineString", [Ring(Clockwise)])), ["polygon"]),
        ["two vertices"] = (PolygonOf(Clockwise[..2], closed: true), ["polygon"]),
        ["a vertex of three numbers"] = (PolygonOf([.. Clockwise[..2], [-100.3151m, 25.6866m, 1m], .. Clockwise[3..]], closed: false), ["polygon.coordinates[0][2]"]),
        ["a vertex repeated"] = (PolygonOf([.. Clockwise[..3], Clockwise[2], .. Clockwise[3..]], closed: false), ["polygon.coordinates[0][3]"]),
        // N, E, W, S: a bow tie that crosses itself.
        ["sides that cross"] = (PolygonOf([Clockwise[0], Clockwise[2], Clockwise[6], Clockwise[4]], closed: false), ["polygon"]),
    };

    [Fact]
    public void SEC_045_the_audit_log_keeps_a_circle_with_its_degrees_as_text_latitude_first_and_its_period()
    {
        var version = Saved(Circle(-100.316100m, 25.686600m, 150));
        version.ValidToUtc = From.AddDays(1);

        var node = GeofenceRules.AuditVersion(version);

        node.ToJsonString().ShouldBe(
            """
            {"id":"00000000-0000-7000-8000-0000000000a1","shape":"Circle","center":["25.6866","-100.3161"],"radiusM":150,"validFrom":"2026-12-05T18:30:15.123Z","validTo":"2026-12-06T18:30:15.123Z"}
            """);
    }

    [Fact]
    public void SEC_045_the_audit_log_keeps_the_vertices_of_a_polygon_once_each_counter_clockwise_and_latitude_first()
    {
        var node = GeofenceRules.AuditVersion(Saved(PolygonOf(Clockwise, closed: true)));

        node["shape"]!.GetValue<string>().ShouldBe("Polygon");
        node["center"].ShouldBeNull();
        var vertices = node["vertices"].ShouldBeOfType<JsonArray>();
        vertices.Count.ShouldBe(8);
        vertices[0]!.ToJsonString().ShouldBe("""["25.6873","-100.3168"]""");
        vertices[7]!.ToJsonString().ShouldBe("""["25.6876","-100.3161"]""");
        node["validTo"].ShouldBeNull();

        var change = GeofenceRules.AuditChangeOf(null, node);
        change.Field.ShouldBe("version");
    }

    private static GeofenceDraft Circle(decimal longitude, decimal latitude, int radiusM) => new("Edificio", "Circle", Point(longitude, latitude), radiusM);

    private static GeoJsonPoint Point(decimal longitude, decimal latitude) => new("Point", [longitude, latitude]);

    private static GeofenceDraft PolygonOf(decimal[][] positions, bool closed) =>
        new("Edificio", "Polygon", Polygon: new GeoJsonPolygon("Polygon", [Ring(closed ? [.. positions, positions[0]] : positions)]));

    private static IReadOnlyList<IReadOnlyList<decimal>> Ring(decimal[][] positions) => [.. positions.Select(static position => (IReadOnlyList<decimal>)position)];

    private static DrawnShape Drawn(GeofenceDraft draft)
    {
        List<Error> errors = [];
        var drawn = GeofenceRules.Draw(draft, errors);
        errors.ShouldBeEmpty();
        return drawn.ShouldNotBeNull();
    }

    private static GeofenceVersion Saved(GeofenceDraft draft) => GeofenceRules.Version(VersionId, GeofenceId, Drawn(draft), From, Author);

    private static string[] Fields(IEnumerable<Error> errors) => [.. errors.SelectMany(static error => error.FieldErrors?.Keys ?? [])];
}
