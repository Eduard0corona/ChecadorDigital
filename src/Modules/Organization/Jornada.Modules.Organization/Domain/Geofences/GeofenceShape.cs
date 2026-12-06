using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Valid;

namespace Jornada.Modules.Organization.Domain.Geofences;

/// <summary>The shape of a version of a geofence (06 ENT-GeofenceVersion <c>Shape</c>): a circle or a polygon. Built only by <see cref="GeofenceShapes"/>.</summary>
internal abstract record GeofenceShape
{
    private GeofenceShape()
    {
    }

    /// <summary>A circle: its center and its radius (06 <c>CenterLatitude</c>, <c>CenterLongitude</c>, <c>RadiusM</c>).</summary>
    /// <param name="Center">The center.</param>
    /// <param name="RadiusM">The radius, 50 to 2,000 m.</param>
    internal sealed record Circle(GeoCoordinate Center, int RadiusM) : GeofenceShape;

    /// <summary>
    /// A simple polygon: its vertices counter-clockwise, without repeating the first one at the end. Counter-clockwise is what RFC 7946 asks of the
    /// exterior ring of the GeoJSON that the app downloads, and what the <c>geography</c> of SQL Server reads as the inside (06 <c>Area</c>, <c>GeoJson</c>).
    /// </summary>
    /// <param name="Vertices">3 to 50 vertices.</param>
    internal sealed record Polygon(IReadOnlyList<GeoCoordinate> Vertices) : GeofenceShape
    {
        /// <summary>The zone of its plane (05 §7.2): the one of the mean longitude of its vertices.</summary>
        public UtmZone Zone => UtmZone.Of(Vertices.Average(static vertex => vertex.Longitude));
    }
}

/// <summary>
/// A degree of a vertex or of a center, as an administrator gives it: a decimal, so its number of decimals can be checked. A center may be the pin of the
/// home of a worker (08 D08, RF-MOD-006), personal data (PRV-015): <see cref="ToString"/> never shows its degrees, as <see cref="GeoCoordinate"/>.
/// </summary>
/// <param name="Latitude">The latitude.</param>
/// <param name="Longitude">The longitude.</param>
internal readonly record struct ShapePoint(decimal Latitude, decimal Longitude)
{
    /// <summary>The point for the arithmetic of the ellipsoid.</summary>
    public GeoCoordinate ToCoordinate() => new((double)Latitude, (double)Longitude);

    /// <summary>The type, without the degrees.</summary>
    public override string ToString() => nameof(ShapePoint);
}

/// <summary>Why a shape is not valid: the field and the reason, in Spanish, without the degrees.</summary>
/// <param name="Field"><c>center</c>, <c>radiusM</c>, <c>vertices</c> or <c>vertices[i]</c> (from 0).</param>
/// <param name="Message">The reason.</param>
internal sealed record ShapeProblem(string Field, string Message);

/// <summary>
/// The shapes a geofence may take (RF-VER-002, RF-ADM-004, 06 ENT-GeofenceVersion), and why one is not valid:
/// <list type="bullet">
/// <item>a circle has a radius of 50 to 2,000 m (02 RF-VER-002; 06 has a CK of 30 and recommends 50, 08 §4.3);</item>
/// <item>a polygon has 3 to 50 distinct vertices (RF-VER-002: "hasta 50 vértices"), may repeat the first one at the end, never repeats a vertex right after
/// itself, and its sides neither cross nor touch (a simple polygon, with an area);</item>
/// <item>every point is inside Mexico (latitude 14 to 33, longitude −119 to −86, as the work sites, CK_WorkSite_Coords) with at most six decimals
/// (06 <c>dec(9,6)</c>, about 11 cm);</item>
/// <item><c>SUPUESTO</c> (BLK-F1-010 part 10a): every vertex of a polygon lies within 10 km of the center of its vertices. A geofence is a place of
/// work, and the plane of the zone (05 §7.2) is only faithful over a few kilometres: its straight sides drift from the geodesics on longer ones.</item>
/// </list>
/// A polygon given clockwise is kept counter-clockwise; the inside is the same.
/// </summary>
internal static class GeofenceShapes
{
    /// <summary>The smallest radius, in metres.</summary>
    public const int MinRadiusM = 50;

    /// <summary>The largest radius, in metres.</summary>
    public const int MaxRadiusM = 2_000;

    /// <summary>The fewest vertices of a polygon.</summary>
    public const int MinVertices = 3;

    /// <summary>The most vertices of a polygon.</summary>
    public const int MaxVertices = 50;

    /// <summary>How far a vertex may lie from the center of the vertices, in metres.</summary>
    public const double MaxExtentM = 10_000;

    private const decimal MinLatitude = 14m, MaxLatitude = 33m, MinLongitude = -119m, MaxLongitude = -86m;

    private static readonly GeometryFactory Plane = new(new PrecisionModel(PrecisionModels.Floating), 0);

