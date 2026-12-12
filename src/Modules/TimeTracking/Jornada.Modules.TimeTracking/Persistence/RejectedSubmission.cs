using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.RejectedSubmission</c> (06 ENT-RejectedSubmission): a submission that is neither a punch nor an attempt, kept as a log of security and
/// never chained (05 §7.1 step 1). Online, the web gives one: a <c>clientPunchId</c> already used by another worker, device or content
/// (<c>ClientPunchIdConflict</c>, RN-023 b, TST-094), and the row holds nothing of the original. Append-only, deleted by retention after a year (R-IP).
/// The reasons of the signed channel (<c>SignatureInvalid</c>, <c>UnknownDevice</c>…) and the columns <c>ClaimedDeviceId</c> and <c>SourceIpHash</c> come
/// with the app (BLK-F1-013).
/// </summary>
internal sealed class RejectedSubmission : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>When the server received it, by its trusted clock.</summary>
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>Why it was rejected (06: <c>SignatureInvalid</c>, <c>UnknownDevice</c>, <c>MalformedEnvelope</c>, <c>EmployeeDeviceMismatch</c>, <c>KioskTokenInvalid</c>, <c>ClientPunchIdConflict</c>).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>The worker the submission claims to be of: on the web, the employee record of the authenticated person; never the one of the original.</summary>
    public EmployeeId? ClaimedEmployeeId { get; set; }

    /// <summary>The key of idempotency it carried.</summary>
    public Guid? ClientPunchId { get; set; }

    /// <summary>The SHA-256 of the canonical JSON (JCS) of the envelope it carried, as in <see cref="Punch.EnvelopeSha256"/>.</summary>
    public byte[]? EnvelopeSha256 { get; set; }
}
