namespace Jornada.Modules.Compliance.Dpa;

/// <summary>
/// The data processing agreement in force and whether the tenant accepted it (07: <c>GET /dpa</c>).
/// </summary>
/// <param name="Version">The version in force.</param>
/// <param name="ContentMarkdown">Its exact text, in canonical form (LF, NFC): the one whose hash is accepted.</param>
/// <param name="ContentSha256">SHA-256 of the text, in lowercase hexadecimal: what <c>POST /dpa/accept</c> sends back.</param>
/// <param name="Acceptance">The acceptance of this version by the tenant; null while nobody accepted it.</param>
internal sealed record DpaView(string Version, string ContentMarkdown, string ContentSha256, DpaAcceptanceView? Acceptance);

/// <summary>An acceptance of a version of the agreement by the tenant (06 ENT-DpaAcceptance).</summary>
/// <param name="Id">The acceptance.</param>
/// <param name="Version">The version accepted.</param>
/// <param name="ContentSha256">SHA-256 of the text accepted, in lowercase hexadecimal.</param>
/// <param name="AcceptedAt">When, in RFC 3339 (UTC).</param>
/// <param name="AcceptedByUserId">The administrator who accepted.</param>
/// <param name="SignatoryName">The name the administrator signed with.</param>
/// <param name="SignatoryRole">The role the administrator signed with.</param>
internal sealed record DpaAcceptanceView(
    Guid Id, string Version, string ContentSha256, string AcceptedAt, Guid AcceptedByUserId, string SignatoryName, string SignatoryRole);

/// <summary>What the administrator accepts (07: <c>POST /dpa/accept</c>).</summary>
/// <param name="Version">The version read, which must be the one in force.</param>
/// <param name="ContentSha256">The hash of the text read (<see cref="DpaView.ContentSha256"/>), which must be that of the version in force.</param>
/// <param name="SignatoryName">The name of the administrator who signs, as the contract will show it.</param>
/// <param name="SignatoryRole">Their role in the employer (for example, "Representante legal").</param>
internal sealed record AcceptDpaDraft(string? Version, string? ContentSha256, string? SignatoryName, string? SignatoryRole);
