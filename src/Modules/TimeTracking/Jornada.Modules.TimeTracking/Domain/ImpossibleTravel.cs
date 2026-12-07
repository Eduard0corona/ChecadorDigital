using NodaTime;

namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>Where and when a worker punched, as the detector of impossible travel compares it (RN-147): the degrees, the accuracy and the trusted time.</summary>
/// <param name="Latitude">The latitude, −90 to 90.</param>
/// <param name="Longitude">The longitude, −180 to 180.</param>
/// <param name="AccuracyM">The accuracy the device reported, in metres.</param>
/// <param name="At">The trusted time of the punch (RN-007).</param>
internal sealed record TravelPoint(double Latitude, double Longitude, int AccuracyM, Instant At);

/// <summary>
/// <c>ImpossibleTravel</c> (RN-147, RF-VER-012 CA2; BLK-F1-018 part 18d): the speed between two consecutive punches of a worker — the great-circle distance
/// between their readings (haversine) over the time between them — above <c>Verification.impossible_travel_kmh</c> (250 km/h by default).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the distance is taken less the accuracies of both readings, so two readings whose circles touch never count as a trip: a reading of
/// 5 km of accuracy a minute after another one in the same town is not a journey at 300 km/h. Two punches at the same instant (an offline punch and an
/// online one) are impossible as soon as their circles are apart.
/// </remarks>
internal static class ImpossibleTravel
{
    /// <summary>The mean radius of the Earth (IUGG), in kilometres.</summary>
    public const double EarthRadiusKm = 6371.0088;

    /// <summary>The great-circle distance between two points, in kilometres (haversine).</summary>
    /// <param name="from">One point.</param>
    /// <param name="to">The other one.</param>
    public static double DistanceKm(TravelPoint from, TravelPoint to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        var latitude1 = Radians(from.Latitude);
        var latitude2 = Radians(to.Latitude);
        var halfLatitude = Math.Sin((latitude2 - latitude1) / 2);
        var halfLongitude = Math.Sin(Radians(to.Longitude - from.Longitude) / 2);
        var h = (halfLatitude * halfLatitude) + (Math.Cos(latitude1) * Math.Cos(latitude2) * halfLongitude * halfLongitude);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>
    /// Whether going from one punch to the other is faster than <paramref name="thresholdKmh"/>: the distance less both accuracies, over the time between
    /// the two (in either order), is above it.
    /// </summary>
    /// <param name="earlier">One punch.</param>
    /// <param name="later">The other one.</param>
    /// <param name="thresholdKmh"><c>Verification.impossible_travel_kmh</c>, at least 1.</param>
    public static bool Exceeds(TravelPoint earlier, TravelPoint later, int thresholdKmh)
    {
        ArgumentNullException.ThrowIfNull(earlier);
        ArgumentNullException.ThrowIfNull(later);
        ArgumentOutOfRangeException.ThrowIfLessThan(thresholdKmh, 1);
        var apartKm = DistanceKm(earlier, later) - ((Math.Max(0, earlier.AccuracyM) + Math.Max(0, later.AccuracyM)) / 1000.0);
        if (apartKm <= 0)
        {
            return false;
        }

        // speed > threshold, without dividing by a time that may be zero: distance > threshold × hours.
        var hours = Math.Abs((later.At - earlier.At).TotalHours);
        return apartKm > thresholdKmh * hours;
    }

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}
