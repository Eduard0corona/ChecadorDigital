using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Exports;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Reports;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace Jornada.Modules.Reporting.Exports;

/// <summary>
/// Writes the file of the export of a report (07 <c>POST /exports/reports</c>; RF-REP-012, D54; BLK-F1-032 parts 32i-1 and 32j-1) for
/// <see cref="GenerateExportJob"/>: the scope of its requester resolved again, now (D54), the report as the screen builds it with that scope and every row
/// (<see cref="GetReportHandler.AnswerAsync"/>), its CSV (<see cref="ReportCsv"/>, <see cref="CsvExportWriter"/>: BOM, the separator of the request,
/// cells that would start a formula guarded) or its XLSX (<see cref="ReportCsv.Sheet"/>, <see cref="XlsxExportWriter"/>: the same lines in one sheet,
/// each cell of its type) streamed to the container <c>exports</c> while its SHA-256 is computed, and the completion with the file and the workers whose
/// data it holds (<see cref="CompleteReportExportCommand"/>).
/// </summary>
/// <remarks>
/// <para>
/// D54 (revalidated at generation): the file is the requester's as they are when it is written, not as they were when they asked. Without an active
/// membership in the tenant, or without a valid role that holds <c>Report.Export</c> (of the audience of REP-019 for that report), the export fails with
/// <see cref="ExportGenerationErrors.AccessRevoked"/>; with a scope that reaches nobody, with <see cref="ExportGenerationErrors.ScopeEmpty"/>. Either
/// way no file is written.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (32i-1): a scope that changed between the request and the generation (a team that lost or gained a worker, an assignment to another
/// unit) gives the file of the scope of now, the same report the screen shows now, and the request is not refused for it: failing it on every transfer
/// would make the export fragile, and a file of the scope of the request would hold workers the requester no longer reaches (D63). That the current
/// scope may be wider than the one of the request is <c>PREGUNTA ABIERTA</c> 5 of the note of the block.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (SEC-024): a role that needs a second factor counts only when the session of the request passed it (kept in <c>FiltersJson</c>): the
/// generation never counts more than the request did, and it has no session of its own to pass it again (<c>PREGUNTA ABIERTA</c> 4).
/// </para>
/// </remarks>
internal sealed class ReportExportGenerator(
    IPersonAccess people,
    IManagerReachPolicy managerReach,
    IEmployeeScopeFilter scopeFilter,
    GetReportHandler reports,
    IExportBlobStore store)
{
    /// <summary>The basis of the cut of a report: what the report read at <c>takenAt</c>.</summary>
    public const string CutoffBasis = "ReportAsOf";

    /// <summary>Writes and commits the file of <paramref name="job"/>, with its path in <paramref name="paths"/> before it starts.</summary>
    /// <param name="job">The export, as its generation took it.</param>
    /// <param name="paths">The paths of the files of this generation, by name: what a failure deletes.</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    /// <exception cref="ExportGenerationException">The export cannot be generated: its filters, the access of its requester or the size of its file.</exception>
    public async Task<CompleteReportExportCommand> ProduceAsync(ExportJob job, Dictionary<string, string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(paths);
        if (ReportExportRequest.Read(job.FiltersJson) is not { } request
            || !ReportCatalog.TryFind(request.Draft.ReportCode, out var kind, out _, out _)
            || !ReportExports.TryParseSeparator(request.Draft.Separator, out var separator)
            || !ReportExports.TryParseFormat(request.Draft.Format, out var format))
        {
            throw new ExportGenerationException(ExportGenerationErrors.FiltersUnreadable, "The filters of the export do not read as its request wrote them.");
        }

        if (format == ReportFileFormat.Pdf)
        {
            // The request refuses it (422); a request of another version that kept it fails as the PDF of a template does (29h-2, D62).
            throw new ExportGenerationException(ExportGenerationErrors.FormatNotSupported, "This deployment writes the file of a report in CSV and XLSX only.");
        }

        var scope = await ScopeAsync(job.RequestedByUserId, kind, request.SecondFactor, cancellationToken).ConfigureAwait(false);
        var answered = await reports.AnswerAsync(request.Draft.Report(scope), maxRows: null, cancellationToken).ConfigureAwait(false);
        if (answered.IsFailure)
        {
            // A filter that the tenant no longer has (404) or an option refused since the request: the same request is refused again.
            throw new ExportGenerationException(ExportGenerationErrors.ReportRefused, "The report of the export is refused as its request asks for it.");
        }

        var (report, employees) = answered.Value!;
        if (!ReportExportRequest.FitsASheet(report))
        {
            throw new ExportGenerationException(ExportGenerationErrors.ReportTooLarge, "The file of the report would pass the lines a spreadsheet opens.");
        }

        var fileName = ReportExportRequest.FileName(report, format);
        var contentType = ReportExports.ContentType(format);
        var path = store.NewPath(job.Id);
        paths.Add(fileName, path);
        var upload = store.Start(path, contentType);
        await using (upload.ConfigureAwait(false))
        {
            long lines;
            byte[] sha256;
            long size;
            var file = new ExportFileStream(upload.Content);
            await using (file.ConfigureAwait(false))
            {
                lines = await WriteAsync(file, report, format, separator, cancellationToken).ConfigureAwait(false);
                await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                (sha256, size) = (file.Sha256(), file.Length);
            }

            await upload.CommitAsync(cancellationToken).ConfigureAwait(false);

            // The lines of data: the summary writes its header and its line Total (not counted, as the synchronous export), the matrix only its header.
            var dataLines = report.View == "matrix" ? lines : lines - 1;
            return new CompleteReportExportCommand(
                job.Id,
                job.RowVersion,
                new StoredExportFile(fileName, path, contentType, sha256, size),
                checked((int)dataLines),
                Cutoff(report),
                employees);
        }
    }

    /// <summary>
    /// Writes the file of <paramref name="report"/> in <paramref name="format"/> to <paramref name="output"/>, which stays open: the CSV with its BOM and
    /// <paramref name="separator"/>, or the XLSX with one sheet named after the code of the report (<c>REP-005</c>), the same headers and lines, each cell of
    /// its type (part 32j-1). Both from the same table (<see cref="ReportCsv.Sheet"/>), so they say the same (TST-091).
    /// </summary>
    /// <returns>How many lines it wrote after the header, the line <c>Total</c> of a summary included.</returns>
    /// <exception cref="ExportGenerationException">
    /// The XLSX would have more lines than a sheet holds (<see cref="ExportGenerationErrors.ReportTooLarge"/>).
    /// </exception>
    internal static async Task<long> WriteAsync(Stream output, ReportView report, ReportFileFormat format, char separator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(report);
        if (format == ReportFileFormat.Csv)
        {
            var table = ReportCsv.Table(report);
            return await CsvExportWriter.WriteAsync(output, separator, table.Headers, table.Text, table.Lines, cancellationToken).ConfigureAwait(false);
        }

        if (format != ReportFileFormat.Xlsx)
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "A report is written in CSV or XLSX.");
        }

        var sheet = ReportCsv.Sheet(report);
        try
        {
            return await XlsxExportWriter.WriteAsync(output, report.ReportCode, sheet.Headers, sheet.Kinds, sheet.Rows, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ExportFileTooLargeException)
        {
            // ReportExportRequest.FitsASheet counts the lines before writing; this is its backstop, with the same code.
            throw new ExportGenerationException(ExportGenerationErrors.ReportTooLarge, "The file of the report would pass the lines a sheet holds.");
        }
    }

    /// <summary>
    /// The cut of the file of a report: when it read and when the facts it read were last updated (07 <c>asOf</c> and <c>dataAsOf</c> of the report).
    /// </summary>
    internal static string Cutoff(ReportView report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return new JsonObject { ["basis"] = CutoffBasis, ["takenAt"] = report.AsOf, ["dataAsOf"] = report.DataAsOf }.ToJsonString();
    }

    // D54: the scope of Report.Export of the requester now, from their membership and their valid roles in the tenant of the job.
    private async Task<EmployeeScope> ScopeAsync(UserId requester, ReportKind kind, bool secondFactor, CancellationToken cancellationToken)
    {
        var access = await people.ReadAsync(requester, cancellationToken).ConfigureAwait(false);
        if (access.Status != TenantMemberStatus.Active)
        {
            throw new ExportGenerationException(ExportGenerationErrors.AccessRevoked, "The requester of the export is no longer an active member of the tenant.");
        }

        var (scope, held) = await PermissionReach.ResolveAsync(
            PermissionReach.Counting(access.Roles, secondFactor),
            Permissions.ReportExport,
            PermissionCondition.None,
            ReportCatalog.AudienceOf(kind),
            _ => ValueTask.FromResult(access.Employee),
            managerReach.GetAsync,
            cancellationToken).ConfigureAwait(false);
        if (!held)
        {
            throw new ExportGenerationException(
                ExportGenerationErrors.AccessRevoked, "The requester of the export no longer holds the permission to export the report.");
        }

        if (await scope.EmployeesAsync(scopeFilter, cancellationToken).ConfigureAwait(false) is { Count: 0 })
        {
            throw new ExportGenerationException(ExportGenerationErrors.ScopeEmpty, "The scope of the requester of the export reaches nobody.");
        }

        return scope;
    }
}

