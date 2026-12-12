namespace Jornada.Modules.Organization.Domain.Geofences;

/// <summary>A point of the plane of a UTM zone, in metres. Like <see cref="GeoCoordinate"/>, its text never shows where it is.</summary>
/// <param name="EastingM">The easting, with the false easting of 500,000 m of UTM.</param>
/// <param name="NorthingM">The northing from the equator, negative to the south (no false northing: the plane never leaves this module).</param>
internal readonly record struct PlanarPoint(double EastingM, double NorthingM)
{
    /// <summary>The name of the type, never the metres.</summary>
    public override string ToString() => nameof(PlanarPoint);
}

/// <summary>
/// A zone of the Universal Transverse Mercator projection on WGS84 (05 §7.2: a polygon is evaluated "en proyección local (UTM de la zona)"): 6° of
/// longitude, a scale of 0.9996 on its central meridian. Mexico spans the zones 11 to 16.
/// The transverse Mercator is the series of Krüger to the sixth order in <c>n</c>, as Karney (2011, "Transverse Mercator with an accuracy of a few
/// nanometers") gives it: under a millimetre within 3,900 km of the central meridian, far beyond any geofence. It is written here and not taken from
/// ProjNet, which is LGPL-2.1-or-later (05 §3.4.1, BLK-F1-010 part 10a, ADR-IMP-006).
/// </summary>
internal sealed class UtmZone
{
    private const double ScaleFactor = 0.9996;
    private const double FalseEastingM = 500_000;

    // n = f / (2 − f), the third flattening, and its powers.
    private static readonly double N = Wgs84.Flattening / (2 - Wgs84.Flattening);
    private static readonly double N2 = N * N;
    private static readonly double N3 = N2 * N;
    private static readonly double N4 = N3 * N;
    private static readonly double N5 = N4 * N;
    private static readonly double N6 = N5 * N;

    // The radius of the rectifying sphere, A = a / (1 + n) · (1 + n²/4 + n⁴/64 + n⁶/256), times the scale.
    private static readonly double ScaledA = ScaleFactor * Wgs84.SemiMajorAxisM / (1 + N) * (1 + (N2 / 4) + (N4 / 64) + (N6 / 256));

    private static readonly double Eccentricity = Math.Sqrt(Wgs84.EccentricitySquared);

    // 1 − e².
    private static readonly double E2m = 1 - Wgs84.EccentricitySquared;

    // Karney (2011) eq. (35): from the conformal sphere to the plane.
    private static readonly double[] Alpha =
    [
        (N / 2) - (2 * N2 / 3) + (5 * N3 / 16) + (41 * N4 / 180) - (127 * N5 / 288) + (7891 * N6 / 37800),
        (13 * N2 / 48) - (3 * N3 / 5) + (557 * N4 / 1440) + (281 * N5 / 630) - (1983433 * N6 / 1935360),
        (61 * N3 / 240) - (103 * N4 / 140) + (15061 * N5 / 26880) + (167603 * N6 / 181440),
        (49561 * N4 / 161280) - (179 * N5 / 168) + (6601661 * N6 / 7257600),
        (34729 * N5 / 80640) - (3418889 * N6 / 1995840),
        212378941 * N6 / 319334400,
    ];

    // Karney (2011) eq. (36): from the plane back to the conformal sphere.
    private static readonly double[] Beta =
    [
        (N / 2) - (2 * N2 / 3) + (37 * N3 / 96) - (N4 / 360) - (81 * N5 / 512) + (96199 * N6 / 604800),
        (N2 / 48) + (N3 / 15) - (437 * N4 / 1440) + (46 * N5 / 105) - (1118711 * N6 / 3870720),
        (17 * N3 / 480) - (37 * N4 / 840) - (209 * N5 / 4480) + (5569 * N6 / 90720),
        (4397 * N4 / 161280) - (11 * N5 / 504) - (830251 * N6 / 7257600),
        (4583 * N5 / 161280) - (108847 * N6 / 3991680),
        20648693 * N6 / 638668800,
    ];

    private UtmZone(int number) => Number = number;

    /// <summary>The number of the zone, 1 to 60.</summary>
    public int Number { get; }

