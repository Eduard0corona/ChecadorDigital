using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.SharedKernel;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The CSV of a report on screen (07 <c>GET /reports/{reportCode}/export</c>; RF-REP-012 in its synchronous part, BLK-F1-032 part 32e-1): the same report as
/// <see cref="GetReportQuery"/>, every row, in a file.
/// </summary>
/// <param name="Report">The report, with its filters, as the screen asks for it (its page and cursor are not used).</param>
/// <param name="Format"><c>csv</c> or nothing; <c>xlsx</c> and <c>pdf</c> are of 07, but not of this export (422).</param>
/// <param name="Separator"><c>comma</c> (or nothing), <c>semicolon</c> or <c>tab</c> (RF-REP-012: "separador configurable").</param>
internal sealed record ExportReportCommand(GetReportQuery Report, string? Format, string? Separator) : ICommand<ReportFile>;

/// <summary>A file of a report: its bytes as written, its name and how many lines of data it has.</summary>
/// <param name="Content">The bytes: UTF-8 with BOM, CR LF.</param>
/// <param name="FileName">The name the browser saves (<c>REP-005_2026-11-02_2026-11-06.csv</c>).</param>
/// <param name="Lines">The lines of data, the header and the line <c>Total</c> not counted.</param>
/// <param name="Sha256">The SHA-256 of <paramref name="Content"/>, in lowercase hexadecimal, as the audit entry keeps it.</param>
internal sealed record ReportFile(byte[] Content, string FileName, long Lines, string Sha256);

/// <summary>The vocabularies and names of the export of a report.</summary>
internal static class ReportExports
{
    /// <summary>The action of 06 ENT-AuditEntry for an exported report (RF-REP-012: "cada exportación queda en bitácora con sus filtros").</summary>
    public const string ReportExported = nameof(ReportExported);

    /// <summary>The entity of the audit entries of an exported report: its id is the code of 04.</summary>
    public const string ReportEntity = "Report";

    /// <summary>The media type of the file.</summary>
    public const string CsvContentType = "text/csv; charset=utf-8";

    /// <summary>
    /// The format of 07: <c>csv</c> (or nothing), <c>xlsx</c> or <c>pdf</c>. The synchronous export writes only <c>csv</c>, the one in the background
    /// <c>csv</c> and <c>xlsx</c> (part 32j-1); <c>pdf</c> is 422 in both until 29h-2 (D62).
    /// </summary>
    public static bool TryParseFormat(string? format, out ReportFileFormat value)
    {
        (var known, value) = format switch
        {
            null or "" or "csv" => (true, ReportFileFormat.Csv),
            "xlsx" => (true, ReportFileFormat.Xlsx),
            "pdf" => (true, ReportFileFormat.Pdf),
            _ => (false, ReportFileFormat.Csv),
        };
        return known;
    }

    /// <summary>The name of <paramref name="format"/> in 07, as the audit entry keeps it.</summary>
    public static string Name(ReportFileFormat format) => format switch
    {
        ReportFileFormat.Csv => "csv",
        ReportFileFormat.Xlsx => "xlsx",
        _ => "pdf",
    };

    /// <summary>The media type of a file in <paramref name="format"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A format that is not written (<c>pdf</c>).</exception>
    public static string ContentType(ReportFileFormat format) => format switch
    {
        ReportFileFormat.Csv => CsvContentType,
        ReportFileFormat.Xlsx => XlsxExportWriter.ContentType,
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "A report is written in CSV or XLSX."),
    };

    /// <summary>The separator of the cells: <c>comma</c> (or nothing), <c>semicolon</c> or <c>tab</c>.</summary>
    public static bool TryParseSeparator(string? separator, out char value)
    {
        (var known, value) = separator switch
        {
            null or "" or "comma" => (true, ','),
            "semicolon" => (true, ';'),
            "tab" => (true, '\t'),
            _ => (false, ','),
        };
        return known;
    }

    /// <summary>The name of the file of <paramref name="report"/> in <paramref name="format"/>: its code and its range, nothing personal.</summary>
    public static string FileName(ReportView report, ReportFileFormat format = ReportFileFormat.Csv) =>
        $"{report.ReportCode}_{report.From}_{report.To}.{Name(format)}";
}

/// <summary>The format of the file of a report (07: <c>format=csv|xlsx|pdf</c>).</summary>
internal enum ReportFileFormat
{
    /// <summary>UTF-8 with BOM, the separator of the request.</summary>
    Csv,

    /// <summary>One sheet with typed cells (RF-REP-012; BLK-F1-032 part 32j-1), only in the background.</summary>
    Xlsx,

    /// <summary>Not written yet (part 29h-2, D62): 422 <c>ReportOptionNotAvailable</c>.</summary>
    Pdf,
}

/// <summary>The shape of an export: the one of the report (<see cref="GetReportValidator"/>), plus the format and the separator.</summary>
internal sealed class ExportReportValidator : IValidator<ExportReportCommand>
{
    private static readonly GetReportValidator Report = new();

    public IReadOnlyList<Error> Validate(ExportReportCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return [.. Report.Validate(instance.Report), .. FileErrors(instance.Format, instance.Separator)];
    }

    /// <summary>The errors of the format and the separator of a file of a report (the synchronous export and the asynchronous one).</summary>
    internal static IEnumerable<Error> FileErrors(string? format, string? separator)
    {
        if (!ReportExports.TryParseFormat(format, out _))
        {
            yield return Error.InvalidField("format", ErrorCodes.ValidationFailed, "El formato es csv, xlsx o pdf.");
        }

        if (!ReportExports.TryParseSeparator(separator, out _))
        {
            yield return Error.InvalidField("separator", ErrorCodes.ValidationFailed, "El separador es comma, semicolon o tab.");
        }
    }
}

