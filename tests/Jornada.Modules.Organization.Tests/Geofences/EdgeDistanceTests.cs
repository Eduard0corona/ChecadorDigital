using Jornada.Modules.Organization.Domain.Geofences;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Geofences;

/// <summary>
/// The signed distance to the edge of a geofence (RN-142: <c>dist − r</c>; 05 §7.2), negative inside, against points that GeographicLib placed at a known
/// distance (<c>Geodesic.WGS84.Direct</c>).
/// </summary>
public sealed class EdgeDistanceTests
{
    // A square of about 200 m around (20.5, −100.5): its north side is 99.972 m from the center and its east side 100.036 m (GeographicLib).
    private static readonly GeofenceShape.Polygon Square = GeofenceShapes.Polygon(
        [new(20.499097m, -100.500959m), new(20.499097m, -100.499041m), new(20.500903m, -100.499041m), new(20.500903m, -100.500959m)],
        out _)!;

    private static readonly GeofenceShape.Circle Circle150 = GeofenceShapes.Circle(new ShapePoint(20.5m, -100.5m), 150, out _)!;

    [Theory]
    [InlineData(20.5, -100.5, -150)] // the center
    [InlineData(20.5010839070, -100.5, -30)] // 120 m north
    [InlineData(20.5036130230, -100.5, 250)] // 400 m north
    [InlineData(20.4999999712, -100.4968364351, 180)] // 330 m east
    [InlineData(20.5270976356, -100.5, 2_850)] // 3,000 m north
    public void A_circle_is_the_distance_to_its_center_minus_its_radius(double latitude, double longitude, double expectedM)
    {
        EdgeDistance.SignedM(Circle150, new GeoCoordinate(latitude, longitude)).ShouldBe(expectedM, 0.001);
    }

    [Fact]
    public void The_center_of_the_square_is_inside_by_the_distance_to_its_nearest_side()
    {
        EdgeDistance.SignedM(Square, new GeoCoordinate(20.5, -100.5)).ShouldBe(-99.972, 0.01);
    }

    [Fact]
    public void A_point_on_a_side_of_the_square_is_0_m_from_its_edge()
    {
        EdgeDistance.SignedM(Square, new GeoCoordinate(20.500903, -100.5)).ShouldBe(0, 0.01);
    }

    [Fact]
    public void A_point_50_m_north_of_the_square_is_outside_by_50_m()
    {
        EdgeDistance.SignedM(Square, new GeoCoordinate(20.5013546279, -100.5)).ShouldBe(50, 0.01);
    }

    [Fact]
    public void A_point_past_a_corner_of_the_square_is_as_far_as_the_corner()
    {
        EdgeDistance.SignedM(Square, new GeoCoordinate(20.5013500882, -100.4985664853)).ShouldBe(70, 0.01);
    }

    [Fact]
    public void A_point_just_inside_a_side_is_inside()
    {
        EdgeDistance.SignedM(Square, new GeoCoordinate(20.5009, -100.5)).ShouldBeLessThan(0);
    }

    /// <summary>A reading more than 1,000 km away, far beyond the plane of the zone: the distance to the nearest vertex (2,113,817.715 m, GeographicLib).</summary>
    [Fact]
    public void A_point_far_from_a_polygon_is_as_far_as_its_nearest_vertex()
    {
        EdgeDistance.SignedM(Square, new GeoCoordinate(32.514947, -117.038247)).ShouldBe(2_113_817.715, 0.01);
    }

    // A U of about 400 m with a notch of 100 m wide cut from its north side down to its center: the notch is outside.
    private static readonly GeofenceShape.Polygon U = GeofenceShapes.Polygon(
        [
            new(20.4982m, -100.5019m), new(20.4982m, -100.4981m), new(20.5018m, -100.4981m), new(20.5018m, -100.49952m),
            new(20.5m, -100.49952m), new(20.5m, -100.50048m), new(20.5018m, -100.50048m), new(20.5018m, -100.5019m),
        ],
        out _)!;

    /// <summary>In the notch of a concave polygon: outside, by the distance to its nearest wall (50.070 m), not to the bottom of the notch (110.7 m).</summary>
    [Fact]
    public void A_point_in_the_notch_of_a_concave_polygon_is_outside_by_its_nearest_wall()
    {
        EdgeDistance.SignedM(U, new GeoCoordinate(20.501, -100.5)).ShouldBe(50.070, 0.01);
    }

    /// <summary>In an arm of the U: inside, by the distance to the wall of the notch (54.242 m), nearer than its outer sides (88.6 m and 93.9 m).</summary>
    [Fact]
    public void A_point_in_an_arm_of_a_concave_polygon_is_inside_by_its_nearest_side()
    {
        EdgeDistance.SignedM(U, new GeoCoordinate(20.501, -100.499)).ShouldBe(-54.242, 0.01);
    }

    [Fact]
    public void The_order_of_the_vertices_does_not_change_the_distance()
    {
        var clockwise = new GeofenceShape.Polygon(Square.Vertices.Reverse().ToList());
        var point = new GeoCoordinate(20.5013546279, -100.5);

        EdgeDistance.SignedM(clockwise, point).ShouldBe(EdgeDistance.SignedM(Square, point), 1e-6);
    }
}
