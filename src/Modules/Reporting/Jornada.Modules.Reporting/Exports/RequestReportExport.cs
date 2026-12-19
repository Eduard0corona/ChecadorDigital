using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Reports;
using Jornada.SharedKernel;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// The export of a report as a person asks for it (07 <c>POST /exports/reports</c>; RF-REP-012, D54; BLK-F1-032 part 32i-1): the parameters of
/// <c>GET /reports/{reportCode}/export</c> without its page, in the body.
/// </summary>
/// <param name="ReportCode">The code of 04 §4 or its alias (<c>REP-005</c>, <c>attendance</c>).</param>
/// <param name="From">The first date, <c>yyyy-MM-dd</c>.</param>
/// <param name="To">The last date, <c>yyyy-MM-dd</c>.</param>
/// <param name="Granularity"><c>day</c>, <c>week</c>, <c>month</c> or nothing (the whole range).</param>
/// <param name="GroupBy"><c>employer</c>, <c>workSite</c>, <c>department</c>, <c>team</c>, <c>manager</c>, <c>employee</c> or nothing.</param>
/// <param name="Mode"><c>current</c> or nothing.</param>
/// <param name="View"><c>summary</c> (or nothing) or <c>matrix</c>.</param>
/// <param name="EmployerId">Only the rows of this employer.</param>
/// <param name="WorkSiteId">Only the rows of this work site.</param>
/// <param name="DepartmentId">Only the rows of this department and those under it.</param>
/// <param name="TeamId">Only the rows of the members of this team on their date.</param>
/// <param name="ManagerId">Only the rows whose manager of the date is this one.</param>
/// <param name="ManagerReach"><c>direct</c> or <c>chain</c>, with <paramref name="ManagerId"/>.</param>
/// <param name="EmployeeId">Only the rows of this worker.</param>
/// <param name="WorkMode"><c>onSite</c>, <c>remote</c> or <c>field</c>.</param>
/// <param name="Format"><c>csv</c> (or nothing) or <c>xlsx</c> (part 32j-1); <c>pdf</c> is of 07 but not available yet (29h-2, D62).</param>
/// <param name="Separator"><c>comma</c> (or nothing), <c>semicolon</c> or <c>tab</c>.</param>
internal sealed record ReportExportDraft(
    string? ReportCode,
    string? From,
    string? To,
    string? Granularity,
    string? GroupBy,
    string? Mode,
    string? View,
    Guid? EmployerId,
    Guid? WorkSiteId,
    Guid? DepartmentId,
    Guid? TeamId,
    Guid? ManagerId,
    string? ManagerReach,
    Guid? EmployeeId,
    string? WorkMode,
    string? Format,
    string? Separator)
{
    /// <summary>The report it asks for, with <paramref name="scope"/> and every row (the asynchronous export has no page).</summary>
    public GetReportQuery Report(EmployeeScope scope) => new(
        scope, ReportCode ?? string.Empty, From, To, Granularity, GroupBy, Mode, View, EmployerId, WorkSiteId, DepartmentId, TeamId, ManagerId, ManagerReach,
        EmployeeId, WorkMode, Limit: null, Cursor: null, EveryRow: true);
}

/// <summary>A person asks for the export of a report in the background (07 <c>POST /exports/reports</c>, K).</summary>
/// <param name="Author">The caller, who requests it.</param>
/// <param name="Scope">The scope of <c>Report.Export</c> of the caller for that report (the audience of REP-019 included).</param>
/// <param name="Draft">What they ask for.</param>
/// <param name="SecondFactor">Whether the session of the request passed a second factor (<c>amr</c> = <c>mfa</c>): the generation never counts more.</param>
internal sealed record RequestReportExportCommand(UserId Author, EmployeeScope Scope, ReportExportDraft Draft, bool SecondFactor) : ICommand<ExportAccepted>;

/// <summary>What the request of the export of a report keeps in <c>FiltersJson</c> and its generation reads back (BLK-F1-032 part 32i-1).</summary>
/// <param name="Draft">The report, its filters, its format and its separator, as requested.</param>
/// <param name="SecondFactor">Whether the session of the request passed a second factor.</param>
internal sealed record ReportExportRequest(ReportExportDraft Draft, bool SecondFactor)
{
    private const string SecondFactorField = "secondFactor";

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// <c>SUPUESTO</c> (32i-1): the most lines of the file after its header, 1,048,575, the line <c>Total</c> of a summary included
    /// (<see cref="ReportCsv.FileLines"/>; review of #426): a sheet of a spreadsheet holds 1,048,576 rows with the header (RF-REP-012 CA2 opens the file in
    /// one), and a file beyond it would not open whole. More fails its generation with <see cref="ExportGenerationErrors.ReportTooLarge"/>.
    /// </summary>
    public const long MaxLines = 1_048_575;