    /// <summary>A circle, or null with its problems.</summary>
    public static GeofenceShape.Circle? Circle(ShapePoint center, int radiusM, out IReadOnlyList<ShapeProblem> problems)
    {
        var found = new List<ShapeProblem>();
        if (!InMexico(center))
        {
            found.Add(new("center", "El centro queda dentro de México (latitud 14 a 33, longitud -119 a -86) con a lo más seis decimales."));
        }

        if (radiusM is < MinRadiusM or > MaxRadiusM)
        {
            found.Add(new("radiusM", "El radio va de 50 a 2,000 metros."));
        }

        problems = found;
        return found.Count == 0 ? new GeofenceShape.Circle(center.ToCoordinate(), radiusM) : null;
    }

    /// <summary>A polygon, or null with its problems.</summary>
    public static GeofenceShape.Polygon? Polygon(IReadOnlyList<ShapePoint> vertices, out IReadOnlyList<ShapeProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        var found = new List<ShapeProblem>();
        problems = found;

        // The first vertex repeated at the end closes the ring, as GeoJSON writes it; it is not another vertex.
        var open = vertices.Count > 1 && vertices[^1] == vertices[0] ? vertices.Take(vertices.Count - 1).ToList() : vertices.ToList();
        if (open.Count is < MinVertices or > MaxVertices)
        {
            found.Add(new("vertices", "El polígono lleva de 3 a 50 vértices."));
            return null;
        }

        for (var index = 0; index < open.Count; index++)
        {
            if (!InMexico(open[index]))
            {
                found.Add(new($"vertices[{index}]", $"El vértice {index + 1} queda dentro de México (latitud 14 a 33, longitud -119 a -86) con a lo más seis decimales."));
            }
            else if (index > 0 && open[index] == open[index - 1])
            {
                found.Add(new($"vertices[{index}]", $"El vértice {index + 1} repite al anterior."));
            }
        }

        // Closed twice (the first vertex at the end two times): the last one still repeats the first, which comes right after it on the ring.
        if (found.Count == 0 && open[^1] == open[0])
        {
            found.Add(new($"vertices[{open.Count - 1}]", $"El vértice {open.Count} repite al primero."));
        }

        if (found.Count > 0)
        {
            return null;
        }

        var coordinates = open.Select(static vertex => vertex.ToCoordinate()).ToList();
        var shape = new GeofenceShape.Polygon(coordinates);
        var ring = Project(shape);
        var meanEasting = ring.Take(ring.Length - 1).Average(static point => point.X);
        var meanNorthing = ring.Take(ring.Length - 1).Average(static point => point.Y);
        if (ring.Any(point => Math.Sqrt(Square(point.X - meanEasting) + Square(point.Y - meanNorthing)) > MaxExtentM))
        {
            found.Add(new("vertices", "El polígono cabe en 10 km alrededor del centro de sus vértices."));
            return null;
        }

        var polygon = Plane.CreatePolygon(ring);
        if (!new IsValidOp(polygon).IsValid || !(polygon.Area > 0))
        {
            found.Add(new("vertices", "Los lados del polígono no se cruzan ni se tocan, y encierran un área."));
            return null;
        }

        // The shoelace of the plane is positive counter-clockwise; the transverse Mercator keeps the orientation of longitude and latitude.
        return polygon.Shell.IsCCW ? shape : new GeofenceShape.Polygon(Enumerable.Reverse(coordinates).ToList());
    }

    /// <summary>The closed ring of a polygon on the plane of its zone, the first vertex repeated at the end.</summary>
    public static Coordinate[] Project(GeofenceShape.Polygon polygon)
    {
        ArgumentNullException.ThrowIfNull(polygon);
        var zone = polygon.Zone;
        var ring = new Coordinate[polygon.Vertices.Count + 1];
        for (var index = 0; index < polygon.Vertices.Count; index++)
        {
            var point = zone.Forward(polygon.Vertices[index]);
            ring[index] = new Coordinate(point.EastingM, point.NorthingM);
        }

        ring[^1] = ring[0].Copy();
        return ring;
    }

    /// <summary>The polygon on the plane of its zone (NetTopologySuite).</summary>
    public static NetTopologySuite.Geometries.Polygon OnPlane(GeofenceShape.Polygon polygon) => Plane.CreatePolygon(Project(polygon));

    /// <summary>A point on the plane of a zone (NetTopologySuite).</summary>
    public static Point OnPlane(UtmZone zone, GeoCoordinate point)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var planar = zone.Forward(point);
        return Plane.CreatePoint(new Coordinate(planar.EastingM, planar.NorthingM));
    }

    private static bool InMexico(ShapePoint point) =>
        point.Latitude is >= MinLatitude and <= MaxLatitude
        && point.Longitude is >= MinLongitude and <= MaxLongitude
        && decimal.Round(point.Latitude, 6) == point.Latitude
        && decimal.Round(point.Longitude, 6) == point.Longitude;

    private static double Square(double value) => value * value;
}
