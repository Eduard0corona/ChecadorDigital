using NodaTime;

namespace Jornada.Modules.Platform.Contracts.PublicVerification;

/// <summary>
/// The kind of document a public verification record vouches for (06 ENT-PublicVerificationRecord <c>Kind</c>); each name is the value of the column and
/// of the command. Only <see cref="AuthorityExport"/> is registered (BLK-F1-031 part 31d): the others are the values 06 already declares, for the blocks
/// that generate those documents.
/// </summary>
public enum PublicVerificationKind
{
    /// <summary>The evidence package of an export for the labour authority (06 ENT-ExportJob <c>Kind</c> <c>Authority</c>, RF-AUT-004).</summary>
    AuthorityExport,

    /// <summary>The certificate of their record a worker asks for (RF-MAR-014). Not registered yet.</summary>
    EmployeeCertificate,

    /// <summary>A statement of vacations. Not registered yet.</summary>
    VacationStatement,

    /// <summary>An export for the payroll (RF-INT-002). Not registered yet.</summary>
    PayrollExport,
}

/// <summary>
/// The command with which the module that generated a signed document registers it in the public registry of verification of the platform
/// (06 ENT-PublicVerificationRecord; 07 §5.2: Reporting writes it in the same transaction that completes the export, because Platform does not consume
/// Reporting, 05 §3.4; BLK-F1-031 part 31d). It travels through the outbox, at least once, in the tenant of the document, which its envelope carries and
/// its body does not repeat: Platform keeps one record per code however many times it arrives.
/// </summary>
/// <remarks>
/// Nothing personal (PRV-002): the code, the folio, the kind, the SHA-256 of the manifest, the count of rows and the instant; the legal name only of an
/// employer that is a persona moral (<see cref="PublicVerifications.EmployerLegalName"/>), never the name of a persona física, which is personal data.
/// </remarks>
/// <param name="Code">The code of verification the document prints (<see cref="PublicVerifications.IsCode"/>): the key of the record.</param>
/// <param name="ExportJobId">The export that generated it: the folio of its manifest.</param>
/// <param name="Kind">The kind of document.</param>
/// <param name="ManifestSha256">The SHA-256 of its <c>manifest.json</c> (32 bytes).</param>
/// <param name="EmployerLegalName">The legal name of a persona moral, or null (a persona física: "Patrón registrado").</param>
/// <param name="RecordCount">Its rows: those of the files of <c>datos/</c> (06 ENT-ExportJob <c>RowCount</c>).</param>
/// <param name="GeneratedAt">When it was generated: the <c>generatedAt</c> of its manifest.</param>
public sealed record RegisterPublicVerificationV1(
    string Code,
    Guid ExportJobId,
    PublicVerificationKind Kind,
    ReadOnlyMemory<byte> ManifestSha256,
    string? EmployerLegalName,
    int RecordCount,
    Instant GeneratedAt);
