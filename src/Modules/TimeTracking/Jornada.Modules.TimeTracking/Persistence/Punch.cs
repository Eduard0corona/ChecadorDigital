using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.Punch</c> (06 ENT-Punch). Append-only (06 §5.1): never updated nor deleted. Two kinds of rows live in it while BLK-F1-006 is built
/// (parts 6c to 6i, expand only): the provisional rows of the walking skeleton (10 BLK-F0-012: an online web punch without verification nor chain) and the
/// canonical rows of the punch path (6d), which also carry the folio, the context of the day, the verification, the initial status and the entry of the
/// ledger. <c>CK_Punch_Canonical</c> keeps a row wholly one kind or the other: the canonical columns are all null or all set.
/// </summary>
internal sealed class Punch : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>
    /// The worker: the employee record linked to the membership of the person who records it (06 ENT-TenantMembership). Before BLK-F1-002 (part 2e-4) the
    /// skeleton stored the <c>UserId</c> of the person here; those rows stay as they are (append-only) and belong to no worker.
    /// </summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>
    /// The employer of the labour relation in force at the trusted time (06 ENT-Punch, O-1), from <c>IOrganizationQueries.GetPunchContextAsync</c>. Null
    /// only on the rows recorded before BLK-F1-002 (part 2e-4); BLK-F1-006 makes it required.
    /// </summary>
    public Guid? EmployerId { get; set; }

    /// <summary>The work site of the adscription in force at the trusted time (06 ENT-Punch); null only on the rows recorded before BLK-F1-002 (part 2e-4).</summary>
    public Guid? WorkSiteId { get; set; }

    /// <summary>UUIDv7 of the client; the key of idempotency, unique per tenant (RN-023).</summary>
    public Guid ClientPunchId { get; set; }

    /// <summary><c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c>, <c>BreakEnd</c>.</summary>
    public string PunchType { get; set; } = string.Empty;

    /// <summary>Only with <c>BreakStart</c> (RN-026).</summary>
    public string? BreakType { get; set; }

    /// <summary>
    /// <c>Web</c> for a punch of the browser; <c>Correction</c> for the punch an accepted <c>AddPunch</c> created (BLK-F1-019 part 19e-2, RN-162), which names
    /// its correction in <see cref="CorrectionId"/>.
    /// </summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>Always false: the skeleton only records online punches.</summary>
    public bool CapturedOffline { get; set; }

    /// <summary>The official time (RN-007): online, the receipt by the server; for a punch of a correction, the time the worker accepted.</summary>
    public DateTime TrustedOccurredAtUtc { get; set; }

    /// <summary><c>ServerReceipt</c> online; <c>Unverifiable</c> for a punch of a correction, whose time no clock observed.</summary>
    public string TrustedTimeSource { get; set; } = string.Empty;

    /// <summary>The receipt by the server (<c>ServerReceivedAt</c>).</summary>
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>The time of the device with its offset, as the client sent it; always kept (NRM-004) and never used as the official time.</summary>
    public DateTimeOffset? DeviceWallClock { get; set; }

    /// <summary>
    /// <c>ServerObserved</c> for an online punch, observed by the server (RN-007); <c>UnanchoredEstimate</c> for a punch of a correction, whose time was
    /// agreed, not observed, and is never shown as certified.
    /// </summary>
    public string TimeEvidenceStatus { get; set; } = string.Empty;

    /// <summary>The IANA zone of the place of capture, as the client declared it.</summary>
    public string CaptureTimeZone { get; set; } = string.Empty;

    /// <summary>The authenticated person who recorded it.</summary>
    public UserId? RecordedByUserId { get; set; }

    /// <summary>The version of the client.</summary>
    public string? AppVersion { get; set; }

    /// <summary>When it was saved.</summary>
    public DateTime RecordedAtUtc { get; set; }

    // The canonical columns of 06 ENT-Punch that the online punch path writes (BLK-F1-006). Null only on the provisional rows; the columns of the app,
    // the kiosk, the offline capture, the concrete methods and the corrections come with their blocks (BLK-F1-007, 010 to 013, 019).

    /// <summary><c>J-XXXXX-XXXXX</c> from the id (06 ENT-Punch, <c>Domain.Folio</c>): how a person finds it (RF-MAR-012).</summary>
    public string? Folio { get; set; }

    /// <summary>The device clock minus the trusted time, in whole seconds (RN-001); null without a device clock.</summary>
    public int? ClockSkewSeconds { get; set; }

    /// <summary>The receipt minus the trusted time, in whole seconds: always 0 online, where the trusted time is the receipt (RN-007).</summary>
    public int? SyncDelaySeconds { get; set; }

    /// <summary>Whether the zone of capture was inferred instead of declared (<c>TzInferred</c>, RN-001).</summary>
    public bool? IsCaptureTimeZoneInferred { get; set; }

    /// <summary>The IANA zone of reference of the day when it was recorded (RN-002, from Scheduling); the workday fixes its own (06 ENT-Punch).</summary>
    public string? ReferenceTimeZone { get; set; }

    /// <summary>The effective work mode of the day when it was recorded (RN-140): <c>OnSite</c>, <c>Remote</c> or <c>Field</c>.</summary>
    public string? WorkMode { get; set; }

    /// <summary>The outcome of the verification rule (RN-141): <c>Pass</c>, <c>Fail</c>, <c>Indeterminate</c> or <c>Pending</c>.</summary>
    public string? VerificationOutcome { get; set; }

    /// <summary>The result of each method, without coordinates (06 ENT-Punch); a JSON array, <c>[]</c> when the rule asks for none.</summary>
    public string? MethodResultsJson { get; set; }

    /// <summary><c>Valid</c> or <c>UnderReview</c> (RN-144); the status in force lives in <c>time.PunchView</c>.</summary>
    public string? InitialStatus { get; set; }

    /// <summary>The risk score of the signals when it was recorded (RN-143).</summary>
    public short? InitialRiskScore { get; set; }

    /// <summary>Whether a <c>High</c> signal asked for a justification (RN-144).</summary>
    public bool? JustificationRequired { get; set; }

    /// <summary>The <c>seq</c> of its <c>PunchRecorded</c> entry in the chain of the worker (06 §5.3).</summary>
    public long? LedgerSeq { get; set; }

    /// <summary>
    /// The SHA-256 of the canonical JSON (JCS) of the envelope (06 ENT-Punch): what a retry of the same <c>ClientPunchId</c> is compared by (RN-023). The web
    /// envelope is not signed, but its canonical form is hashed the same way, so every channel compares the same thing. Null on the provisional rows.
    /// </summary>
    public byte[]? EnvelopeSha256 { get; set; }

    /// <summary>
    /// The commitment of the comment of the envelope (06 ENT-Punch <c>CommentCommitment</c>, RF-MAR-001): the <c>Commitment</c> of its <see cref="PunchNote"/>
    /// of kind <c>PunchComment</c>, which keeps the text and its salt until the retention suppresses them (05 §5.3, ADR-004). It enters the chain as the
    /// <c>commentCommitment</c> of <c>PunchRecorded</c>. Null without a comment.
    /// </summary>
    public byte[]? CommentCommitment { get; set; }

    /// <summary>
    /// The allowed range the address of a web punch matched (06 ENT-Punch <c>AllowedIpRangeId</c>, RF-VER-009 CA1), when its rule asked for the method
    /// <c>WebIp</c> and it passed. It enters the chain as the <c>rangeId</c> of <c>ipCheck</c>. Null otherwise.
    /// </summary>
    public Guid? AllowedIpRangeId { get; set; }

    /// <summary>
    /// The commitment of the address of the client (06 ENT-Punch <c>IpCommitment</c>, 05 §7.6): <c>HMAC-SHA256</c> with the salt of its
    /// <see cref="PunchNetwork"/>, which keeps the address and the salt until the retention deletes them (R-IP). It enters the chain as the
    /// <c>ipCommitment</c> of <c>PunchRecorded</c>. Null when the proxies did not say who called.
    /// </summary>
    public byte[]? IpCommitment { get; set; }

    /// <summary>
    /// The commitment of the reading of the location (06 ENT-Punch <c>LocationCommitment</c>, 05 §5.3): <c>HMAC-SHA256</c> with the salt of its
    /// <see cref="PunchLocation"/>, which keeps the reading encrypted and the salt until the retention deletes them (D34). It enters the chain as the
    /// <c>locationCommitment</c> of <c>PunchRecorded</c>. Null when the rule of the day asked for no location or the client sent none (BLK-F1-010 part 10d-1).
    /// </summary>
    public byte[]? LocationCommitment { get; set; }

    /// <summary>
    /// The municipality the reading of the location falls in (06 ENT-Punch <c>MunicipalityCode</c>, RF-VER-003), by the local base of the Marco
    /// Geoestadístico (05 §7.2): the readable reference ("Culiacán, Sin.") that stays after the coordinates are suppressed. Null without a reading or
    /// outside every municipality.
    /// </summary>
    public string? MunicipalityCode { get; set; }

    /// <summary>
    /// What the geofences of its work site said of the reading (06 ENT-Punch <c>GeofenceResult</c>, RN-142): <c>Inside</c>, <c>Outside</c> or
    /// <c>Indeterminate</c>, when its rule asked for the method <c>Geofence</c> (BLK-F1-010 part 10d-2). It enters the chain as the <c>result</c> of
    /// <c>geofence</c>. Null when the rule did not ask for it.
    /// </summary>
    public string? GeofenceResult { get; set; }

    /// <summary>
    /// The distance outside the edge of the geofence evaluated, rounded to 100 m, 0 when <c>Inside</c> (06 ENT-Punch <c>GeofenceDistanceM</c>, D34): what
    /// stays of the location once its coordinates are suppressed, and the <c>distanceM</c> of <c>geofence</c> in the chain. Null without a version.
    /// </summary>
    public int? GeofenceDistanceM { get; set; }

    /// <summary>
    /// The version of the geofence evaluated (06 ENT-Punch <c>GeofenceVersionId</c>, RF-ADM-004 CA2): the <c>geofenceVersion</c> of <c>geofence</c> in the
    /// chain. Null when no reading came or no geofence of the work site was in force.
    /// </summary>
    public Guid? GeofenceVersionId { get; set; }

    /// <summary>
    /// The correction <c>AddPunch</c> that created it (06 ENT-Punch <c>CorrectionId</c>), only on the channel <c>Correction</c> (06
    /// <c>CK_Punch_ChannelSource</c>). It enters the chain as the <c>correctionId</c> of <c>PunchRecorded</c>. The correction names it back in
    /// <c>CreatedPunchId</c>, the one foreign key between them.
    /// </summary>
    public Guid? CorrectionId { get; set; }
}
