namespace Jornada.Modules.Reporting.Exports;

/// <summary>The version of a template a request names (07: <c>"template": {"code": "JORNADA-PROPIA", "version": 1}</c>).</summary>
/// <param name="Code">The code of the template (<c>JORNADA-PROPIA</c>, <c>STPS-2027</c>).</param>
/// <param name="Version">Its version.</param>
internal sealed record ExportTemplateReference(string? Code, int? Version);

/// <summary>What is minimised by default and goes in the package anyway (07: <c>includeSensitive</c>; RF-AUT-002 CA2, PRV-035).</summary>
/// <param name="Coordinates">The exact coordinates of the punches.</param>
/// <param name="Selfies">The photos of the punches.</param>
internal sealed record ExportSensitiveChoice(bool Coordinates, bool Selfies);

/// <summary>An authority export as a person asks for it (07 <c>POST /exports/authority</c>; RF-AUT-001, RF-AUT-005, UX-075).</summary>
/// <param name="EmployerId">The employer, obligatory.</param>
/// <param name="WorkSiteIds">The work sites; absent or empty for every work site of the employer.</param>
/// <param name="EmployeeIds">The workers; absent or empty for every worker of the scope, the ones who left included (RF-AUT-001 CA1).</param>
/// <param name="From">The first date of the period, ISO (<c>yyyy-MM-dd</c>).</param>
/// <param name="To">The last date of the period, ISO, today at the latest.</param>
/// <param name="Template">The version of the template; absent for the one in force today.</param>
/// <param name="ReasonCode"><c>Inspection</c>, <c>Lawsuit</c>, <c>InternalAudit</c>, <c>EmployeeRequest</c> or <c>Other</c>.</param>
/// <param name="Reference">The number of the file of the lawsuit or of the order of inspection, at most 120 characters.</param>
/// <param name="IncludeSensitive">The coordinates or the photos that go in; absent for neither.</param>
/// <param name="SensitiveJustification">Why they go in, at most 400 characters; ignored when nothing sensitive goes in.</param>
internal sealed record AuthorityExportDraft(
    Guid? EmployerId,
    IReadOnlyList<Guid>? WorkSiteIds,
    IReadOnlyList<Guid>? EmployeeIds,
    string? From,
    string? To,
    ExportTemplateReference? Template,
    string? ReasonCode,
    string? Reference,
    ExportSensitiveChoice? IncludeSensitive,
    string? SensitiveJustification);

/// <summary>An export accepted in the queue (07: <c>202 Accepted</c> → <c>{"exportId": "…", "status": "Queued"}</c>).</summary>
/// <param name="ExportId">The export; <c>GET /exports/{exportId}</c> follows it.</param>
/// <param name="Status">Its status: <c>Queued</c>.</param>
internal sealed record ExportAccepted(Guid ExportId, string Status);
