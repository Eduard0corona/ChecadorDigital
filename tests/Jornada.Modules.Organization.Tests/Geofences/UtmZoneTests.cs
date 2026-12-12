using Jornada.Modules.Organization.Domain.Geofences;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Geofences;

/// <summary>
/// The plane of the polygons (05 §7.2: "UTM de la zona"), written from Karney (2011) and checked against PROJ 9 (pyproj 3.7.1, <c>+proj=tmerc</c> with the
/// parameters of UTM and no false northing), which is exact to the millimetre within the zone and next to it.
/// </summary>
public sealed class UtmZoneTests
{
    [Theory]
    [InlineData(-117.038247, 11)] // Tijuana
    [InlineData(-114.0, 12)] // a boundary belongs to the zone to its east
    [InlineData(-99.133209, 14)] // Ciudad de México
    [InlineData(-96.0, 15)]
    [InlineData(-86.851528, 16)] // Cancún
    [InlineData(-180.0, 1)]
    [InlineData(180.0, 60)]
    public void The_zone_of_a_longitude(double longitude, int zone)
    {
        var utm = UtmZone.Of(longitude);

        utm.Number.ShouldBe(zone);
        utm.CentralMeridian.ShouldBe((6 * zone) - 183);
    }

    [Theory]
    [InlineData(-180.000001)]
    [InlineData(180.000001)]
    [InlineData(double.NaN)]
    public void A_longitude_off_the_globe_has_no_zone(double longitude) =>
        Should.Throw<ArgumentOutOfRangeException>(() => UtmZone.Of(longitude));

    /// <summary>
    /// Points of Mexico projected on a zone, with the metres PROJ gives. The last two lie in the neighbouring zone, 3.5° and 0.3° from the edge of the one
    /// they are projected on, as a polygon near a boundary projects its farthest vertices.
    /// </summary>
    public static TheoryData<int, double, double, double, double> Projected => new()
    {
        { 14, 19.432608, -99.133209, 486_016.3868, 2_148_701.1058 },
        { 11, 32.514947, -117.038247, 496_407.7029, 3_597_516.6534 },
        { 16, 21.161908, -86.851528, 515_413.8299, 2_340_073.8207 },
        { 16, 20.96737, -89.592586, 230_428.1948, 2_320_719.8544 },
        { 14, 19.432608, -95.5, 867_591.4298, 2_152_434.3183 },
        { 15, 14.9, -92.3, 575_291.7242, 1_647_383.8659 },
    };

    [Theory]
    [MemberData(nameof(Projected))]
    public void The_projection_agrees_with_PROJ_to_the_millimetre(int zone, double latitude, double longitude, double easting, double northing)
    {
        var point = ZoneNumbered(zone).Forward(new GeoCoordinate(latitude, longitude));

        point.EastingM.ShouldBe(easting, 0.001);
        point.NorthingM.ShouldBe(northing, 0.001);
    }

    [Theory]
    [MemberData(nameof(Projected))]
    public void The_inverse_returns_the_same_point(int zone, double latitude, double longitude, double easting, double northing)
    {
        _ = (easting, northing);
        var utm = ZoneNumbered(zone);

        var back = utm.Inverse(utm.Forward(new GeoCoordinate(latitude, longitude)));

        // 1e-9 degrees is about 0.1 mm.
        back.Latitude.ShouldBe(latitude, 1e-9);
        back.Longitude.ShouldBe(longitude, 1e-9);
    }

    [Fact]
    public void The_central_meridian_is_at_the_false_easting_and_the_equator_at_0()
    {
        var utm = UtmZone.Of(-99);

        var origin = utm.Forward(new GeoCoordinate(0, -99));

        origin.EastingM.ShouldBe(500_000, 1e-6);
        origin.NorthingM.ShouldBe(0, 1e-6);
    }

    [Fact]
    public void The_text_of_a_point_of_the_plane_never_shows_its_metres()
    {
        var point = UtmZone.Of(-99).Forward(new GeoCoordinate(19.432608, -99.133209));

        point.ToString().ShouldBe("PlanarPoint");
    }

    private static UtmZone ZoneNumbered(int zone) => UtmZone.Of((6 * zone) - 183);
}
