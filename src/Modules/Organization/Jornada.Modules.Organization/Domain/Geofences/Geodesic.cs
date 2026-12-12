namespace Jornada.Modules.Organization.Domain.Geofences;

/// <summary>
/// A point on the WGS84 ellipsoid, in decimal degrees: a vertex or the center of a geofence, or the reading of a phone when it punches (RF-VER-001).
/// Its text never shows the degrees: the reading of a worker is personal data (08 §5, PRV-015), and a log or an exception that prints a coordinate would
/// carry it.
/// </summary>
/// <param name="Latitude">From −90 (south) to 90 (north).</param>
/// <param name="Longitude">From −180 (west) to 180 (east).</param>
internal readonly record struct GeoCoordinate(double Latitude, double Longitude)
{
    /// <summary>The name of the type, never the degrees.</summary>
    public override string ToString() => nameof(GeoCoordinate);
}

/// <summary>The WGS84 ellipsoid, the one of GPS and of every coordinate the system keeps (EPSG:4326). Physical constants, not legal parameters.</summary>
internal static class Wgs84
{
    /// <summary>The semi-major axis <c>a</c>, in metres.</summary>
    public const double SemiMajorAxisM = 6_378_137.0;

    /// <summary>The flattening <c>f</c>.</summary>
    public const double Flattening = 1 / 298.257223563;

    /// <summary>The semi-minor axis <c>b = a(1 − f)</c>, in metres.</summary>
    public const double SemiMinorAxisM = SemiMajorAxisM * (1 - Flattening);

    /// <summary>The square of the first eccentricity, <c>e² = f(2 − f)</c>.</summary>
    public const double EccentricitySquared = Flattening * (2 - Flattening);

    /// <summary>The mean radius <c>(2a + b) / 3</c>, in metres: the sphere of the fallback of <see cref="Geodesic.DistanceM"/>.</summary>
    public const double MeanRadiusM = (2 * SemiMajorAxisM + SemiMinorAxisM) / 3;
}

/// <summary>
/// The distance between two points on the ellipsoid (05 §7.2: "distancia geodésica"), with the inverse formula of Vincenty (1975): under a millimetre for
/// any two points that are not nearly antipodal. <c>SUPUESTO</c> (BLK-F1-010 part 10a, ADR-IMP-006): ellipsoidal rather than the haversine of 05 §7.2,
/// whose sphere errs by up to 0.5 % (about 10 m at the radius of 2,000 m of RF-VER-002), more than the rounding to 10 m that the reviewer sees (D34).
/// </summary>
internal static class Geodesic
{
    // The iteration converges in a handful of steps for any two points of Mexico; 200 bounds the nearly antipodal case, where it may not.
    private const int MaxIterations = 200;
    private const double Convergence = 1e-12;

    /// <summary>
    /// The distance from <paramref name="from"/> to <paramref name="to"/> along the ellipsoid, in metres; 0 for the same point. For two nearly antipodal points,
    /// where the iteration of Vincenty does not converge (only a reading on the other side of the Earth from the geofence, more than 19,000 km away), the
    /// great circle on the sphere of <see cref="Wgs84.MeanRadiusM"/>: off by under 0.5 %, and the result is <c>Outside</c> by thousands of kilometres anyway.
    /// </summary>
    public static double DistanceM(GeoCoordinate from, GeoCoordinate to)
    {
        const double f = Wgs84.Flattening;
        const double a = Wgs84.SemiMajorAxisM;
        const double b = Wgs84.SemiMinorAxisM;

        var l = Radians(to.Longitude - from.Longitude);
        var u1 = Math.Atan((1 - f) * Math.Tan(Radians(from.Latitude)));
        var u2 = Math.Atan((1 - f) * Math.Tan(Radians(to.Latitude)));
        var (sinU1, cosU1) = Math.SinCos(u1);
        var (sinU2, cosU2) = Math.SinCos(u2);

        var lambda = l;
        for (var iteration = 0; iteration < MaxIterations; iteration++)
        {
            var (sinLambda, cosLambda) = Math.SinCos(lambda);
            var sinSigma = Math.Sqrt(
                Square(cosU2 * sinLambda) + Square((cosU1 * sinU2) - (sinU1 * cosU2 * cosLambda)));
            if (sinSigma == 0)
            {
                return 0;
            }

            var cosSigma = (sinU1 * sinU2) + (cosU1 * cosU2 * cosLambda);
            var sigma = Math.Atan2(sinSigma, cosSigma);
            var sinAlpha = cosU1 * cosU2 * sinLambda / sinSigma;
            var cosSquaredAlpha = 1 - Square(sinAlpha);

            // On the equator cos²α is 0 and the term vanishes (Vincenty's note on equatorial lines).
            var cos2SigmaM = cosSquaredAlpha == 0 ? 0 : cosSigma - (2 * sinU1 * sinU2 / cosSquaredAlpha);
            var c = f / 16 * cosSquaredAlpha * (4 + (f * (4 - (3 * cosSquaredAlpha))));
            var previous = lambda;
            lambda = l + ((1 - c) * f * sinAlpha
                * (sigma + (c * sinSigma * (cos2SigmaM + (c * cosSigma * (-1 + (2 * Square(cos2SigmaM))))))));

            if (Math.Abs(lambda - previous) < Convergence)
            {
                var uSquared = cosSquaredAlpha * (Square(a) - Square(b)) / Square(b);
                var bigA = 1 + (uSquared / 16384 * (4096 + (uSquared * (-768 + (uSquared * (320 - (175 * uSquared)))))));
                var bigB = uSquared / 1024 * (256 + (uSquared * (-128 + (uSquared * (74 - (47 * uSquared))))));
                var deltaSigma = bigB * sinSigma * (cos2SigmaM + (bigB / 4 * ((cosSigma * (-1 + (2 * Square(cos2SigmaM))))
                    - (bigB / 6 * cos2SigmaM * (-3 + (4 * Square(sinSigma))) * (-3 + (4 * Square(cos2SigmaM)))))));
                return b * bigA * (sigma - deltaSigma);
            }
        }

        return GreatCircleM(from, to);
    }

    /// <summary>The great circle on the sphere of <see cref="Wgs84.MeanRadiusM"/> (haversine): the fallback of <see cref="DistanceM"/>.</summary>
    public static double GreatCircleM(GeoCoordinate from, GeoCoordinate to)
    {
        var halfLatitude = Radians(to.Latitude - from.Latitude) / 2;
        var halfLongitude = Radians(to.Longitude - from.Longitude) / 2;
        var h = Square(Math.Sin(halfLatitude))
            + (Math.Cos(Radians(from.Latitude)) * Math.Cos(Radians(to.Latitude)) * Square(Math.Sin(halfLongitude)));
        return 2 * Wgs84.MeanRadiusM * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Degrees to radians.</summary>
    public static double Radians(double degrees) => degrees * Math.PI / 180;

    /// <summary>Radians to degrees.</summary>
    public static double Degrees(double radians) => radians * 180 / Math.PI;

    private static double Square(double value) => value * value;
}