/// <summary>
/// The generation taken with <paramref name="Generation"/> wrote the file of a report: the export is completed with it, its lines, its cut and the workers
/// whose data it holds (BLK-F1-032 part 32i-1).
/// </summary>
/// <param name="ExportId">The export.</param>
/// <param name="Generation">The row version of the export when the generation took it.</param>
/// <param name="File">The CSV.</param>
/// <param name="RowCount">Its lines of data.</param>
/// <param name="CutoffJson">Its cut (<see cref="ReportExportGenerator.Cutoff"/>).</param>
/// <param name="Employees">The workers whose data it holds, each once: what its download checks against the scope of who downloads it (D54, D63).</param>
internal sealed record CompleteReportExportCommand(
    Guid ExportId,
    byte[] Generation,
    StoredExportFile File,
    int RowCount,
    string CutoffJson,
    IReadOnlyList<EmployeeId> Employees)
    : ICommand<Guid>;

/// <summary>
/// Completes the export of a report with its file (06 ENT-ExportFile, append-only), the workers whose data it holds (<c>rep.ExportEmployee</c>), its
/// lines, its cut, the 7 days of its file from now (D39) and <see cref="ExportCompletedV1"/> in the outbox, in one transaction. Only the generation that
/// took it: another one (taken back meanwhile) gets the 409 and deletes its own file. A report has no manifest and no code of public verification.
/// </summary>
internal sealed class CompleteReportExportHandler(ReportingDbContext context, IOutbox outbox, IClock clock) : ICommandHandler<CompleteReportExportCommand, Guid>
{
    public async Task<Result<Guid>> Handle(CompleteReportExportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var job = await context.ExportJobs.SingleOrDefaultAsync(job => job.Id == command.ExportId, cancellationToken).ConfigureAwait(false);
        if (job is null || job.Kind != nameof(ExportKind.Report) || !ExportGenerations.IsRunningIn(job, command.Generation))
        {
            return ExportGenerations.NotTheirs();
        }

        var completed = ExportGenerations.Utc(clock.GetCurrentInstant());
        if (job.StartedAtUtc is { } started && completed < started)
        {
            completed = started;
        }

        var file = command.File;
        context.ExportFiles.Add(new ExportFile
        {
            ExportJobId = job.Id,
            FileName = file.FileName,
            BlobPath = file.BlobPath,
            Sha256 = file.Sha256,
            SizeBytes = file.SizeBytes,
            ContentType = file.ContentType,
        });
        context.ExportEmployees.AddRange(command.Employees.Distinct().Select(employee => new ExportEmployee { ExportJobId = job.Id, EmployeeId = employee.Value }));
        job.Status = nameof(ExportJobStatus.Completed);
        job.CompletedAtUtc = completed;
        // The start read back from SQL has no kind (datetime2): Moment gives it the UTC it is.
        job.ExpiresAtUtc = ExportJobs.ExpiresAt(ExportReads.Moment(completed)).ToDateTimeUtc();
        job.RowCount = command.RowCount;
        job.CutoffJson = command.CutoffJson;
        job.UpdatedAtUtc = completed;
        job.UpdatedByUserId = null;
        outbox.Add(ExportGenerations.Ended(job, ExportJobOutcome.Completed));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Taken back by another generation between the read and the save.
            return ExportGenerations.NotTheirs();
        }

        return job.Id;
    }
}
