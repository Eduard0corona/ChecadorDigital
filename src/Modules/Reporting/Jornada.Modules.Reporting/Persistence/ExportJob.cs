using Jornada.SharedKernel;

namespace Jornada.Modules.Reporting.Persistence;

/// <summary>
/// A row of <c>rep.ExportJob</c> (06 ENT-ExportJob, 05 §11.4): an asynchronous export, from its request to its files, and its log afterwards (R-AUD):
/// the row stays when the files expire. Content-immutable (db/security): who asked for it, what and why never change; only its status and what the
/// generation writes (its cut, its files' count and expiry, its error) do (<see cref="Domain.Exports.ExportJobs"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-029 part 29d): content-immutable, not the projection 06 §5.1 says for <c>rep.*</c>: an export is not rebuilt from anything,
/// and its request (who, what, why and with what justification, PRV-035) is the log of the export.
/// </para>
/// <para>
/// <c>SUPUESTO</c>: <see cref="CutoffJson"/> (not null in 06) is <c>{}</c> while the export waits in the queue: the cut is taken when the generation
/// starts (05 §11.4: "con corte en el <c>seq</c> de cada cadena al iniciar").
/// </para>
/// </remarks>
internal sealed class ExportJob : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary><see cref="Domain.Exports.ExportKind"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The report <c>REP-###</c> of 04 when <see cref="Kind"/> is <c>Report</c>; null otherwise.</summary>
    public string? ReportCode { get; set; }

    /// <summary><see cref="Domain.Exports.ExportJobStatus"/>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>What was asked for (period, employer, work sites, workers), as a JSON object; part 29e writes its shape.</summary>
    public string FiltersJson { get; set; } = string.Empty;

    /// <summary>The version of the authority template (<c>plat.AuthorityExportTemplate</c>), always in an authority export (RN-242).</summary>
    public Guid? TemplateId { get; set; }

    /// <summary>The payroll layout (BLK-F3-002).</summary>
    public Guid? LayoutId { get; set; }

    /// <summary><see cref="Domain.Exports.ExportReasonCode"/>; required in an authority export (RF-AUT-005 CA1).</summary>
    public string? ReasonCode { get; set; }

    /// <summary>The reference (number of the file of the lawsuit or of the order of inspection); required in an authority export.</summary>
    public string? Reference { get; set; }

    /// <summary>Whether something minimised by default goes in (PRV-035, RF-AUT-002 CA2): the exact coordinates or the photos.</summary>
    public bool IncludeSensitive { get; set; }

    /// <summary>Why it goes in; present exactly when <see cref="IncludeSensitive"/> is.</summary>
    public string? SensitiveJustification { get; set; }

    public UserId RequestedByUserId { get; set; }

    public DateTime RequestedAtUtc { get; set; }

    /// <summary>When a worker last took it from the queue; null while it waits and when it was cancelled there.</summary>
    public DateTime? StartedAtUtc { get; set; }

    /// <summary>When its files were written; only completed and expired exports have it.</summary>
    public DateTime? CompletedAtUtc { get; set; }

    /// <summary>When its files expire (7 days, D39): the request plus 7 days while it waits, the completion plus 7 days once written.</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>The cut: the <c>seq</c> of each chain when the generation started, as a JSON object; <c>{}</c> before (part 29g writes its shape).</summary>
    public string CutoffJson { get; set; } = "{}";

    /// <summary>The SHA-256 of the signed manifest of the package (BLK-F1-030).</summary>
    public byte[]? ManifestSha256 { get; set; }

    /// <summary>The key that signed that manifest (BLK-F1-030).</summary>
    public string? ManifestKid { get; set; }

    /// <summary>The code of the public verification (RF-AUT-004, BLK-F1-031).</summary>
    public string? VerificationCode { get; set; }

    /// <summary>How many rows its files have; only completed and expired exports have it.</summary>
    public int? RowCount { get; set; }

    /// <summary>Why it failed, a code without personal data; present exactly when it failed.</summary>
    public string? ErrorCode { get; set; }

    /// <summary>The block <c>[C]</c> of 06 §1.4.</summary>
    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>rep.ExportFile</c> (06 ENT-ExportFile): a file an export wrote, with its hash (04: "Los archivos exportados guardan su SHA-256").
/// Append-only (db/security): the generation writes all the files of an export with its completion, in one transaction, so a generation taken back
/// (part 29b, <see cref="Domain.Exports.ExportJobs"/>) never finds files of the earlier one. The blob expires after 7 days; the row stays as the log
/// (R-AUD).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-029 part 29d): append-only, not the projection 06 §5.1 says for <c>rep.*</c>, as <see cref="ExportJob"/>. The path of its blob
/// starts with its tenant and its export (05 §4.5 (6), §11.4), which a CHECK constraint keeps.
/// </remarks>
internal sealed class ExportFile : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid ExportJobId { get; set; }

    /// <summary>The name of the file in the export: the evidence package of an authority export, <c>paquete-probatorio-{folio}.zip</c> (BLK-F1-030 part 30d-2).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// Its path in the container <c>exports</c>: <c>{tenantId}/{exportJobId}/</c> and a random UUID, in lower case and without personal data (05 §11.4,
    /// §13.5); the download checks the prefix before it reads (05 §4.5 (6), TST-052).
    /// </summary>
    public string BlobPath { get; set; } = string.Empty;

    public byte[] Sha256 { get; set; } = [];

    public long SizeBytes { get; set; }

    public string ContentType { get; set; } = string.Empty;
}

/// <summary>
/// A row of <c>rep.ExportEmployee</c> (BLK-F1-032 part 32i-1): a worker whose data the file of an export of a report holds, by id only. The download of
/// that file serves it only while the scope of whoever downloads still reaches every one of them today (D54, D63: the manager of before loses access to a
/// worker transferred after the file was generated).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (32i-1): written with the completion of the export, in its transaction; deleted when its files expire (the 7 days of D39, the cleanup of
/// <c>ExpiredExportsJob</c>), so the class is <c>Mutable</c> and not append-only like <see cref="ExportFile"/>: once the file is gone the list has no use,
/// and it names workers. Ids only, never a name (inventory of personal data, operational stores).
/// </remarks>
internal sealed class ExportEmployee : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid ExportJobId { get; set; }

    public Guid EmployeeId { get; set; }
}
