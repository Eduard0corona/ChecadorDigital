using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchLocation</c> (06 ENT-PunchLocation, 05 §5.3, ADR-004): the reading of the location of a punch, one per punch, encrypted and apart
/// from it so the retention can delete it at 90 days (D34, PRV-015) while the punch keeps its <c>LocationCommitment</c> and its municipality. Suppressible
/// (06 §5.1): the application only inserts it; only <c>jornada_retention_role</c> deletes it. With the row deleted, its salt goes too, and the commitment
/// can no longer be checked against any coordinates (they have little entropy: without the salt they could be found by brute force).
/// </summary>
internal sealed class PunchLocation : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The punch, 1:1.</summary>
    public Guid PunchId { get; set; }

    /// <summary>The trusted time of the punch (06: "copia de la hora confiable"): the order of the table and of its retention.</summary>
    public DateTime CapturedAtUtc { get; set; }

    /// <summary>
    /// <c>lat=…|lon=…|acc=…|fix=…</c> encrypted with AES-256-GCM under the data key of the tenant (06 §6), with the AAD
    /// <c>tenantId|time.PunchLocation|CoordinatesCipher|punchId</c>: the same text its commitment covers. Personal data.
    /// </summary>
    public byte[]? CoordinatesCipher { get; set; }

    /// <summary>The random salt of the commitment, 32 bytes.</summary>
    public byte[]? Salt { get; set; }

    /// <summary>The version of the data key in the header of the cipher (06 <c>KeyVersion</c>); the cipher carries its year too.</summary>
    public int? KeyVersion { get; set; }

    /// <summary>The accuracy the device reported, in metres.</summary>
    public int? AccuracyM { get; set; }

    /// <summary>The device said the location is simulated (signal <c>MockLocationDetected</c>).</summary>
    public bool IsMocked { get; set; }

    /// <summary>The person allowed only an approximate location (signal <c>ApproximateLocationOnly</c>).</summary>
    public bool IsApproximate { get; set; }

    /// <summary>
    /// The distance to the edge of the geofence rounded to 10 m, for the reviewer (05 §7.2, D34); deleted with the coordinates. The evaluation of the
    /// geofences in the punch fills it (BLK-F1-010 part 10d-2).
    /// </summary>
    public int? DistanceToGeofenceM { get; set; }

    /// <summary>When the retention deletes it by default (R-GEO, 90 days, D34); the job reads the period in force and the holds (06 §8).</summary>
    public DateTime RetainUntilUtc { get; set; }

    /// <summary>When it was suppressed; null while it is not.</summary>
    public DateTime? SuppressedAtUtc { get; set; }
}
