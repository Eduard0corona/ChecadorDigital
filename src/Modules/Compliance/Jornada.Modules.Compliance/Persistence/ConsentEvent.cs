using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.ConsentEvent</c> (06 ENT-ConsentEvent, PRV-005, PRV-006, PRV-008): the privacy notice was shown to a person, or they granted or revoked
/// a consent. Append-only (06 §5.1) and chained as <c>ConsentRecorded</c> in the chain of the worker.
/// </summary>
internal sealed class ConsentEvent : ITenantOwned
{
    /// <summary>UUIDv7 of the server; also the <c>source</c> of its entry in the chain.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    /// <summary><see cref="Domain.Privacy.ConsentPurpose"/>.</summary>
    public string Purpose { get; set; } = string.Empty;

    /// <summary><see cref="Domain.Privacy.ConsentAction"/>.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>The version of the notice shown; always with <c>PrivacyNoticeShown</c>.</summary>
    public Guid? PrivacyNoticeVersionId { get; set; }

    /// <summary>The hash of what the person saw: the version shown, or the text of the consent.</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The device of the app or the kiosk; null on the web.</summary>
    public Guid? DeviceId { get; set; }

    /// <summary>The <c>seq</c> of its entry in the chain of the worker.</summary>
    public long LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4.</summary>
    public DateTime RecordedAtUtc { get; set; }

    public UserId? ActorUserId { get; set; }

    public string ActorKind { get; set; } = string.Empty;

    public UserId? OnBehalfOfUserId { get; set; }
}
