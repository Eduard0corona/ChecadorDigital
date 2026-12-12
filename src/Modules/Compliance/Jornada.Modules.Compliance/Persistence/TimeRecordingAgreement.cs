using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.TimeRecordingAgreement</c> (06 ENT-TimeRecordingAgreement, RF-ADM-013): the agreement of the electronic record of one employer, and its
/// draft. Mutable; its published versions are <see cref="TimeRecordingAgreementVersion"/>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> the draft lives here, not as a version: a version is born published, so every row of <c>compl.TimeRecordingAgreementVersion</c> is the
/// evidence of a document someone could accept and none of its content can change (06 §5.1). 06 keeps the draft as a version in <c>Draft</c>; the
/// protection of a content-immutable table does not tell a draft from a published row.
/// </remarks>
internal sealed class TimeRecordingAgreement : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The employer (<c>org.Employer</c>); one agreement per employer.</summary>
    public Guid EmployerId { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>The text being written, in Markdown with the variables of <see cref="Domain.Documents.DocumentTemplate.AgreementVariables"/>; null when none.</summary>
    public string? DraftMarkdown { get; set; }

    /// <summary>The block <c>[C]</c> of 06 §1.4.</summary>
    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>compl.TimeRecordingAgreementVersion</c> (06 ENT-TimeRecordingAgreementVersion, RN-189): a published version of the agreement, with the exact
/// text and its hash (the evidence of the document accepted, RN-161). Content-immutable: only <see cref="Status"/> changes, when a later version supersedes
/// it or the administrator retires it.
/// </summary>
internal sealed class TimeRecordingAgreementVersion : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public Guid AgreementId { get; set; }

    /// <summary>From 1 within its agreement, increasing.</summary>
    public int VersionNumber { get; set; }

    /// <summary><see cref="Domain.Documents.DocumentVersionStatus"/> but <c>Draft</c>; at most one <c>Published</c> per agreement.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The text published, with its variables resolved and canonical (LF, NFC, no BOM).</summary>
    public string ContentMarkdown { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the UTF-8 bytes of <see cref="ContentMarkdown"/> (<see cref="Domain.Documents.DocumentTemplate.Sha256"/>).</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The keys of the sections of NRM-015 the text has, as a JSON array; all of them, since without one it is not published.</summary>
    public string SectionsChecklistJson { get; set; } = string.Empty;

    /// <summary>Whether those who accepted an earlier version must accept this one (PRV-007); the first version always is.</summary>
    public bool IsSubstantial { get; set; }

    public DateTime PublishedAtUtc { get; set; }

    public UserId PublishedByUserId { get; set; }

    /// <summary>The concurrency token of the change of status (06 §1.4).</summary>
    public byte[] RowVersion { get; set; } = [];
}
