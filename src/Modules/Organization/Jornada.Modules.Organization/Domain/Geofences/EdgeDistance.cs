using NetTopologySuite.Operation.Distance;

namespace Jornada.Modules.Organization.Domain.Geofences;

/// <summary>
/// How far a reading is from the edge of a geofence (RN-142: <c>dist − r</c>), as a signed distance in metres: negative inside, 0 on the edge, positive
/// outside. RN-142 writes it for a circle; for a polygon it is the same idea, the distance to the nearest point of its edge (05 §7.2).
/// </summary>
internal static class EdgeDistance
{
    /// <summary>
    /// Beyond this distance from a vertex, a reading is far from any polygon of at most 10 km (<see cref="GeofenceShapes.MaxExtentM"/>), and the plane of the
    /// zone is no longer faithful there: the distance to the nearest vertex is within about 1 % of the one to the edge.
    /// </summary>
    public const double FarM = 1_000_000;

    /// <summary>The signed distance from <paramref name="point"/> to the edge of <paramref name="shape"/>, in metres.</summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>A circle: the distance along the ellipsoid to its center, minus its radius.</item>
    /// <item>A polygon: on the plane of its zone, whether it covers the point (its edge included) and which point of its edge is the nearest; then the
    /// distance along the ellipsoid to that point, negative when it covers the point. The plane only picks the point; the metres are the ellipsoid's.</item>
    /// <item>A polygon and a reading more than <see cref="FarM"/> from its first vertex (a reading abroad, real or simulated): the distance to its nearest
    /// vertex, outside.</item>
    /// </list>
    /// </remarks>
    public static double SignedM(GeofenceShape shape, GeoCoordinate point)
    {
        ArgumentNullException.ThrowIfNull(shape);
        switch (shape)
        {
            case GeofenceShape.Circle circle:
                return Geodesic.DistanceM(circle.Center, point) - circle.RadiusM;
            case GeofenceShape.Polygon polygon:
                if (Geodesic.DistanceM(polygon.Vertices[0], point) > FarM)
                {
                    return polygon.Vertices.Min(vertex => Geodesic.DistanceM(vertex, point));
                }

                var zone = polygon.Zone;
                var plane = GeofenceShapes.OnPlane(polygon);
                var reading = GeofenceShapes.OnPlane(zone, point);
                var nearest = DistanceOp.NearestPoints(plane.Shell, reading)[0];
                var distance = Geodesic.DistanceM(point, zone.Inverse(new PlanarPoint(nearest.X, nearest.Y)));
                return plane.Covers(reading) ? -distance : distance;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape), shape.GetType().Name, "An unknown shape.");
        }
    }
}
