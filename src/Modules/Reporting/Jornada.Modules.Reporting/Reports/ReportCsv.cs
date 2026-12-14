using System.Globalization;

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
/// </remarks>
internal static class ReportCsv
{
    private static readonly IReadOnlyList<Column> AttendanceColumns =
    [
        new("Días programados", static figures => Value(figures.Attendance?.ScheduledDays)),
        new("Días esperados", static figures => Value(figures.Attendance?.ExpectedDays)),
        new("Tasa de asistencia", static figures => Value(figures.Attendance?.AttendanceRate)),
        new("Días sin registro", static figures => Value(figures.Attendance?.DaysWithoutRecord)),
        new("Tasa de días trabajados", static figures => Value(figures.Attendance?.WorkedDayRate)),
        new("Días con marcajes huérfanos", static figures => Value(figures.Attendance?.OrphanDays)),
        new("Tasa de huérfanos", static figures => Value(figures.Attendance?.OrphanRate)),
    ];

    private static readonly IReadOnlyList<Column> WorkedTimeColumns =
    [
        new("Horas programadas", static figures => Value(figures.WorkedTime?.ScheduledHours)),
        new("Horas esperadas", static figures => Value(figures.WorkedTime?.ExpectedHours)),
        new("Horas trabajadas", static figures => Value(figures.WorkedTime?.WorkedHours)),
        new("Horas provisionales", static figures => Value(figures.WorkedTime?.ProvisionalHours)),
        new("Horas en disputa", static figures => Value(figures.WorkedTime?.DisputedHours)),
        new("Horas por día trabajado", static figures => Value(figures.WorkedTime?.HoursPerWorkedDay)),
        new("Diferencia de horas (trabajadas menos programadas)", static figures => Number(figures.WorkedTime?.DifferenceHours)),
        new("Jornadas incompletas", static figures => Value(figures.WorkedTime?.IncompleteWorkdays)),
    ];

    private static readonly IReadOnlyList<Column> RecordQualityColumns =
    [
        new("Jornadas incompletas", static figures => Value(figures.RecordQuality?.IncompleteWorkdays)),
        new("Días con marcaje", static figures => Value(figures.RecordQuality?.DaysWithPunches)),
        new("Tasa de jornadas incompletas", static figures => Value(figures.RecordQuality?.IncompleteRate)),
        new("Jornadas incompletas vencidas", static figures => Value(figures.RecordQuality?.OverdueIncomplete)),
        new("Marcajes", static figures => Value(figures.RecordQuality?.Punches)),
        new("Tasa de marcajes válidos", static figures => Value(figures.RecordQuality?.ValidRate)),
        new("Tasa de marcajes en revisión", static figures => Value(figures.RecordQuality?.UnderReviewRate)),
        new("Tasa de ingreso a revisión", static figures => Value(figures.RecordQuality?.EnteredUnderReviewRate)),
        new("Tasa de marcajes anulados", static figures => Value(figures.RecordQuality?.InvalidatedRate)),
        new("Tasa de marcajes por corrección", static figures => Value(figures.RecordQuality?.ByCorrectionRate)),
        new("Intentos rechazados", static figures => Value(figures.RecordQuality?.RejectedAttempts)),
        new("Tasa de jornadas corregidas", static figures => Value(figures.RecordQuality?.CorrectedWorkdayRate)),
        new("Jornadas en disputa", static figures => Value(figures.RecordQuality?.DisputedWorkdays)),
        new("Tasa de jornadas en disputa", static figures => Value(figures.RecordQuality?.DisputedRate)),
        new("Minutos en disputa", static figures => Value(figures.RecordQuality?.DisputedMinutes)),
        new("Correcciones sin consentimiento", static figures => Value(figures.RecordQuality?.WithoutConsent)),
        new("Corte del convenio", static figures => figures.RecordQuality?.AgreementCut ?? string.Empty),
        new("Tasa de convenio aceptado", static figures => Value(figures.RecordQuality?.AgreementRate)),
        new("Pendientes de reaceptación", static figures => Value(figures.RecordQuality?.PendingReacceptance)),
        new("Sin convenio", static figures => Value(figures.RecordQuality?.WithoutAgreement)),
        new("Tasa de jornadas sin convenio", static figures => Value(figures.RecordQuality?.NoAgreementWorkdayRate)),
        new("Tasa de días trabajados", static figures => Value(figures.RecordQuality?.WorkedDayRate)),
        new("Días con marcajes huérfanos", static figures => Value(figures.RecordQuality?.OrphanDays)),
        new("Tasa de huérfanos", static figures => Value(figures.RecordQuality?.OrphanRate)),
        new("Huérfanos abiertos", static figures => Value(figures.RecordQuality?.OrphansOpen)),
        new("Huérfanos cerrados sin resolver", static figures => Value(figures.RecordQuality?.OrphansClosedUnresolved)),
        new("Huérfanos resueltos", static figures => Value(figures.RecordQuality?.OrphansResolved)),
    ];