    /// <summary>
    /// Whether the file of <paramref name="report"/> opens whole in a sheet: its lines after the header, <c>Total</c> included, at most
    /// <see cref="MaxLines"/>.
    /// </summary>
    /// <param name="report">The report of the file.</param>
    public static bool FitsASheet(ReportView report) => ReportCsv.FileLines(report) <= MaxLines;

    /// <summary>
    /// What the file covers, as the audit entry of the request shows it: the report, its range, its shape, its format and its filters (identifiers), nothing
    /// personal; <c>FiltersJson</c> adds the second factor of the request.
    /// </summary>
    public JsonObject Scope()
    {
        var scope = JsonSerializer.SerializeToNode(Draft, Web)!.AsObject();
        scope["format"] = ReportExports.Name(Format);
        scope["separator"] = Draft.Separator is null or "" ? "comma" : Draft.Separator;
        return scope;
    }

    /// <summary>The format of the file: <c>csv</c> without one; a format out of 07 (which the validator refuses) is read as <c>csv</c> too.</summary>
    public ReportFileFormat Format => ReportExports.TryParseFormat(Draft.Format, out var format) ? format : ReportFileFormat.Csv;

    /// <summary>What <c>rep.ExportJob.FiltersJson</c> keeps.</summary>
    public string Json()
    {
        var filters = Scope();
        filters[SecondFactorField] = SecondFactor;
        return filters.ToJsonString();
    }

