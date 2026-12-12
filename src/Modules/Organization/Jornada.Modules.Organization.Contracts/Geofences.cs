using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// A reading of location against the geofences of a work site (RN-142, <see cref="IOrganizationQueries.EvaluateGeofencesAsync"/>): the degrees in WGS84
/// and the accuracy in metres. The degrees of a worker are personal data (PRV-015): <see cref="ToString"/> never shows them, nor does any exception.
/// </summary>
public sealed record GeofenceReading
{
    /// <summary>The coarsest accuracy a reading can claim (07 <c>LocationEvidence.accuracyM</c>), in metres.</summary>
    public const int MaxAccuracyM = 100_000;

    /// <summary>A reading.</summary>
    /// <param name="latitude">The latitude, from −90 to 90 degrees.</param>
    /// <param name="longitude">The longitude, from −180 to 180 degrees.</param>
    /// <param name="accuracyM">The radius of its circle of confidence, from 0 to <see cref="MaxAccuracyM"/> metres.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value out of its range (the message never repeats it).</exception>
    public GeofenceReading(double latitude, double longitude, int accuracyM)
    {
        Latitude = latitude is >= -90 and <= 90 ? latitude : throw new ArgumentOutOfRangeException(nameof(latitude), "The latitude is from -90 to 90 degrees.");
        Longitude = longitude is >= -180 and <= 180
            ? longitude
            : throw new ArgumentOutOfRangeException(nameof(longitude), "The longitude is from -180 to 180 degrees.");
        AccuracyM = accuracyM is >= 0 and <= MaxAccuracyM
            ? accuracyM
            : throw new ArgumentOutOfRangeException(nameof(accuracyM), "The accuracy is from 0 to 100,000 m.");
    }

    /// <summary>The latitude, in degrees.</summary>
    public double Latitude { get; }

    /// <summary>The longitude, in degrees.</summary>
    public double Longitude { get; }

    /// <summary>The accuracy, in metres.</summary>
    public int AccuracyM { get; }

    /// <summary>The type, without the degrees.</summary>
    public override string ToString() => nameof(GeofenceReading);
}

/// <summary>
/// What the geofences of a work site say of a reading (RN-142, 05 §7.2, 06 ENT-Punch <c>GeofenceResult</c>, <c>GeofenceVersionId</c> and the distances of
/// D34). Identifiers and metres only: never the degrees.
/// </summary>
/// <param name="Result">One of <see cref="GeofenceResults.All"/>.</param>
/// <param name="GeofenceId">The geofence of the version evaluated; null when no geofence of the work site was in force.</param>
/// <param name="GeofenceVersionId">The version evaluated (06 ENT-Punch <c>GeofenceVersionId</c>); null when none was in force.</param>
/// <param name="ReviewerDistanceM">
/// The distance outside its edge, rounded to 10 m: 0 inside or on the edge (D34, what the reviewer sees in <c>PunchLocation</c>). Null without a version.
/// </param>
/// <param name="RecordDistanceM">
/// The distance outside its edge rounded to 100 m, 0 when <c>Inside</c> (D34, the one of <c>Punch</c> and of the chain). Null without a version.
/// </param>
public sealed record GeofenceOutcome(string Result, Guid? GeofenceId, Guid? GeofenceVersionId, int? ReviewerDistanceM, int? RecordDistanceM);

/// <summary>The results of a geofence (06 ENT-Punch <c>GeofenceResult</c>, <c>CK_Punch_GeofenceResult</c>).</summary>
public static class GeofenceResults
{
    /// <summary>Inside a geofence in force, with the benefit of the doubt of RN-142.</summary>
    public const string Inside = "Inside";

    /// <summary>Outside every geofence in force, with a reading accurate enough to say so.</summary>
    public const string Outside = "Outside";

    /// <summary>The reading is too coarse to say, or no geofence of the work site was in force.</summary>
    public const string Indeterminate = "Indeterminate";

    /// <summary>All of them.</summary>
    public static IReadOnlyList<string> All { get; } = [Inside, Outside, Indeterminate];
}

/// <summary>
/// A version of a geofence of a work site in force at an instant (05 §6.3, 07 <c>GET /me/punch-context</c>: "geocercas vigentes (GeoJSON + versión)",
/// <see cref="IOrganizationQueries.GetGeofencesInForceAsync"/>): what the app needs to evaluate a punch offline, only for its UX (RF-VER-002 CA3). The
/// degrees are those of a zone of the work site, never of a worker; a circle has its center and radius, a polygon its closed ring.
/// </summary>
/// <param name="GeofenceId">The geofence.</param>
/// <param name="VersionId">The version in force (the one the server would evaluate).</param>
/// <param name="Name">What the zone is ("Edificio", "Estacionamiento").</param>
/// <param name="Shape"><c>Circle</c> or <c>Polygon</c>.</param>
/// <param name="Center">The center of a circle as <c>[longitude, latitude]</c> (GeoJSON order), without trailing zeros; null for a polygon.</param>
/// <param name="RadiusM">The radius of a circle, in metres; null for a polygon.</param>
/// <param name="Ring">The ring of a polygon, closed and counter-clockwise, each position <c>[longitude, latitude]</c>; null for a circle.</param>
/// <param name="ValidFrom">When the version started to count.</param>
/// <param name="ValidTo">When it stops counting, when that is already known; null while open.</param>
public sealed record GeofenceInForce(
    Guid GeofenceId,
    Guid VersionId,
    string Name,
    string Shape,
    IReadOnlyList<decimal>? Center,
    int? RadiusM,
    IReadOnlyList<IReadOnlyList<decimal>>? Ring,
    Instant ValidFrom,
    Instant? ValidTo);
