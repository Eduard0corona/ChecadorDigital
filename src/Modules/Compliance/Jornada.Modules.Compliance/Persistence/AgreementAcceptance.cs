using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.AgreementAcceptance</c> (06 ENT-AgreementAcceptance, RN-189, D15): a person accepted or declined a version of the agreement, by
/// themselves or registered by HR, with the evidence of RN-161 (who, the trusted time, device, address and the hash of the document). Append-only (06 §5.1)
/// and chained as <c>AgreementAccepted</c> (the decline too, with <c>body.action</c>) in the chain of the worker.
/// </summary>
internal sealed class AgreementAcceptance : ITenantOwned
{
    /// <summary>UUIDv7 of the server; also the <c>source</c> of its entry in the chain.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The person.</summary>
    public EmployeeId EmployeeId { get; set; }

    public Guid AgreementVersionId { get; set; }

    /// <summary><see cref="Domain.Agreements.AgreementAction"/>.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary><see cref="Domain.Agreements.AgreementChannel"/>.</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>The hash of the version, as the person saw it (<see cref="TimeRecordingAgreementVersion.ContentSha256"/>).</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The device of the app; null on the web and for what HR registers.</summary>
    public Guid? DeviceId { get; set; }

    /// <summary>The commitment of the address of the actor (ADR-004); null when the trusted proxies did not say who called.</summary>
    public byte[]? IpCommitment { get; set; }

    /// <summary>When the actor authenticated again, when the policy asked for it (RN-161).</summary>
    public DateTime? ReauthAtUtc { get; set; }

    /// <summary>The scanned paper (BLK-F2-010); until the attachments exist, the paper is described by <see cref="ExternalReference"/>.</summary>
    public Guid? EvidenceAttachmentId { get; set; }

    /// <summary>The clause of the CCT or the regulation, or the description of the paper signed; only for what HR registers.</summary>
    public string? ExternalReference { get; set; }

    /// <summary>The <c>seq</c> of its entry in the chain of the worker.</summary>
    public long LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the person who acted, the worker or HR.</summary>
    public UserId? ActorUserId { get; set; }

    public string ActorKind { get; set; } = string.Empty;

    public UserId? OnBehalfOfUserId { get; set; }
}

/// <summary>
/// A row of <c>compl.EmployeeAgreementStatus</c> (06 ENT-EmployeeAgreementStatus, RN-168): the standing of a person before the agreement of one employer
/// (<see cref="Domain.Agreements.AgreementStandings.Of"/>). A projection, rebuilt from <see cref="AgreementAcceptance"/> and the published versions.
/// </summary>
internal sealed class EmployeeAgreementProjection : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    public Guid EmployerId { get; set; }

    /// <summary><see cref="Domain.Agreements.EmployeeAgreementStatus"/>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The last version the person accepted; their records are tied to it (03 S-22).</summary>
    public Guid? AcceptedVersionId { get; set; }

    /// <summary>The version they are asked to accept.</summary>
    public Guid? PendingVersionId { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
