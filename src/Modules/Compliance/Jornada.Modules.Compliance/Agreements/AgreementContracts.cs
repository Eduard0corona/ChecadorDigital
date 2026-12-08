namespace Jornada.Modules.Compliance.Agreements;

/// <summary>A new agreement of an employer, with its first draft if there is one already (07: <c>POST /agreements</c>).</summary>
/// <param name="EmployerId">The employer (06 ENT-Employer); it has at most one agreement.</param>
/// <param name="Title">The title the administrator gives it (for example, "Convenio de registro electrónico de jornada").</param>
/// <param name="DraftMarkdown">The text of the first draft, in Markdown with the variables of the agreement; null to write it later.</param>
internal sealed record CreateAgreementDraft(Guid? EmployerId, string? Title, string? DraftMarkdown);

/// <summary>The draft of the next version of an agreement (07: <c>POST /agreements/{id}/versions</c>): it replaces the one saved.</summary>
/// <param name="Title">The title of the agreement.</param>
/// <param name="DraftMarkdown">The text of the draft, in Markdown with the variables of the agreement.</param>
internal sealed record AgreementDraftEdit(string? Title, string? DraftMarkdown);

/// <summary>How the draft is published (07: <c>POST /agreements/{id}/publish</c>).</summary>
/// <param name="IsSubstantial">
/// The answer to "¿Es un cambio sustancial? Todas las personas tendrán que aceptarlo de nuevo." (UX-097, PRV-007). Required from the second version; the first
/// is always substantial, so for it the value is ignored.
/// </param>
internal sealed record PublishAgreementDraft(bool? IsSubstantial);

/// <summary>A page of agreements (07: <c>GET /agreements</c>).</summary>
/// <param name="Items">The agreements of the page, by title.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record AgreementPage(IReadOnlyList<AgreementSummary> Items, string? NextCursor);

/// <summary>An agreement in a list.</summary>
/// <param name="Id">The agreement.</param>
/// <param name="EmployerId">Its employer.</param>
/// <param name="Title">Its title.</param>
/// <param name="HasDraft">Whether it has a draft to publish.</param>
/// <param name="VersionInForce">The version in force; null when none was published or the last one was retired.</param>
internal sealed record AgreementSummary(Guid Id, Guid EmployerId, string Title, bool HasDraft, AgreementVersionSummary? VersionInForce);

/// <summary>An agreement with its draft and its versions (07: <c>GET /agreements/{id}</c>).</summary>
/// <param name="Id">The agreement.</param>
/// <param name="EmployerId">Its employer.</param>
/// <param name="Title">Its title.</param>
/// <param name="DraftMarkdown">The draft saved, canonical (LF, NFC); null when there is none.</param>
/// <param name="DraftSha256">SHA-256 of the draft, in lowercase hexadecimal; null when there is none.</param>
/// <param name="DraftSections">The mandatory sections of NRM-015, in order, and whether the draft has each one with a body (UX-097).</param>
/// <param name="Variables">The variables an agreement may insert, and whether publishing can resolve each one today.</param>
/// <param name="Versions">The versions published, from the newest.</param>
/// <param name="Etag">The <c>ETag</c> of the agreement: what <c>If-Match</c> sends back to save the draft, publish or retire.</param>
internal sealed record AgreementView(
    Guid Id,
    Guid EmployerId,
    string Title,
    string? DraftMarkdown,
    string? DraftSha256,
    IReadOnlyList<DocumentSectionState> DraftSections,
    IReadOnlyList<DocumentVariableView> Variables,
    IReadOnlyList<AgreementVersionSummary> Versions,
    string Etag);

/// <summary>A mandatory section of a document and whether the draft has it.</summary>
/// <param name="Key">The anchor of its heading (<c>## Título {#key}</c>).</param>
/// <param name="Name">Its name in the checklist.</param>
/// <param name="Present">Whether the draft has it with a body.</param>
internal sealed record DocumentSectionState(string Key, string Name, bool Present);

/// <summary>A variable a template may insert (UX-097).</summary>
/// <param name="Key">Its name between braces, <c>{razon_social}</c>.</param>
/// <param name="Description">What it becomes when the version is published.</param>
/// <param name="Available">Whether publishing can resolve it today; a draft that inserts one that is not available cannot be published yet.</param>
internal sealed record DocumentVariableView(string Key, string Description, bool Available);

