namespace Jornada.Modules.Compliance.PrivacyNotices;

/// <summary>The privacy notice of the person (07: <c>GET /me/privacy-notice</c>; UX-002, PRV-005).</summary>
/// <param name="EmployerId">The employer of their labour relation in force, the responsible of their data.</param>
/// <param name="PrivacyNoticeId">Its privacy notice; null when it has none yet.</param>
/// <param name="DataContact">The person or department of the data, to exercise the rights (PRV-036); null without a notice.</param>
/// <param name="Simplified">The version in force of the simplified notice with its exact text: what is shown before any capture. Null when none was published.</param>
/// <param name="Full">The version in force of the full notice, without its text: <c>GET /me/privacy-notice/versions/{id}/document</c> downloads it. Null when none was published.</param>
/// <param name="MustAcknowledge">Whether the person has to see <paramref name="Simplified"/> before any capture: they never saw one, or a substantial version came after the last one they saw (PRV-007).</param>
/// <param name="LastAcknowledged">The last version of the simplified notice of this employer the person saw; null when none.</param>
internal sealed record MyPrivacyNoticeView(
    Guid EmployerId,
    Guid? PrivacyNoticeId,
    string? DataContact,
    PrivacyNoticeDocument? Simplified,
    PrivacyNoticeVersionSummary? Full,
    bool MustAcknowledge,
    NoticeAcknowledgementView? LastAcknowledged);

/// <summary>A version of a privacy notice with its exact text, as the person reads it.</summary>
/// <param name="Id">The version.</param>
/// <param name="Kind"><c>Full</c> or <c>Simplified</c>.</param>
/// <param name="VersionNumber">Its number within its kind, from 1.</param>
/// <param name="IsSubstantial">Whether those who saw an earlier version of its kind must see it.</param>
/// <param name="PublishedAt">When it was published, in RFC 3339 (UTC).</param>
/// <param name="ContentMarkdown">The exact text, canonical (LF, NFC).</param>
/// <param name="ContentSha256">SHA-256 of the text, in lowercase hexadecimal: what is recorded as seen.</param>
internal sealed record PrivacyNoticeDocument(
    Guid Id, string Kind, int VersionNumber, bool IsSubstantial, string PublishedAt, string ContentMarkdown, string ContentSha256);

/// <summary>The version of the privacy notice the person read (07: <c>POST /me/privacy-notice/acknowledge</c> and <c>POST /me/consents/{purpose}/grant</c>).</summary>
/// <param name="VersionId">The version, as <c>GET /me/privacy-notice</c> gave it.</param>
/// <param name="ContentSha256">SHA-256 of its text, in hexadecimal: what was read, compared with the version.</param>
internal sealed record NoticeReadingDraft(Guid? VersionId, string? ContentSha256);

/// <summary>A version of the simplified notice the person saw (<c>PrivacyNoticeShown</c>).</summary>
/// <param name="Id">The consent event that records it.</param>
/// <param name="VersionId">The version seen.</param>
/// <param name="VersionNumber">Its number.</param>
/// <param name="AcknowledgedAt">When, by the trusted time of the server, in RFC 3339 (UTC).</param>
internal sealed record NoticeAcknowledgementView(Guid Id, Guid VersionId, int VersionNumber, string AcknowledgedAt);

/// <summary>The consents of the person (07: <c>GET /me/consents</c>; RF-ADM-014).</summary>
/// <param name="Items">One per purpose the person can grant or revoke in the MVP: <c>Location</c> and <c>Communications</c>, in that order.</param>
internal sealed record MyConsentsView(IReadOnlyList<MyConsentView> Items);

/// <summary>A consent of the person, separate and revocable.</summary>
/// <param name="Purpose"><c>Location</c> (informative, PRV-006) or <c>Communications</c>.</param>
/// <param name="Granted">Whether it is granted: its last grant or revocation. One never granted is not.</param>
/// <param name="ChangedAt">When it was last granted or revoked, in RFC 3339 (UTC); null when never.</param>
/// <param name="PrivacyNoticeVersionId">The version of the full notice that event refers to; null when never.</param>
internal sealed record MyConsentView(string Purpose, bool Granted, string? ChangedAt, Guid? PrivacyNoticeVersionId);
