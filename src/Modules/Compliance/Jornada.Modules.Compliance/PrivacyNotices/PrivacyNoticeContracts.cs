using Jornada.Modules.Compliance.Agreements;

namespace Jornada.Modules.Compliance.PrivacyNotices;

/// <summary>A new privacy notice of an employer (07: <c>POST /privacy-notices</c>).</summary>
/// <param name="EmployerId">The employer (06 ENT-Employer), the responsible of the data; it has at most one notice.</param>
/// <param name="DataContact">The person or department of the data (PRV-036, art. 29); null to give it later, though no notice is published without it.</param>
/// <param name="FullDraftMarkdown">The draft of the full notice; null for the one the product generates with the six sections of art. 15 (PRV-004).</param>
/// <param name="SimplifiedDraftMarkdown">The draft of the simplified notice; null for the generated one (PRV-005).</param>
internal sealed record CreatePrivacyNoticeDraft(Guid? EmployerId, string? DataContact, string? FullDraftMarkdown, string? SimplifiedDraftMarkdown);

/// <summary>The contact and the drafts of a privacy notice (<c>PUT /privacy-notices/{id}</c>): they replace the ones saved.</summary>
/// <param name="DataContact">The person or department of the data (PRV-036); null removes it.</param>
/// <param name="FullDraftMarkdown">The draft of the next version of the full notice; null when there is nothing to publish.</param>
/// <param name="SimplifiedDraftMarkdown">The draft of the next version of the simplified notice; null when there is nothing to publish.</param>
internal sealed record PrivacyNoticeEdit(string? DataContact, string? FullDraftMarkdown, string? SimplifiedDraftMarkdown);

/// <summary>Which draft is published and how (07: <c>POST /privacy-notices/{id}/publish</c>).</summary>
/// <param name="Kind"><c>Full</c> or <c>Simplified</c>.</param>
/// <param name="IsSubstantial">
/// Whether those who saw an earlier version of that kind must see this one before any capture (PRV-007). Required from the second version of the kind; the
/// first is always substantial, so for it the value is ignored.
/// </param>
internal sealed record PublishPrivacyNoticeDraft(string? Kind, bool? IsSubstantial);

/// <summary>A page of privacy notices (07: <c>GET /privacy-notices</c>).</summary>
/// <param name="Items">The notices of the page, in the order they were created.</param>
/// <param name="NextCursor">The cursor of the next page; null on the last one.</param>
internal sealed record PrivacyNoticePage(IReadOnlyList<PrivacyNoticeSummary> Items, string? NextCursor);

/// <summary>A privacy notice in a list.</summary>
/// <param name="Id">The notice.</param>
/// <param name="EmployerId">Its employer.</param>
/// <param name="HasDataContact">Whether it has the contact of the data, without which nothing is published (PRV-036).</param>
/// <param name="HasFullDraft">Whether it has a draft of the full notice to publish.</param>
/// <param name="HasSimplifiedDraft">Whether it has a draft of the simplified notice to publish.</param>
/// <param name="FullInForce">The version in force of the full notice; null when none was published.</param>
/// <param name="SimplifiedInForce">The version in force of the simplified notice; null when none was published.</param>
internal sealed record PrivacyNoticeSummary(
    Guid Id,
    Guid EmployerId,
    bool HasDataContact,
    bool HasFullDraft,
    bool HasSimplifiedDraft,
    PrivacyNoticeVersionSummary? FullInForce,
    PrivacyNoticeVersionSummary? SimplifiedInForce);

/// <summary>A privacy notice with its contact, its drafts and its versions (<c>GET /privacy-notices/{id}</c>).</summary>
/// <param name="Id">The notice.</param>
/// <param name="EmployerId">Its employer.</param>
/// <param name="DataContact">The person or department of the data (PRV-036); null when it was not given.</param>
/// <param name="FullDraftMarkdown">The draft of the full notice, canonical (LF, NFC); null when there is none.</param>
/// <param name="FullDraftSha256">SHA-256 of that draft, in lowercase hexadecimal; null when there is none.</param>
/// <param name="FullDraftSections">The six sections of art. 15 (PRV-004), in order, and whether the draft of the full notice has each one with a body.</param>
/// <param name="SimplifiedDraftMarkdown">The draft of the simplified notice, canonical; null when there is none.</param>
/// <param name="SimplifiedDraftSha256">SHA-256 of that draft, in lowercase hexadecimal; null when there is none.</param>
/// <param name="Variables">The variables a notice may insert, and whether publishing can resolve each one today.</param>
/// <param name="Versions">The versions published of both kinds, from the newest.</param>
/// <param name="Etag">The <c>ETag</c> of the notice: what <c>If-Match</c> sends back to change it or publish.</param>
internal sealed record PrivacyNoticeView(
    Guid Id,
    Guid EmployerId,
    string? DataContact,
    string? FullDraftMarkdown,
    string? FullDraftSha256,
    IReadOnlyList<DocumentSectionState> FullDraftSections,
    string? SimplifiedDraftMarkdown,
    string? SimplifiedDraftSha256,
    IReadOnlyList<DocumentVariableView> Variables,
    IReadOnlyList<PrivacyNoticeVersionSummary> Versions,
    string Etag);

/// <summary>A published version of a privacy notice, without its text.</summary>
/// <param name="Id">The version.</param>
/// <param name="Kind"><c>Full</c> or <c>Simplified</c>.</param>
/// <param name="VersionNumber">Its number within its kind, from 1.</param>
/// <param name="Status"><c>Published</c> (in force) or <c>Superseded</c>.</param>
/// <param name="IsSubstantial">Whether those who saw an earlier version of its kind must see it.</param>
/// <param name="PublishedAt">When it was published, in RFC 3339 (UTC).</param>
/// <param name="PublishedByUserId">The administrator who published it.</param>
/// <param name="ContentSha256">SHA-256 of its exact text, in lowercase hexadecimal: the evidence of what was shown (PRV-005).</param>
internal sealed record PrivacyNoticeVersionSummary(
    Guid Id, string Kind, int VersionNumber, string Status, bool IsSubstantial, string PublishedAt, Guid PublishedByUserId, string ContentSha256);

/// <summary>A published version of a privacy notice with its exact text (<c>GET /privacy-notices/{id}/versions/{versionId}</c>).</summary>
/// <param name="Id">The version.</param>
/// <param name="PrivacyNoticeId">Its notice.</param>
/// <param name="Kind"><c>Full</c> or <c>Simplified</c>.</param>
/// <param name="VersionNumber">Its number within its kind, from 1.</param>
/// <param name="Status"><c>Published</c> (in force) or <c>Superseded</c>.</param>
/// <param name="IsSubstantial">Whether those who saw an earlier version of its kind must see it.</param>
/// <param name="PublishedAt">When it was published, in RFC 3339 (UTC).</param>
/// <param name="PublishedByUserId">The administrator who published it.</param>
/// <param name="ContentMarkdown">The exact text, with its variables resolved and canonical (LF, NFC).</param>
/// <param name="ContentSha256">SHA-256 of the text, in lowercase hexadecimal.</param>
/// <param name="Sections">The keys of the sections of art. 15 the text has; empty for the simplified notice.</param>
internal sealed record PrivacyNoticeVersionView(
    Guid Id,
    Guid PrivacyNoticeId,
    string Kind,
    int VersionNumber,
    string Status,
    bool IsSubstantial,
    string PublishedAt,
    Guid PublishedByUserId,
    string ContentMarkdown,
    string ContentSha256,
    IReadOnlyList<string> Sections);