/// <summary>A published version of an agreement, without its text.</summary>
/// <param name="Id">The version.</param>
/// <param name="VersionNumber">Its number, from 1.</param>
/// <param name="Status"><c>Published</c> (in force), <c>Superseded</c> or <c>Retired</c>.</param>
/// <param name="IsSubstantial">Whether those who accepted an earlier version must accept it.</param>
/// <param name="PublishedAt">When it was published, in RFC 3339 (UTC).</param>
/// <param name="PublishedByUserId">The administrator who published it.</param>
/// <param name="ContentSha256">SHA-256 of its exact text, in lowercase hexadecimal: the evidence of what is accepted (RN-161).</param>
internal sealed record AgreementVersionSummary(
    Guid Id, int VersionNumber, string Status, bool IsSubstantial, string PublishedAt, Guid PublishedByUserId, string ContentSha256);

/// <summary>A published version of an agreement with its exact text (07: <c>GET /agreements/{id}/versions/{versionId}</c>).</summary>
/// <param name="Id">The version.</param>
/// <param name="AgreementId">Its agreement.</param>
/// <param name="VersionNumber">Its number, from 1.</param>
/// <param name="Status"><c>Published</c> (in force), <c>Superseded</c> or <c>Retired</c>.</param>
/// <param name="IsSubstantial">Whether those who accepted an earlier version must accept it.</param>
/// <param name="PublishedAt">When it was published, in RFC 3339 (UTC).</param>
/// <param name="PublishedByUserId">The administrator who published it.</param>
/// <param name="ContentMarkdown">The exact text, with its variables resolved and canonical (LF, NFC).</param>
/// <param name="ContentSha256">SHA-256 of the text, in lowercase hexadecimal.</param>
/// <param name="Sections">The keys of the mandatory sections the text has.</param>
internal sealed record AgreementVersionView(
    Guid Id,
    Guid AgreementId,
    int VersionNumber,
    string Status,
    bool IsSubstantial,
    string PublishedAt,
    Guid PublishedByUserId,
    string ContentMarkdown,
    string ContentSha256,
    IReadOnlyList<string> Sections);

/// <summary>The progress of the acceptance of an agreement among the workers of its employer (07: <c>GET /agreements/{id}/acceptance-progress</c>).</summary>
/// <param name="AgreementId">The agreement.</param>
/// <param name="EmployerId">Its employer.</param>
/// <param name="VersionInForce">The version in force; null when none was published or the last one was retired.</param>
/// <param name="Totals">How many workers within reach are in each standing, whatever the filter of the page.</param>
/// <param name="Items">The workers of the page, by number.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record AgreementProgress(
    Guid AgreementId,
    Guid EmployerId,
    AgreementVersionSummary? VersionInForce,
    AgreementProgressTotals Totals,
    IReadOnlyList<AgreementProgressItem> Items,
    string? NextCursor);

/// <summary>The workers within reach of the caller in each standing (06 ENT-EmployeeAgreementStatus <c>Status</c>).</summary>
/// <param name="Workers">All of them.</param>
/// <param name="WithoutAgreement">Never accepted a version.</param>
/// <param name="Accepted">Accepted a version and have nothing pending.</param>
/// <param name="PendingReacceptance">Accepted an earlier version and a substantial one is pending.</param>
/// <param name="Declined">Declined the version pending.</param>
internal sealed record AgreementProgressTotals(int Workers, int WithoutAgreement, int Accepted, int PendingReacceptance, int Declined);

/// <summary>A worker of the employer and their standing before its agreement (RN-168).</summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="EmployeeNumber">Their number at the employer.</param>
/// <param name="DisplayName">Their name as the structure shows it.</param>
/// <param name="Status"><c>WithoutAgreement</c>, <c>Accepted</c>, <c>PendingReacceptance</c> or <c>Declined</c>.</param>
/// <param name="AcceptedVersionNumber">The number of the last version they accepted; their records are tied to it.</param>
/// <param name="PendingVersionNumber">The number of the version they are asked to accept.</param>
internal sealed record AgreementProgressItem(
    Guid EmployeeId, string EmployeeNumber, string? DisplayName, string Status, int? AcceptedVersionNumber, int? PendingVersionNumber);
