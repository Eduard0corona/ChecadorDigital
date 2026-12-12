using Jornada.Modules.Organization.Domain.Geofences;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Geofences;

/// <summary>
/// The distance along the WGS84 ellipsoid (05 §7.2, BLK-F1-010 part 10a): Vincenty against the values of GeographicLib 2.0 (Karney), which are exact to
/// the nanometre, and the classic line of Vincenty's paper.
/// </summary>
public sealed class GeodesicTests
{
    /// <summary>
    /// Pairs with the distance GeographicLib gives (<c>Geodesic.WGS84.Inverse</c>, to the micrometre), from 100 m to more than 3,000 km. Vincenty agrees to
    /// well under a millimetre on all of them.
    /// </summary>
    public static TheoryData<string, double, double, double, double, double> Pairs => new()
    {
        // Vincenty (1975), Flinders Peak to Buninyong: 54,972.271 m.
        { "flinders-buninyong", -37.95103341666667, 144.42486788888888, -37.65282113888889, 143.92649552777777, 54_972.271139 },
        { "zocalo-angel", 19.432608, -99.133209, 19.427025, -99.167665, 3_670.922786 },
        { "monterrey-guadalajara", 25.686614, -100.316113, 20.659698, -103.349609, 637_422.542498 },
        { "tijuana-cancun", 32.514947, -117.038247, 21.161908, -86.851528, 3_238_734.375148 },
        { "100-m-north", 20.0, -100.0, 20.000904, -100.0, 100.076682 },
        { "1-km-east", 20.96737, -89.592586, 20.96737, -89.582586, 1_039.929807 },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Vincenty_agrees_with_GeographicLib_under_a_millimetre(string name, double lat1, double lon1, double lat2, double lon2, double expectedM)
    {
        var distance = Geodesic.DistanceM(new GeoCoordinate(lat1, lon1), new GeoCoordinate(lat2, lon2));

        distance.ShouldBe(expectedM, 0.001, name);
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void The_distance_is_the_same_both_ways(string name, double lat1, double lon1, double lat2, double lon2, double expectedM)
    {
        _ = expectedM;
        var there = Geodesic.DistanceM(new GeoCoordinate(lat1, lon1), new GeoCoordinate(lat2, lon2));
        var back = Geodesic.DistanceM(new GeoCoordinate(lat2, lon2), new GeoCoordinate(lat1, lon1));

        back.ShouldBe(there, 1e-6, name);
    }

    [Fact]
    public void The_same_point_is_0_m_away()
    {
        var point = new GeoCoordinate(19.432608, -99.133209);

        Geodesic.DistanceM(point, point).ShouldBe(0);
    }

    /// <summary>
    /// Two nearly antipodal points, where the iteration of Vincenty does not converge: the great circle on the mean sphere, within 0.5 % of the 19,944,127 m
    /// that GeographicLib gives.
    /// </summary>
    [Fact]
    public void Nearly_antipodal_points_fall_back_to_the_great_circle_within_half_a_percent()
    {
        var distance = Geodesic.DistanceM(new GeoCoordinate(0, 0), new GeoCoordinate(0.5, 179.7));

        distance.ShouldBe(19_944_127.420750, 19_944_127.420750 * 0.005);
        distance.ShouldBe(Geodesic.GreatCircleM(new GeoCoordinate(0, 0), new GeoCoordinate(0.5, 179.7)));
    }

    /// <summary>The haversine of 05 §7.2 errs by metres at the radius of a geofence: the reason for the ellipsoid (ADR-IMP-006).</summary>
    [Fact]
    public void The_sphere_errs_by_more_than_the_rounding_of_the_reviewer_at_2_km()
    {
        var from = new GeoCoordinate(20.0, -100.0);
        var to = new GeoCoordinate(20.018072, -100.0);

        var ellipsoid = Geodesic.DistanceM(from, to);
        var sphere = Geodesic.GreatCircleM(from, to);

        ellipsoid.ShouldBe(2_000, 1);
        Math.Abs(ellipsoid - sphere).ShouldBeGreaterThan(5);
    }

    [Fact]
    public void The_text_of_a_coordinate_never_shows_its_degrees()
    {
        var point = new GeoCoordinate(19.432608, -99.133209);

        point.ToString().ShouldBe("GeoCoordinate");
        $"{point}".ShouldNotContain("19.43");

        // The degrees as an administrator gives them, which may be the pin of the home of a worker (08 D08; MINOR of #206).
        var pin = new ShapePoint(19.432608m, -99.133209m);
        pin.ToString().ShouldBe("ShapePoint");
        $"{pin}".ShouldNotContain("19.43");
        $"{pin}".ShouldNotContain("99.13");
    }
}