    private static readonly IReadOnlyList<Column> FlagColumns =
    [
        new("Días provisionales", static figures => Number(figures.Flags.Provisional)),
        new("Días corregidos", static figures => Number(figures.Flags.Corrected)),
        new("Días en disputa", static figures => Number(figures.Flags.Disputed)),
        new("Días sin convenio", static figures => Number(figures.Flags.NoAgreement)),
    ];

    private static readonly IReadOnlyList<string> MatrixHeaders =
    [
        "Id del trabajador", "Trabajador", "Fecha", "Estado", "Abreviatura", "Trabajó", "Provisional", "Corregido", "En disputa", "Sin convenio",
    ];

    /// <summary>The table of <paramref name="report"/>, which carries every row (<see cref="GetReportQuery.EveryRow"/>).</summary>
    public static ReportTable Table(ReportView report)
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

    private static ReportTable Summary(ReportView report)
    {
        var (idHeader, nameHeader) = GroupHeaders(report.GroupBy);
        IReadOnlyList<Column> columns =
        [
            new("Trabajadores", static figures => Number(figures.Workers)),
            new("Días-trabajador", static figures => Number(figures.WorkerDays)),
            .. report.Totals.Attendance is not null ? AttendanceColumns : [],
            .. report.Totals.WorkedTime is not null ? WorkedTimeColumns : [],
            .. report.Totals.RecordQuality is not null ? RecordQualityColumns : [],
            .. FlagColumns,
        ];

        List<string> headers = [idHeader, nameHeader, "Desde", "Hasta", .. columns.Select(static column => column.Header)];
        List<bool> text = [false, true, .. Enumerable.Repeat(false, headers.Count - 2)];
        List<IReadOnlyList<string>> lines =
        [
            .. report.Rows.Select(row => Line(row.GroupId?.ToString("D") ?? string.Empty, row.GroupName ?? string.Empty, row.PeriodStart, row.PeriodEnd, row.Figures)),
            Line(string.Empty, "Total", report.From, report.To, report.Totals),
        ];
        return new ReportTable(headers, text, lines);

        IReadOnlyList<string> Line(string id, string name, string from, string to, ReportFiguresView figures) =>
            [id, name, from, to, .. columns.Select(column => column.Cell(figures))];
    }

    private static ReportTable Matrix(ReportView report)
    {
        List<bool> text = [false, true, .. Enumerable.Repeat(false, MatrixHeaders.Count - 2)];
        List<IReadOnlyList<string>> lines = [];
        foreach (var row in report.Rows)
        {
            foreach (var cell in row.Matrix?.Cells ?? [])
            {
                var (label, abbreviation) = cell.Status is { } status ? Text(status) : (string.Empty, string.Empty);
                lines.Add(
                [
                    row.GroupId?.ToString("D") ?? string.Empty, row.GroupName ?? string.Empty, cell.Date, label, abbreviation, YesNo(cell.Worked),
                    YesNo(cell.Provisional), YesNo(cell.Corrected), YesNo(cell.Disputed), cell.NoAgreement is { } none ? YesNo(none) : string.Empty,
                ]);
            }
        }

        return new ReportTable(MatrixHeaders, text, lines);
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

    private static string Value(ReportMetricView? metric) => metric?.Value is { } value ? value.ToString(CultureInfo.InvariantCulture) : string.Empty;

    private static string Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string Number(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    private static string YesNo(bool value) => value ? "Sí" : "No";

    private sealed record Column(string Header, Func<ReportFiguresView, string> Cell);
}

/// <summary>A table of a CSV: its headers, which columns are text a person wrote, and its lines.</summary>
/// <param name="Headers">The header line.</param>
/// <param name="Text">For each column, whether it is guarded against formulas.</param>
/// <param name="Lines">The lines, each with a cell for each header.</param>
internal sealed record ReportTable(IReadOnlyList<string> Headers, IReadOnlyList<bool> Text, IReadOnlyList<IReadOnlyList<string>> Lines);