    /// <summary>The central meridian of the zone, in degrees: <c>6 · zone − 183</c>.</summary>
    public double CentralMeridian => (6 * Number) - 183;

    /// <summary>The zone that holds a longitude: <c>⌊(longitude + 180) / 6⌋ + 1</c>, and 60 for 180°. The exceptions of Norway and Svalbard do not reach Mexico.</summary>
    public static UtmZone Of(double longitude)
    {
        if (double.IsNaN(longitude) || longitude is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), "A longitude goes from −180 to 180.");
        }

        return new UtmZone(Math.Min(60, (int)Math.Floor((longitude + 180) / 6) + 1));
    }

    /// <summary>The point of the plane of this zone for <paramref name="point"/>, which may lie in a neighbouring zone (the series stays exact there).</summary>
    public PlanarPoint Forward(GeoCoordinate point)
    {
        var lambda = Geodesic.Radians(Normalize(point.Longitude - CentralMeridian));
        var taup = Taup(Math.Tan(Geodesic.Radians(point.Latitude)));
        var (sinLambda, cosLambda) = Math.SinCos(lambda);
        var xip = Math.Atan2(taup, cosLambda);
        var etap = Math.Asinh(sinLambda / Math.Sqrt((taup * taup) + (cosLambda * cosLambda)));

        double xi = xip, eta = etap;
        for (var j = 1; j <= Alpha.Length; j++)
        {
            xi += Alpha[j - 1] * Math.Sin(2 * j * xip) * Math.Cosh(2 * j * etap);
            eta += Alpha[j - 1] * Math.Cos(2 * j * xip) * Math.Sinh(2 * j * etap);
        }

        return new PlanarPoint(FalseEastingM + (ScaledA * eta), ScaledA * xi);
    }

    /// <summary>The point on the ellipsoid of a point of the plane of this zone: the inverse of <see cref="Forward"/>.</summary>
    public GeoCoordinate Inverse(PlanarPoint point)
    {
        var xi = point.NorthingM / ScaledA;
        var eta = (point.EastingM - FalseEastingM) / ScaledA;

        double xip = xi, etap = eta;
        for (var j = 1; j <= Beta.Length; j++)
        {
            xip -= Beta[j - 1] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
            etap -= Beta[j - 1] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
        }

        var sinhEtap = Math.Sinh(etap);
        var (sinXip, cosXip) = Math.SinCos(xip);
        var taup = sinXip / Math.Sqrt((sinhEtap * sinhEtap) + (cosXip * cosXip));
        var lambda = Math.Atan2(sinhEtap, cosXip);
        var latitude = Geodesic.Degrees(Math.Atan(Tau(taup)));
        return new GeoCoordinate(latitude, Normalize(Geodesic.Degrees(lambda) + CentralMeridian));
    }

    // τ′ (the tangent of the conformal latitude) from τ (the tangent of the latitude): Karney (2011) eq. (7)–(9).
    private static double Taup(double tau)
    {
        var tau1 = Math.Sqrt(1 + (tau * tau));
        var sigma = Math.Sinh(Eccentricity * Math.Atanh(Eccentricity * tau / tau1));
        return (Math.Sqrt(1 + (sigma * sigma)) * tau) - (sigma * tau1);
    }

    // τ from τ′ by Newton's method, as GeographicLib's Math::tauf: converges in two or three steps.
    private static double Tau(double taup)
    {
        var tau = taup / E2m;
        for (var iteration = 0; iteration < 10; iteration++)
        {
            var taupa = Taup(tau);
            var delta = (taup - taupa) * (1 + (E2m * tau * tau))
                / (E2m * Math.Sqrt(1 + (tau * tau)) * Math.Sqrt(1 + (taupa * taupa)));
            tau += delta;
            if (Math.Abs(delta) < 1e-14 * Math.Max(1, Math.Abs(tau)))
            {
                break;
            }
        }

        return tau;
    }

    // A difference of longitudes back into −180..180.
    private static double Normalize(double degrees)
    {
        var value = Math.IEEERemainder(degrees, 360);
        return value == -180 ? 180 : value;
    }
}
