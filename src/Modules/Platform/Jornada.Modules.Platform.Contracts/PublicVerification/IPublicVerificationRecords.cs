using NodaTime;

namespace Jornada.Modules.Platform.Contracts.PublicVerification;

/// <summary>
/// The reads of the public registry of verification (06 ENT-PublicVerificationRecord, <c>plat.PublicVerificationRecord</c>; BLK-F1-031 part 31d), for the
/// page and the endpoints of <c>/verify</c> (07; part 31e): by the code a document prints, by its folio and by the SHA-256 of its manifest. The table has
/// no tenant (06 §4.2), so a read runs without one and answers across tenants: what it gives carries neither the tenant nor anything personal.
/// </summary>
public interface IPublicVerificationRecords
{
    /// <summary>The record of a code, or null when the registry has none. A text out of the form of a code (<see cref="PublicVerifications.IsCode"/>) is null without a read.</summary>
    /// <param name="code">The code, as <see cref="PublicVerifications.IsCode"/> takes it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<PublicVerificationEntry?> FindByCodeAsync(string code, CancellationToken cancellationToken);

    /// <summary>The record of a folio (06 <c>ExportJobId</c>), or null when the registry has none for it, or more than one.</summary>
    /// <param name="folio">The folio of the manifest.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<PublicVerificationEntry?> FindByFolioAsync(Guid folio, CancellationToken cancellationToken);

    /// <summary>The record of the SHA-256 of a manifest, or null when the registry has none. A hash of other than 32 bytes is null without a read.</summary>
    /// <param name="manifestSha256">The SHA-256 of the <c>manifest.json</c>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<PublicVerificationEntry?> FindByManifestAsync(ReadOnlyMemory<byte> manifestSha256, CancellationToken cancellationToken);
}

/// <summary>
/// A record of the public registry of verification, as a third party may read it (RF-AUT-004 CA1: "Auténtico — generado el 03-feb-2027 por Empresa X"):
/// without its tenant.
/// </summary>
/// <param name="Code">The code of verification.</param>
/// <param name="Folio">The folio of the manifest (06 <c>ExportJobId</c>).</param>
/// <param name="Kind">The kind of document.</param>
/// <param name="ManifestSha256">The SHA-256 of its <c>manifest.json</c>.</param>
/// <param name="EmployerLegalName">The legal name of a persona moral, or null ("Patrón registrado").</param>
/// <param name="RecordCount">Its rows.</param>
/// <param name="GeneratedAt">When it was generated, to the millisecond.</param>
/// <param name="ExpiresAt">Until when it vouches for the document, or null while the source lives (06 <c>ExpiresAtUtc</c>).</param>
/// <param name="RevokedAt">When it was revoked, or null (06 <c>RevokedAtUtc</c>).</param>
public sealed record PublicVerificationEntry(
    string Code,
    Guid Folio,
    PublicVerificationKind Kind,
    ReadOnlyMemory<byte> ManifestSha256,
    string? EmployerLegalName,
    int RecordCount,
    Instant GeneratedAt,
    Instant? ExpiresAt,
    Instant? RevokedAt)
{
    /// <summary>Whether it vouches for its document at <paramref name="now"/>: not revoked, and not expired (question 22 of the note of BLK-F1-031).</summary>
    /// <param name="now">The instant of the verification.</param>
    public bool IsInForceAt(Instant now) => RevokedAt is null && (ExpiresAt is not { } expires || now < expires);
}
