using System.Globalization;
using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Reports;

/// <summary>
/// The table of the CSV of a report on screen (RF-REP-012, BLK-F1-032 part 32e-1): the same figures the screen shows, with the headers in es-MX for a
/// person who opens it in a spreadsheet. Pure: <see cref="Domain.Exports.CsvExportWriter"/> writes it.
/// </summary>
/// <remarks>
/// <para>
/// SUPUESTO: a summary (REP-005, REP-010, REP-019) has a line for each row of the report (group and period) and a last line <c>Total</c> with the totals of
/// the range, so the file adds up as the screen does (TST-091); a metric goes as its value (a rate from 0 to 1, hours or a count), and a metric without a
/// source (S2) as an empty cell, never 0.
/// </para>
/// <para>
/// SUPUESTO: the matrix (REP-004) goes in the long format of 04 ("trabajador–fecha–estado"): a line for each worker and date, with the status, its
/// abbreviation of the legend and its flags; its totals are the ones of the screen and are not repeated.
/// </para>
/// <para>Numbers with a point and without thousands separators (invariant culture); dates <c>yyyy-MM-dd</c>; yes and no as <c>Sí</c> and <c>No</c>.</para>
/// <para>
/// The table is built once with typed values (<see cref="Sheet"/>: a number, a date or a text of a <see cref="TableCellKind"/>), which the XLSX writes as
/// they are (part 32j-1) and the CSV as their text (<see cref="Table"/>), so both files of the same report say the same (TST-091).
/// </para>
/// </remarks>
internal static class ReportCsv
{
    private static readonly IReadOnlyList<Column> AttendanceColumns =
    [
        Metric("Días programados", static figures => figures.Attendance?.ScheduledDays),
        Metric("Días esperados", static figures => figures.Attendance?.ExpectedDays),
        Metric("Tasa de asistencia", static figures => figures.Attendance?.AttendanceRate),
        Metric("Días sin registro", static figures => figures.Attendance?.DaysWithoutRecord),
        Metric("Tasa de días trabajados", static figures => figures.Attendance?.WorkedDayRate),
        Metric("Días con marcajes huérfanos", static figures => figures.Attendance?.OrphanDays),
        Metric("Tasa de huérfanos", static figures => figures.Attendance?.OrphanRate),
    ];

    private static readonly IReadOnlyList<Column> WorkedTimeColumns =
    [
        Metric("Horas programadas", static figures => figures.WorkedTime?.ScheduledHours),
        Metric("Horas esperadas", static figures => figures.WorkedTime?.ExpectedHours),
        Metric("Horas trabajadas", static figures => figures.WorkedTime?.WorkedHours),
        Metric("Horas provisionales", static figures => figures.WorkedTime?.ProvisionalHours),
        Metric("Horas en disputa", static figures => figures.WorkedTime?.DisputedHours),
        Metric("Horas por día trabajado", static figures => figures.WorkedTime?.HoursPerWorkedDay),
        new("Diferencia de horas (trabajadas menos programadas)", TableCellKind.Number, static figures => figures.WorkedTime?.DifferenceHours),
        Metric("Jornadas incompletas", static figures => figures.WorkedTime?.IncompleteWorkdays),
    ];

    private static readonly IReadOnlyList<Column> RecordQualityColumns =
    [
        Metric("Jornadas incompletas", static figures => figures.RecordQuality?.IncompleteWorkdays),
        Metric("Días con marcaje", static figures => figures.RecordQuality?.DaysWithPunches),
        Metric("Tasa de jornadas incompletas", static figures => figures.RecordQuality?.IncompleteRate),
        Metric("Jornadas incompletas vencidas", static figures => figures.RecordQuality?.OverdueIncomplete),
        Metric("Marcajes", static figures => figures.RecordQuality?.Punches),
        Metric("Tasa de marcajes válidos", static figures => figures.RecordQuality?.ValidRate),
        Metric("Tasa de marcajes en revisión", static figures => figures.RecordQuality?.UnderReviewRate),
        Metric("Tasa de ingreso a revisión", static figures => figures.RecordQuality?.EnteredUnderReviewRate),
        Metric("Tasa de marcajes anulados", static figures => figures.RecordQuality?.InvalidatedRate),
        Metric("Tasa de marcajes por corrección", static figures => figures.RecordQuality?.ByCorrectionRate),
        Metric("Intentos rechazados", static figures => figures.RecordQuality?.RejectedAttempts),
        Metric("Tasa de jornadas corregidas", static figures => figures.RecordQuality?.CorrectedWorkdayRate),
        Metric("Jornadas en disputa", static figures => figures.RecordQuality?.DisputedWorkdays),
        Metric("Tasa de jornadas en disputa", static figures => figures.RecordQuality?.DisputedRate),
        Metric("Minutos en disputa", static figures => figures.RecordQuality?.DisputedMinutes),
        Metric("Correcciones sin consentimiento", static figures => figures.RecordQuality?.WithoutConsent),
        new("Corte del convenio", TableCellKind.Date, static figures => Date(figures.RecordQuality?.AgreementCut)),
        Metric("Tasa de convenio aceptado", static figures => figures.RecordQuality?.AgreementRate),
        Metric("Pendientes de reaceptación", static figures => figures.RecordQuality?.PendingReacceptance),
        Metric("Sin convenio", static figures => figures.RecordQuality?.WithoutAgreement),
        Metric("Tasa de jornadas sin convenio", static figures => figures.RecordQuality?.NoAgreementWorkdayRate),
        Metric("Tasa de días trabajados", static figures => figures.RecordQuality?.WorkedDayRate),
        Metric("Días con marcajes huérfanos", static figures => figures.RecordQuality?.OrphanDays),
        Metric("Tasa de huérfanos", static figures => figures.RecordQuality?.OrphanRate),
        Metric("Huérfanos abiertos", static figures => figures.RecordQuality?.OrphansOpen),
        Metric("Huérfanos cerrados sin resolver", static figures => figures.RecordQuality?.OrphansClosedUnresolved),
        Metric("Huérfanos resueltos", static figures => figures.RecordQuality?.OrphansResolved),
    ];

