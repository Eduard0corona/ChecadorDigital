using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchCorrectionEvent</c> (06 ENT-PunchCorrectionEvent, RN-187): one step in the life of a correction with the evidence of who acted
/// (RN-161: user, trusted time, device, address and the hash of what they saw). Append-only (06 §5.1) and chained as <c>CorrectionProposed</c>,
/// <c>CorrectionResponded</c> or <c>CorrectionResolved</c> (06 §5.3) in the chain of the worker.
/// </summary>
internal sealed class PunchCorrectionEvent : ITenantOwned
{
    /// <summary>UUIDv7 of the server; also the <c>source</c> of its entry in the chain.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The correction.</summary>
    public Guid CorrectionId { get; set; }

    /// <summary>The worker whose record the correction corrects.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The step (<see cref="Domain.Corrections.CorrectionEventType"/>).</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>The status before it; null for the first step.</summary>
    public string? FromStatus { get; set; }

    /// <summary>The status after it.</summary>
    public string ToStatus { get; set; } = string.Empty;

    /// <summary>The part the actor played (<see cref="Domain.Corrections.CorrectionActors"/>): <c>Proposer</c>, <c>AffectedEmployee</c>, <c>Approver</c>, <c>Hr</c> or <c>System</c>.</summary>
    public string ActorRole { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the content the actor saw (RN-161).</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The device the actor used, when the channel has one; null on the web.</summary>
    public Guid? DeviceId { get; set; }

    /// <summary>The commitment of the address of the actor (05 §5.3); null when the trusted proxies did not say who called.</summary>
    public byte[]? IpCommitment { get; set; }

    /// <summary>When the actor authenticated again, when the policy asked for it (<c>reauth_on_accept</c>, RN-161).</summary>
    public DateTime? ReauthAtUtc { get; set; }

    /// <summary>Its note: the comment of a rejection, the justification of a resolution (<see cref="PunchNote"/>).</summary>
    public Guid? NoteId { get; set; }

    /// <summary>The evidence of a resolution by the employer (RN-164) as an attachment (BLK-F2-010); a resolution carries it or <see cref="EvidenceNoteId"/>.</summary>
    public Guid? EvidenceAttachmentId { get; set; }

    /// <summary>
    /// The evidence of a resolution by the employer described in words (<see cref="PunchNoteKinds.ResolutionEvidence"/>; BLK-F1-019 part 19g): until the
    /// attachments exist, a resolution carries it.
    /// </summary>
    public Guid? EvidenceNoteId { get; set; }

    /// <summary>The <c>seq</c> of its entry in the chain of the worker.</summary>
    public long LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the authenticated person who acted; null when the system did.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c> or <c>System</c>.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the person the actor acted for, under a delegation; null otherwise.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
