using Jornada.SharedKernel;
using NetTopologySuite.Geometries;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.Geofence</c> (06 ENT-Geofence, RF-ADM-004): a named zone of a work site from which a punch counts as made there. Its shape lives in its
/// versions (<see cref="GeofenceVersion"/>); the row keeps the name, the status and the version of the whole for <c>If-Match</c>, so a new version and a
/// deactivation are serialized on it.
/// </summary>
internal sealed class Geofence : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The work site.</summary>
    public Guid WorkSiteId { get; set; }

    /// <summary>What the zone is, for people: "Edificio", "Estacionamiento".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary><c>Active</c> or <c>Inactive</c>.</summary>
    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.GeofenceVersion</c> (06 ENT-GeofenceVersion, RF-ADM-004 CA2): one shape of a geofence over a period. It is never edited (content
/// immutable): only <see cref="ValidToUtc"/> is written once, by the next version or the deactivation, so a punch keeps naming the shape it was evaluated
/// with (06 ENT-Punch <c>GeofenceVersionId</c>).
/// </summary>
internal sealed class GeofenceVersion : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The geofence.</summary>
    public Guid GeofenceId { get; set; }

    /// <summary><c>Circle</c> or <c>Polygon</c>.</summary>
    public string Shape { get; set; } = string.Empty;

    /// <summary>The latitude of the center of a circle, as the administrator gave it (six decimals at most); null for a polygon.</summary>
    public decimal? CenterLatitude { get; set; }

    /// <summary>The longitude of the center of a circle; null for a polygon.</summary>
    public decimal? CenterLongitude { get; set; }

    /// <summary>The radius of a circle, in metres; null for a polygon.</summary>
    public int? RadiusM { get; set; }

    /// <summary>
    /// The shape for the spatial index (06: "consultas administrativas"), SRID 4326: the polygon itself, its exterior ring counter-clockwise; for a circle,
    /// its center (<c>SUPUESTO</c> of part 10b-1: SQL Server has no geodesic circle, and a center with <see cref="RadiusM"/> is the circle exactly).
    /// </summary>
    public Geometry Area { get; set; } = Point.Empty;

    /// <summary>
    /// The shape as an RFC 7946 Feature, what the app downloads (06 <c>GeoJson</c>): the center of a circle as a <c>Point</c> with its radius in
    /// <c>properties.radiusM</c>, or the closed counter-clockwise ring of a polygon, with the degrees as the administrator gave them.
    /// </summary>
    public string GeoJson { get; set; } = string.Empty;

    /// <summary>When it started to count: the moment it was saved.</summary>
    public DateTime ValidFromUtc { get; set; }

    /// <summary>When the next version replaced it or the geofence was deactivated (excluded); null while in force.</summary>
    public DateTime? ValidToUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