    private static readonly IReadOnlyList<Column> FlagColumns =
    [
        new("Días provisionales", TableCellKind.Number, static figures => figures.Flags.Provisional),
        new("Días corregidos", TableCellKind.Number, static figures => figures.Flags.Corrected),
        new("Días en disputa", TableCellKind.Number, static figures => figures.Flags.Disputed),
        new("Días sin convenio", TableCellKind.Number, static figures => figures.Flags.NoAgreement),
    ];

    private static readonly IReadOnlyList<string> MatrixHeaders =
    [
        "Id del trabajador", "Trabajador", "Fecha", "Estado", "Abreviatura", "Trabajó", "Provisional", "Corregido", "En disputa", "Sin convenio",
    ];

    /// <summary>
    /// The table of the CSV of <paramref name="report"/>, which carries every row (<see cref="GetReportQuery.EveryRow"/>): the text of
    /// <see cref="Sheet"/>.
    /// </summary>
    public static ReportTable Table(ReportView report)
    {
        var sheet = Sheet(report);
        return new ReportTable(
            sheet.Headers,
            [.. sheet.Kinds.Select(static kind => kind == TableCellKind.PersonText)],
            [.. sheet.Rows.Select(static row => (IReadOnlyList<string>)[.. row.Select(CsvText)])]);
    }

    /// <summary>
    /// The table of <paramref name="report"/> with typed values (BLK-F1-032 part 32j-1): its headers, the kind of each column and its rows, read one at a time
    /// as they are written. The same lines, columns and figures as <see cref="Table"/>.
    /// </summary>
    public static ReportSheet Sheet(ReportView report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.View == "matrix" ? Matrix(report) : Summary(report);
    }

    /// <summary>
    /// How many lines of data the file of <paramref name="report"/> has, before writing it: the matrix, one for each worker and date;
    /// a summary, one for each row, its line <c>Total</c> not counted.
    /// </summary>
    public static long Lines(ReportView report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.View == "matrix" ? report.Rows.Sum(static row => (long)(row.Matrix?.Cells.Count ?? 0)) : report.Rows.Count;
    }

    /// <summary>
    /// How many lines the file of <paramref name="report"/> has after its header, before writing it: <see cref="Lines"/>, and the line <c>Total</c> that a
    /// summary always writes (the matrix has none). What a sheet of a spreadsheet has to hold (<c>ReportExportRequest.MaxLines</c>).
    /// </summary>
    public static long FileLines(ReportView report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.View == "matrix" ? Lines(report) : Lines(report) + 1;
    }

    /// <summary>The status of a cell in es-MX with its abbreviation of the legend of 04 REP-004 (RNF-014: never only a color).</summary>
    public static (string Label, string Abbreviation) Text(string status) => status switch
    {
        nameof(MatrixStatus.Attended) => ("Asistió", "A"),
        nameof(MatrixStatus.Incomplete) => ("Incompleta", "I"),
        nameof(MatrixStatus.UnderReview) => ("En revisión", "?"),
        nameof(MatrixStatus.WithoutRecord) => ("Sin registro", "SR"),
        nameof(MatrixStatus.Pending) => ("Pendiente", "…"),
        nameof(MatrixStatus.Rest) => ("Descanso", "D"),
        nameof(MatrixStatus.Holiday) => ("Festivo", "Fe"),
        nameof(MatrixStatus.Remote) => ("Remoto", "Rm"),
        nameof(MatrixStatus.NoSchedule) => ("Sin horario", "SH"),
        nameof(MatrixStatus.Exempt) => ("Exento", "Ex"),
        nameof(MatrixStatus.NotInForce) => ("No vigente", "—"),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Not a status of the matrix."),
    };

