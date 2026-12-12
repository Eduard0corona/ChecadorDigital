using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.PrivacyNotice</c> (06 ENT-PrivacyNotice, RF-ADM-014, PRV-004): the privacy notice of one employer, with the contact of its data
/// (PRV-036) and the drafts of its two kinds. Mutable; its published versions are <see cref="PrivacyNoticeVersion"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> the contact of the data (PRV-036: the person or department of art. 29) is kept with the notice of each employer, the responsible of the
/// data; 06 does not model it.
/// </para>
/// <para><c>SUPUESTO:</c> as with the agreement, the drafts live here and a version is born published (<see cref="TimeRecordingAgreement"/>).</para>
/// </remarks>
internal sealed class PrivacyNotice : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The employer (<c>org.Employer</c>); one notice per employer.</summary>
    public Guid EmployerId { get; set; }

    /// <summary>The person or department of the data, as the notices and the app show it (PRV-036); without it no notice is published.</summary>
    public string? DataContact { get; set; }

    /// <summary>The draft of the full notice (PRV-004), with the variables of <see cref="Domain.Documents.DocumentTemplate.PrivacyNoticeVariables"/>.</summary>
    public string? FullDraftMarkdown { get; set; }

    /// <summary>The draft of the simplified notice (PRV-005).</summary>
    public string? SimplifiedDraftMarkdown { get; set; }

    /// <summary>The block <c>[C]</c> of 06 §1.4.</summary>
    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>compl.PrivacyNoticeVersion</c> (06 ENT-PrivacyNotice): a published version of the full or the simplified notice, with the exact text and its
/// hash. Content-immutable, like <see cref="TimeRecordingAgreementVersion"/>; each kind has its own numbers and at most one version in force.
/// </summary>
internal sealed class PrivacyNoticeVersion : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public Guid PrivacyNoticeId { get; set; }

    /// <summary><see cref="Domain.Privacy.PrivacyNoticeKind"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>From 1 within its notice and kind, increasing.</summary>
    public int VersionNumber { get; set; }

    /// <summary><see cref="Domain.Documents.DocumentVersionStatus"/> but <c>Draft</c>.</summary>
    public string Status { get; set; } = string.Empty;

    public string ContentMarkdown { get; set; } = string.Empty;

    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The keys of the sections of PRV-004 the text has, as a JSON array; all six for the full notice.</summary>
    public string SectionsChecklistJson { get; set; } = string.Empty;

    /// <summary>Whether those who saw an earlier version must see this one before any capture (PRV-007); the first version always is.</summary>
    public bool IsSubstantial { get; set; }

    public DateTime PublishedAtUtc { get; set; }

    public UserId PublishedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
