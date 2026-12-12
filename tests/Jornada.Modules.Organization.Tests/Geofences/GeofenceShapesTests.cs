using Jornada.Modules.Organization.Domain.Geofences;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Geofences;

/// <summary>
/// The shapes a geofence may take (RF-VER-002: a circle of 50 to 2,000 m or a polygon of up to 50 vertices; RF-ADM-004 CA1; 06 ENT-GeofenceVersion), and
/// the reason, field by field, when one is not valid.
/// </summary>
public sealed class GeofenceShapesTests
{
    private static readonly ShapePoint Center = new(20.5m, -100.5m);

    [Theory]
    [InlineData(50)]
    [InlineData(150)]
    [InlineData(2_000)]
    public void A_circle_of_50_to_2000_m_is_valid(int radiusM)
    {
        var circle = GeofenceShapes.Circle(Center, radiusM, out var problems);

        problems.ShouldBeEmpty();
        circle.ShouldNotBeNull().RadiusM.ShouldBe(radiusM);
        circle.Center.ShouldBe(new GeoCoordinate(20.5, -100.5));
    }

    [Theory]
    [InlineData(49)]
    [InlineData(2_001)]
    [InlineData(0)]
    [InlineData(-50)]
    public void A_circle_outside_50_to_2000_m_says_so_on_its_radius(int radiusM)
    {
        var circle = GeofenceShapes.Circle(Center, radiusM, out var problems);

        circle.ShouldBeNull();
        problems.ShouldHaveSingleItem().Field.ShouldBe("radiusM");
    }

    [Theory]
    [InlineData("13.999999", "-100.5")] // south of Mexico
    [InlineData("33.000001", "-100.5")] // north of it
    [InlineData("20.5", "-119.000001")] // west of it
    [InlineData("20.5", "-85.999999")] // east of it
    [InlineData("20.5000001", "-100.5")] // seven decimals
    [InlineData("20.5", "-100.5000001")]
    public void A_circle_centered_outside_Mexico_or_with_seven_decimals_says_so_on_its_center(string latitude, string longitude)
    {
        var circle = GeofenceShapes.Circle(new ShapePoint(decimal.Parse(latitude, CultureInfo), decimal.Parse(longitude, CultureInfo)), 150, out var problems);

        circle.ShouldBeNull();
        problems.ShouldHaveSingleItem().Field.ShouldBe("center");
    }

    [Fact]
    public void Every_problem_of_a_circle_comes_at_once()
    {
        GeofenceShapes.Circle(new ShapePoint(40m, -100.5m), 10, out var problems).ShouldBeNull();

        problems.Select(static problem => problem.Field).ShouldBe(["center", "radiusM"]);
        problems.ShouldAllBe(problem => !problem.Message.Contains("40"));
    }

    /// <summary>RF-ADM-004 CA1: a polygon of 8 vertices is saved.</summary>
    [Fact]
    public void RF_ADM_004_CA1_a_polygon_of_8_vertices_is_valid()
    {
        var polygon = GeofenceShapes.Polygon(Ring(8, 150), out var problems);

        problems.ShouldBeEmpty();
        polygon.ShouldNotBeNull().Vertices.Count.ShouldBe(8);
        polygon.Zone.Number.ShouldBe(14);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(50)]
    public void A_polygon_of_3_to_50_vertices_is_valid(int count)
    {
        GeofenceShapes.Polygon(Ring(count, 300), out var problems).ShouldNotBeNull().Vertices.Count.ShouldBe(count);
        problems.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(51)]
    public void A_polygon_of_fewer_than_3_or_more_than_50_vertices_says_so(int count)
    {
        IReadOnlyList<ShapePoint> vertices = count == 2 ? [new(20.5m, -100.5m), new(20.501m, -100.5m)] : Ring(count, 300);

        GeofenceShapes.Polygon(vertices, out var problems).ShouldBeNull();

        problems.ShouldHaveSingleItem().Field.ShouldBe("vertices");
    }

    /// <summary>GeoJSON closes its ring with the first vertex at the end: that is not a vertex more, so 50 and the closing one are still 50.</summary>
    [Fact]
    public void The_first_vertex_repeated_at_the_end_closes_the_ring_and_is_not_counted()
    {
        var open = Ring(50, 300);
        var closed = open.Append(open[0]).ToList();

        var polygon = GeofenceShapes.Polygon(closed, out var problems);

        problems.ShouldBeEmpty();
        polygon.ShouldNotBeNull().Vertices.ShouldBe(open.Select(static vertex => vertex.ToCoordinate()));
    }

    [Fact]
    public void A_ring_closed_twice_says_its_last_vertex_repeats_the_first()
    {
        var open = Ring(5, 150);
        var twice = open.Append(open[0]).Append(open[0]).ToList();

        GeofenceShapes.Polygon(twice, out var problems).ShouldBeNull();

        var problem = problems.ShouldHaveSingleItem();
        problem.Field.ShouldBe("vertices[5]");
        problem.Message.ShouldContain("primero");
    }