    private static ReportSheet Summary(ReportView report)
    {
        var (idHeader, nameHeader) = GroupHeaders(report.GroupBy);
        IReadOnlyList<Column> columns =
        [
            new("Trabajadores", TableCellKind.Number, static figures => figures.Workers),
            new("Días-trabajador", TableCellKind.Number, static figures => figures.WorkerDays),
            .. report.Totals.Attendance is not null ? AttendanceColumns : [],
            .. report.Totals.WorkedTime is not null ? WorkedTimeColumns : [],
            .. report.Totals.RecordQuality is not null ? RecordQualityColumns : [],
            .. FlagColumns,
        ];

        List<string> headers = [idHeader, nameHeader, "Desde", "Hasta", .. columns.Select(static column => column.Header)];
        List<TableCellKind> kinds =
            [TableCellKind.Text, TableCellKind.PersonText, TableCellKind.Date, TableCellKind.Date, .. columns.Select(static column => column.Kind)];
        return new ReportSheet(headers, kinds, Lines());

        IEnumerable<IReadOnlyList<object?>> Lines()
        {
            foreach (var row in report.Rows)
            {
                yield return Line(row.GroupId?.ToString("D"), row.GroupName, row.PeriodStart, row.PeriodEnd, row.Figures);
            }

            yield return Line(null, "Total", report.From, report.To, report.Totals);
        }

        IReadOnlyList<object?> Line(string? id, string? name, string from, string to, ReportFiguresView figures) =>
            [id, name, Date(from), Date(to), .. columns.Select(column => column.Cell(figures))];
    }

    private static ReportSheet Matrix(ReportView report)
    {
        List<TableCellKind> kinds =
            [TableCellKind.Text, TableCellKind.PersonText, TableCellKind.Date, .. Enumerable.Repeat(TableCellKind.Text, MatrixHeaders.Count - 3)];
        return new ReportSheet(MatrixHeaders, kinds, Lines());

        IEnumerable<IReadOnlyList<object?>> Lines()
        {
            foreach (var row in report.Rows)
            {
                foreach (var cell in row.Matrix?.Cells ?? [])
                {
                    string? label = null, abbreviation = null;
                    if (cell.Status is { } status)
                    {
                        (label, abbreviation) = Text(status);
                    }

                    yield return
                    [
                        row.GroupId?.ToString("D"), row.GroupName, Date(cell.Date), label, abbreviation, YesNo(cell.Worked), YesNo(cell.Provisional),
                        YesNo(cell.Corrected), YesNo(cell.Disputed), cell.NoAgreement is { } none ? YesNo(none) : null,
                    ];
                }
            }
        }
    }

    private static (string Id, string Name) GroupHeaders(string? groupBy) => groupBy switch
    {
        "employer" => ("Id de la razón social", "Razón social"),
        "workSite" => ("Id del centro de trabajo", "Centro de trabajo"),
        "department" => ("Id del área", "Área"),
        "team" => ("Id del equipo", "Equipo"),
        "manager" => ("Id del jefe", "Jefe"),
        "employee" => ("Id del trabajador", "Trabajador"),
        _ => ("Id del grupo", "Grupo"),
    };

    /// <summary>The text of a value of <see cref="Sheet"/> in the CSV: none is empty, a number in the invariant culture, a date <c>yyyy-MM-dd</c>.</summary>
    private static string CsvText(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        LocalDate date => LocalDatePattern.Iso.Format(date),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"A value of type {value.GetType().Name} is not of a cell of a report."),
    };

    private static Column Metric(string header, Func<ReportFiguresView, ReportMetricView?> metric) =>
        new(header, TableCellKind.Number, figures => metric(figures)?.Value);

    private static LocalDate? Date(string? date) => date is null ? null : LocalDatePattern.Iso.Parse(date).GetValueOrThrow();

    private static string YesNo(bool value) => value ? "Sí" : "No";

    private sealed record Column(string Header, TableCellKind Kind, Func<ReportFiguresView, object?> Cell);
}

/// <summary>
/// A table of a report with typed values (BLK-F1-032 part 32j-1): its headers, the kind of the cells of each column and its rows, each with a value for
/// each header (null for none; a number, a <see cref="LocalDate"/> or a text otherwise).
/// </summary>
/// <param name="Headers">The header row.</param>
/// <param name="Kinds">For each column, the kind of its cells.</param>
/// <param name="Rows">The rows, built as they are read.</param>
internal sealed record ReportSheet(IReadOnlyList<string> Headers, IReadOnlyList<TableCellKind> Kinds, IEnumerable<IReadOnlyList<object?>> Rows);

/// <summary>A table of a CSV: its headers, which columns are text a person wrote, and its lines.</summary>
/// <param name="Headers">The header line.</param>
/// <param name="Text">For each column, whether it is guarded against formulas.</param>
/// <param name="Lines">The lines, each with a cell for each header.</param>
internal sealed record ReportTable(IReadOnlyList<string> Headers, IReadOnlyList<bool> Text, IReadOnlyList<IReadOnlyList<string>> Lines);
