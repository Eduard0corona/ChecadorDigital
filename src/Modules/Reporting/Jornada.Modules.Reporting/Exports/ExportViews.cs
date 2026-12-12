namespace Jornada.Modules.Reporting.Exports;

/// <summary>A page of the exports the caller sees (07 <c>GET /exports</c>), the newest request first.</summary>
/// <param name="Items">The exports of the page.</param>
/// <param name="NextCursor">The cursor of the next page (older requests); null on the last one.</param>
internal sealed record ExportPage(IReadOnlyList<ExportSummary> Items, string? NextCursor);

/// <summary>Who requested an export (UX-113: "solicitado por").</summary>
/// <param name="UserId">The person.</param>
/// <param name="DisplayName">Their name in the tenant; null when they no longer belong to it.</param>
internal sealed record ExportRequester(Guid UserId, string? DisplayName);

/// <summary>An export in a list (UX-113): what it is, who asked for it and when, how it is going and until when its files live.</summary>
/// <param name="ExportId">The export.</param>
/// <param name="Kind"><c>Authority</c>, <c>Payroll</c>, <c>Report</c>, <c>EmployeeCertificate</c>, <c>ArcoAccess</c> or <c>TenantOffboarding</c>.</param>
/// <param name="ReportCode">The report <c>REP-###</c> of a <c>Report</c>; null otherwise.</param>
/// <param name="Status"><c>Queued</c>, <c>Running</c>, <c>Completed</c>, <c>Failed</c>, <c>Cancelled</c> or <c>Expired</c>.</param>
/// <param name="ReasonCode">Why it was asked for (an authority export always has one); null for the others.</param>
/// <param name="From">The first day of its period (<c>yyyy-MM-dd</c>); null when its kind has no period.</param>
/// <param name="To">The last day of its period; null when its kind has no period.</param>
/// <param name="RequestedAt">When it was requested, in RFC 3339 (UTC).</param>
/// <param name="RequestedBy">Who requested it.</param>
/// <param name="ExpiresAt">When its files expire (D39: 7 days after they are written; while it waits, 7 days after the request), in RFC 3339 (UTC).</param>
/// <param name="FilesAvailable">Whether its files can be downloaded now: it completed and they have not expired.</param>
/// <param name="VerificationCode">The code of its public verification (RF-AUT-004); null until it has one.</param>
/// <param name="ManifestSha256">SHA-256 of its signed manifest, in lowercase hexadecimal; null until it has one.</param>
/// <param name="RowCount">How many rows its files have; null until it completes.</param>
/// <param name="ErrorCode">Why it failed, a code without personal data; null unless it failed.</param>
internal sealed record ExportSummary(
    Guid ExportId,
    string Kind,
    string? ReportCode,
    string Status,
    string? ReasonCode,
    string? From,
    string? To,
    string RequestedAt,
    ExportRequester RequestedBy,
    string ExpiresAt,
    bool FilesAvailable,
    string? VerificationCode,
    string? ManifestSha256,
    int? RowCount,
    string? ErrorCode);

/// <summary>What an authority export covers, as it was requested (RF-AUT-001): identifiers and dates, nothing personal.</summary>
/// <param name="EmployerId">The employer.</param>
/// <param name="WorkSiteIds">The work sites named; empty for all of the employer.</param>
/// <param name="EmployeeIds">The workers named; empty for all of those assigned in the period.</param>
/// <param name="IncludeSensitive">Whether the exact coordinates and the photos go in (PRV-035).</param>
/// <param name="TemplateId">The version of the template it is generated with (RN-242).</param>
/// <param name="Reference">The number of the file of the lawsuit or of the order of inspection (RF-AUT-005 CA1).</param>
internal sealed record AuthorityExportScope(
    Guid EmployerId,
    IReadOnlyList<Guid> WorkSiteIds,
    IReadOnlyList<Guid> EmployeeIds,
    ExportSensitiveChoice IncludeSensitive,
    Guid? TemplateId,
    string? Reference);

/// <summary>A file of an export, with its hash (04: "Los archivos exportados guardan su SHA-256").</summary>
/// <param name="FileId">The file within its export: its name, unique there (06 <c>rep.ExportFile</c>: PK <c>(TenantId, ExportJobId, FileName)</c>).</param>
/// <param name="Name">Its name, with its extension.</param>
/// <param name="Sha256">Its SHA-256, in lowercase hexadecimal.</param>
/// <param name="SizeBytes">Its size.</param>
/// <param name="ContentType">Its media type.</param>
internal sealed record ExportFileView(string FileId, string Name, string Sha256, long SizeBytes, string ContentType);

/// <summary>The cut an export was generated from (05 §11.4: the <c>seq</c> of each chain when the generation started).</summary>
/// <param name="Basis">How it was taken (<c>ChainHeadSeq</c>).</param>
/// <param name="TakenAt">When it was taken, in RFC 3339 (UTC).</param>
internal sealed record ExportCutoff(string Basis, string TakenAt);

/// <summary>
/// An export with its files (07 <c>GET /exports/{exportId}</c>): its summary, what it covers, its cut, its manifest and the files with their hashes. The
/// download links are issued apart, each for at most 24 h (D39, part 29i).
/// </summary>
/// <param name="Summary">What the list shows of it.</param>
/// <param name="Authority">What an authority export covers; null for the other kinds.</param>
/// <param name="StartedAt">When a worker last took it from the queue, in RFC 3339 (UTC); null while it waits or when it was cancelled there.</param>
/// <param name="CompletedAt">When its files were written, in RFC 3339 (UTC); null until it completes.</param>
/// <param name="Cutoff">The cut it was generated from; null until the generation takes it.</param>
/// <param name="ManifestKid">The key that signed its manifest; null until it has one.</param>
/// <param name="Files">Its files by name; empty until it completes.</param>
internal sealed record ExportView(
    ExportSummary Summary,
    AuthorityExportScope? Authority,
    string? StartedAt,
    string? CompletedAt,
    ExportCutoff? Cutoff,
    string? ManifestKid,
    IReadOnlyList<ExportFileView> Files);