    [Fact]
    public void A_vertex_repeated_right_after_itself_says_which()
    {
        var vertices = Ring(6, 150).ToList();
        vertices.Insert(3, vertices[2]);

        GeofenceShapes.Polygon(vertices, out var problems).ShouldBeNull();

        problems.ShouldHaveSingleItem().Field.ShouldBe("vertices[3]");
    }

    [Fact]
    public void Each_vertex_outside_Mexico_or_with_seven_decimals_says_which()
    {
        var vertices = Ring(6, 150).ToList();
        vertices[1] = new ShapePoint(vertices[1].Latitude + 0.0000001m, vertices[1].Longitude);
        vertices[4] = new ShapePoint(33.5m, vertices[4].Longitude);

        GeofenceShapes.Polygon(vertices, out var problems).ShouldBeNull();

        problems.Select(static problem => problem.Field).ShouldBe(["vertices[1]", "vertices[4]"]);
        problems.ShouldAllBe(problem => !problem.Message.Contains("33.5"));
    }

    /// <summary>The sides of a bow tie cross: no simple polygon, no inside to tell.</summary>
    [Fact]
    public void A_polygon_whose_sides_cross_says_so()
    {
        ShapePoint[] bowTie = [new(20.5m, -100.5m), new(20.501m, -100.499m), new(20.5m, -100.499m), new(20.501m, -100.5m)];

        GeofenceShapes.Polygon(bowTie, out var problems).ShouldBeNull();

        problems.ShouldHaveSingleItem().Field.ShouldBe("vertices");
    }

    /// <summary>
    /// Three vertices on the central meridian of their zone, −99°, the one line of longitude that the plane keeps straight: no area. (On any other meridian
    /// the plane bends them into a sliver a few micrometres wide, which is valid and harmless: RN-142 measures to its edge, as to a line.)
    /// </summary>
    [Fact]
    public void A_polygon_whose_vertices_lie_on_a_line_has_no_area_and_says_so()
    {
        ShapePoint[] line = [new(20.5m, -99m), new(20.501m, -99m), new(20.502m, -99m)];

        GeofenceShapes.Polygon(line, out var problems).ShouldBeNull();

        problems.ShouldHaveSingleItem().Field.ShouldBe("vertices");
    }

    /// <summary>A ring that passes twice through the same vertex is not simple either: two triangles that touch at a point.</summary>
    [Fact]
    public void A_polygon_that_touches_itself_says_so()
    {
        ShapePoint[] touching =
        [
            new(20.501m, -100.5m), new(20.502m, -100.501m), new(20.502m, -100.499m), new(20.501m, -100.5m), new(20.5m, -100.499m), new(20.5m, -100.501m),
        ];

        GeofenceShapes.Polygon(touching, out var problems).ShouldBeNull();

        problems.ShouldHaveSingleItem().Field.ShouldBe("vertices");
    }

    [Fact]
    public void A_polygon_given_clockwise_is_kept_counter_clockwise()
    {
        var counterClockwise = Ring(8, 150);
        var clockwise = counterClockwise.Reverse().ToList();

        var fromCounterClockwise = GeofenceShapes.Polygon(counterClockwise, out _).ShouldNotBeNull();
        var fromClockwise = GeofenceShapes.Polygon(clockwise, out var problems).ShouldNotBeNull();

        problems.ShouldBeEmpty();
        fromCounterClockwise.Vertices.ShouldBe(counterClockwise.Select(static vertex => vertex.ToCoordinate()));
        fromClockwise.Vertices.ShouldBe(clockwise.Select(static vertex => vertex.ToCoordinate()).Reverse());
        GeofenceShapes.OnPlane(fromClockwise).Shell.IsCCW.ShouldBeTrue();
    }

    [Theory]
    [InlineData(9_000, true)]
    [InlineData(11_000, false)]
    public void A_polygon_fits_in_10_km_around_the_center_of_its_vertices(int radiusM, bool valid)
    {
        var polygon = GeofenceShapes.Polygon(Ring(6, radiusM), out var problems);

        (polygon is not null).ShouldBe(valid);
        if (!valid)
        {
            problems.ShouldHaveSingleItem().Field.ShouldBe("vertices");
        }
    }

    /// <summary>
    /// A regular polygon around (20.5, −100.5), counter-clockwise from the east, with its vertices <paramref name="radiusM"/> from the center and six
    /// decimals: a degree of latitude is about 110.7 km there, one of longitude about 104.3 km.
    /// </summary>
    internal static IReadOnlyList<ShapePoint> Ring(int count, double radiusM, double latitude = 20.5, double longitude = -100.5)
    {
        var vertices = new List<ShapePoint>(count);
        for (var index = 0; index < count; index++)
        {
            var angle = 2 * Math.PI * index / count;
            vertices.Add(new ShapePoint(
                Math.Round((decimal)(latitude + (radiusM * Math.Sin(angle) / 110_700)), 6),
                Math.Round((decimal)(longitude + (radiusM * Math.Cos(angle) / 104_300)), 6)));
        }

        return vertices;
    }

    private static readonly System.Globalization.CultureInfo CultureInfo = System.Globalization.CultureInfo.InvariantCulture;
}