/// <summary>
/// Writes the CSV of a report: the report as the screen answers it (<see cref="GetReportHandler"/>, with every row), its table (<see cref="ReportCsv"/>)
/// and the audit entry of the export, last, with its filters, its lines and the SHA-256 of the file (RF-REP-012, PRV-035).
/// </summary>
/// <remarks>
/// <para>
/// SUPUESTO (07 <c>POST /exports/reports</c>, D40): <c>Report.Export</c> holds the roles of the export of reports in 07 (MGR, HR, ADM, PAY, AUD), so the
/// worker with only their own records and the executive viewer (only aggregates) are refused by the matrix. A role of the matrix is never refused here
/// (SEC-029): a scope that reaches nobody (a manager without an employee record) exports the empty report the screen shows, with its header and its line
/// <c>Total</c>.
/// </para>
/// <para>
/// SUPUESTO: the file has at most 10,000 lines of data (10 BLK-F1-032, "exportación síncrona ≤ 10,000 filas"); the matrix counts one for each worker and
/// date. More is 422 <c>ReportTooLarge</c>: the asynchronous export of 07 (<c>POST /exports/reports</c>, part 32i-1) writes it.
/// </para>
/// <para>
/// 07 (the row of <c>GET /reports/{reportCode}/export</c> and <c>ReportOptionNotAvailable</c>): <c>format=xlsx|pdf</c> is 422 here; the XLSX is written
/// only in the background (part 32j-1).
/// </para>
/// <para>The file is written in memory (10,000 lines are a few megabytes) so its SHA-256 goes in the audit entry before the response leaves.</para>
/// </remarks>
internal sealed class ExportReportHandler(IQueryHandler<GetReportQuery, ReportView> reports, IAuditTrail audit) : ICommandHandler<ExportReportCommand, ReportFile>
{
    public async Task<Result<ReportFile>> Handle(ExportReportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        _ = ReportExports.TryParseFormat(command.Format, out var format);
        if (format != ReportFileFormat.Csv)
        {
            return Error.BusinessRule(
                ReportErrors.OptionNotAvailable, "La exportación inmediata es en csv; el XLSX se pide en segundo plano y el PDF aún no está disponible.");
        }

        var answered = await reports.Handle(command.Report with { Limit = null, Cursor = null, EveryRow = true }, cancellationToken).ConfigureAwait(false);
        if (answered.IsFailure)
        {
            return answered.Error!;
        }

        var report = answered.Value;
        if (ReportCsv.Lines(report) > ReportCatalog.MaxRows)
        {
            return Error.BusinessRule(ReportErrors.TooLarge, "El archivo pasa de 10,000 líneas; acota el periodo, los filtros o la agrupación.");
        }

        _ = ReportExports.TryParseSeparator(command.Separator, out var separator);
        var table = ReportCsv.Table(report);
        byte[] content;
        long lines;
        var output = new MemoryStream();
        await using (output.ConfigureAwait(false))
        {
            lines = await CsvExportWriter.WriteAsync(output, separator, table.Headers, table.Text, table.Lines, cancellationToken).ConfigureAwait(false);
            content = output.ToArray();
        }

        var dataLines = report.View == "matrix" ? lines : lines - 1;
        var file = new ReportFile(content, ReportExports.FileName(report), dataLines, Convert.ToHexStringLower(SHA256.HashData(content)));

        // IAuditTrail: last. What was exported, with which filters, how many lines and the digest of the file; ids and dates, nothing personal.
        await audit.RecordAsync(
            new AuditRecord(ReportExports.ReportExported, ReportExports.ReportEntity, report.ReportCode)
            {
                Scope = Scope(report, command.Separator),
                Changes =
                [
                    AuditChange.Plain("lines", null, JsonValue.Create(file.Lines)),
                    AuditChange.Plain("sha256", null, JsonValue.Create(file.Sha256)),
                ],
            },
            cancellationToken).ConfigureAwait(false);
        return file;
    }

    /// <summary>What the file covers, as the audit entry shows it: the report, its range, its shape and its filters (identifiers), nothing personal.</summary>
    internal static JsonObject Scope(ReportView report, string? separator)
    {
        ArgumentNullException.ThrowIfNull(report);
        var filters = report.Filters;
        return new JsonObject
        {
            ["reportCode"] = report.ReportCode,
            ["from"] = report.From,
            ["to"] = report.To,
            ["granularity"] = report.Granularity,
            ["groupBy"] = report.GroupBy,
            ["view"] = report.View,
            ["format"] = "csv",
            ["separator"] = separator is null or "" ? "comma" : separator,
            ["filters"] = new JsonObject
            {
                ["employerId"] = Id(filters.EmployerId),
                ["workSiteId"] = Id(filters.WorkSiteId),
                ["departmentId"] = Id(filters.DepartmentId),
                ["teamId"] = Id(filters.TeamId),
                ["managerId"] = Id(filters.ManagerId),
                ["managerReach"] = filters.ManagerReach,
                ["employeeId"] = Id(filters.EmployeeId),
                ["workMode"] = filters.WorkMode,
            },
        };
    }

    private static string? Id(Guid? id) => id?.ToString("D", CultureInfo.InvariantCulture);
}
