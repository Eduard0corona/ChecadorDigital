using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchAttempt</c> (06 ENT-PunchAttempt): an attempt attributable to a worker that is not recorded as a punch (RN-144, RF-MAR-001 CA3), kept
/// as evidence and never discarded (D18). Append-only (06 §5.1) and chained as <c>PunchAttemptRecorded</c> (06 §5.3). Idempotent like a punch: its
/// <c>ClientPunchId</c> is unique per tenant, and a repeated key is compared by worker, device and <see cref="EnvelopeSha256"/> (RN-023). The device and
/// kiosk columns of 06 come with the app (BLK-F1-011) and the kiosk.
/// </summary>
internal sealed class PunchAttempt : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker it is attributed to.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>UUIDv7 of the client; the key of idempotency, unique per tenant (RN-023).</summary>
    public Guid ClientPunchId { get; set; }

    /// <summary><c>ClockIn</c>, <c>ClockOut</c>, <c>BreakStart</c>, <c>BreakEnd</c>.</summary>
    public string PunchType { get; set; } = string.Empty;

    /// <summary>The channel it came through; <c>Web</c> until the app and the kiosk.</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>The trusted time of the attempt (RN-007): online, the receipt by the server.</summary>
    public DateTime TrustedOccurredAtUtc { get; set; }

    /// <summary>Why it is not a punch (06: <c>InactiveEmployment</c>, <c>QrSignatureInvalid</c>, <c>DeviceRevokedBeforeCapture</c>, <c>KioskRevokedBeforeCapture</c>, <c>ChannelNotAllowed</c>).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>
    /// The SHA-256 of the canonical JSON (JCS) of its envelope, as in <see cref="Punch.EnvelopeSha256"/>: a retry of the same envelope answers the attempt,
    /// and the same key with another content is a <c>ClientPunchIdConflict</c> (RN-023). Every attempt comes from an envelope, the web one included, so it
    /// is required (06: <c>b32?</c>).
    /// </summary>
    public byte[] EnvelopeSha256 { get; set; } = [];

    /// <summary>The <c>seq</c> of its <c>PunchAttemptRecorded</c> entry in the chain of the worker (06 §5.3).</summary>
    public long LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the authenticated person who sent it; null for a kiosk or the system.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c>, <c>System</c>, <c>Kiosk</c> or <c>Support</c>.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the person the actor acted for, under a delegation; null otherwise.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