    /// <summary>The request kept in <paramref name="filtersJson"/>; null when it does not read as <see cref="Json"/> wrote it.</summary>
    public static ReportExportRequest? Read(string filtersJson)
    {
        try
        {
            var filters = JsonNode.Parse(filtersJson) as JsonObject;
            if (filters?[SecondFactorField] is not JsonValue factor || !factor.TryGetValue<bool>(out var secondFactor))
            {
                return null;
            }

            var draft = filters.Deserialize<ReportExportDraft>(Web);
            return draft is { ReportCode.Length: > 0 } ? new ReportExportRequest(draft, secondFactor) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The name of the file: the code of the report, its range and the extension of its format, nothing personal (<c>rep-005_2026-11-02_2026-11-06.csv</c>,
    /// <c>….xlsx</c>). <c>SUPUESTO</c> (32i-1): in lower case, unlike the synchronous one (<c>REP-005_…</c>), since <c>CK_ExportFile_FileName</c> takes only
    /// lower case.
    /// </summary>
    public static string FileName(ReportView report, ReportFileFormat format = ReportFileFormat.Csv)
    {
        ArgumentNullException.ThrowIfNull(report);
        return ReportExports.FileName(report, format).ToLowerInvariant();
    }
}

/// <summary>The shape of the request: a report named, the shape of <see cref="GetReportValidator"/>, the format and the separator.</summary>
internal sealed class RequestReportExportValidator : IValidator<RequestReportExportCommand>
{
    private static readonly GetReportValidator Report = new();

    public IReadOnlyList<Error> Validate(RequestReportExportCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var draft = instance.Draft;
        List<Error> errors = [.. Report.Validate(draft.Report(instance.Scope)), .. ExportReportValidator.FileErrors(draft.Format, draft.Separator)];
        if (string.IsNullOrWhiteSpace(draft.ReportCode))
        {
            errors.Insert(0, Error.InvalidField("reportCode", ErrorCodes.ValidationFailed, "Elige el reporte (su código, como REP-005, o su alias)."));
        }

        return errors;
    }
}

/// <summary>
/// Queues the export of a report (07 <c>POST /exports/reports</c>; RF-REP-012, D54; BLK-F1-032 part 32i-1): the report checked as the screen checks it
/// (<see cref="GetReportHandler.RefusalAsync"/>), the row of <c>rep.ExportJob</c> of kind <c>Report</c> in <c>Queued</c>, <see cref="ExportRequestedV1"/>
/// in the outbox and the audit entry <see cref="AuthorityExports.ExportRequested"/> with its filters, in one transaction; the worker generates it
/// (<see cref="ReportExportGenerator"/>).
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (32i-1): the same answers as <c>GET /reports/{reportCode}/export</c> (part 32e-1): 404 for a report that does not exist or is not of
/// the audience of the caller (REP-019) and for a filter the tenant does not have, 422 <c>ReportOptionNotAvailable</c> for <c>pdf</c>, <c>asClosed</c>,
/// <c>year</c> and <c>payPeriod</c>, 400 for a shape out of 07; a filter outside the scope only narrows the file to nothing. There is no limit of 10,000
/// lines (<see cref="ReportExportRequest.MaxLines"/> bounds the file), and the queue of the tenant is counted last, as for the authority.
/// </para>
/// <para>
/// Unlike the synchronous export, <c>xlsx</c> is accepted (07: "Reporte en CSV (UTF-8 con BOM), XLSX o PDF"; part 32j-1): its file is one sheet with the
/// same lines as the CSV, each cell of its type (<see cref="ReportExportGenerator"/>).
/// </para>
/// <para>
/// <c>SUPUESTO</c>: the request asks for a recent authentication (07 §2.2: "exportaciones") and keeps in <c>FiltersJson</c> whether its session passed
/// a second factor, which the generation never exceeds (SEC-024). The file is not this request's: the generation resolves the scope of the requester
/// again (D54).
/// </para>
/// </remarks>
internal sealed class RequestReportExportHandler(
    ReportingDbContext context,
    GetReportHandler reports,
    IAuditTrail audit,
    IOutbox outbox,
    ITenantContext tenantContext,
    IOptions<ExportQueueLimits> queueLimits,
    TimeProvider timeProvider)
    : ICommandHandler<RequestReportExportCommand, ExportAccepted>
{
    public async Task<Result<ExportAccepted>> Handle(RequestReportExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var draft = command.Draft;
        _ = ReportExports.TryParseFormat(draft.Format, out var format);
        if (format == ReportFileFormat.Pdf)
        {
            return Error.BusinessRule(ReportErrors.OptionNotAvailable, "El PDF de un reporte aún no está disponible; usa csv o xlsx.");
        }

        var report = draft.Report(command.Scope);
        if (await reports.RefusalAsync(report, cancellationToken).ConfigureAwait(false) is { } refusal)
        {
            return refusal;
        }

        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("An export is of one tenant: a command runs with its tenant in scope.");
        if (await ExportQueue.RefusalAsync(context, tenant, queueLimits.Value, cancellationToken).ConfigureAwait(false) is { } full)
        {
            return full;
        }

        // The validator and RefusalAsync admitted it: the report exists and its view goes with it (REP-004 is the matrix of attendance).
        _ = ReportCatalog.TryFind(report.ReportCode, out _, out var reportCode, out var alias);
        _ = ReportCatalog.TryParseView(report.View, report.ReportCode == alias ? alias : reportCode, out var matrix, out _);
        var request = new ReportExportRequest(draft, command.SecondFactor);
        var now = timeProvider.GetUtcNow();
        var job = new ExportJob
        {
            Id = Guid.CreateVersion7(now),
            Kind = nameof(ExportKind.Report),
            ReportCode = matrix ? ReportCatalog.MatrixCode : reportCode,
            Status = nameof(ExportJobStatus.Queued),
            FiltersJson = request.Json(),
            RequestedByUserId = command.Author,
            RequestedAtUtc = now.UtcDateTime,
            ExpiresAtUtc = ExportJobs.ExpiresAt(Instant.FromDateTimeOffset(now)).ToDateTimeUtc(),
            CutoffJson = "{}",
            CreatedAtUtc = now.UtcDateTime,
            CreatedByUserId = command.Author,
        };
        context.ExportJobs.Add(job);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // To the queue exports if and only if the request commits.
        outbox.Add(new ExportRequestedV1(job.Id));

        // IAuditTrail: last. The report and its filters (ids and dates), as ReportExported keeps them; nothing personal.
        await audit.RecordAsync(
            new AuditRecord(AuthorityExports.ExportRequested, AuthorityExports.ExportJobEntity, job.Id.ToString("D"))
            {
                Scope = request.Scope(),
                Changes =
                [
                    AuditChange.Plain("status", null, JsonValue.Create(job.Status)),
                    AuditChange.Plain("reportCode", null, JsonValue.Create(job.ReportCode)),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return new ExportAccepted(job.Id, job.Status);
    }
}
