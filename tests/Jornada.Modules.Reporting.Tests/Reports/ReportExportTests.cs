using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Reports;
using Jornada.SharedKernel;

namespace Jornada.Modules.Reporting.Tests.Reports;

/// <summary>
/// The CSV of a report on screen (07 <c>GET /reports/{reportCode}/export</c>, RF-REP-012, BLK-F1-032 part 32e-1): the same figures as the screen, its
/// headers in es-MX in UTF-8 with BOM (CA2), a line <c>Total</c> that adds up as the screen does (TST-091), the matrix in the long format of 04, and the
/// audit entry of each export with its filters, its lines and the SHA-256 of the file. Synthetic ids and names, no personal data (11 §3.4).
/// </summary>
public sealed partial class ReportExportTests
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private static readonly Guid Leon = new("5a000000-0000-0000-0000-000000000001");

    private static readonly Guid Bajio = new("5b000000-0000-0000-0000-000000000002");

    private static readonly Guid Uno = new("e1000000-0000-0000-0000-000000000001");

    private static readonly Guid Dos = new("e2000000-0000-0000-0000-000000000002");

    private static readonly EmployeeId Manager = EmployeeId.From(new Guid("e9000000-0000-0000-0000-000000000009"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_REP_012_CA2_a_summary_has_its_headers_in_es_MX_a_line_for_each_row_and_a_last_line_Total_with_the_totals_of_the_screen()
    {
        var report = Summary(
            Figures(3, 15, 0.9333m, 1, provisional: 1),
            Row(Leon, "Planta León", Figures(2, 10, 0.9m, 1, provisional: 1)),
            Row(Bajio, "Planta Bajío", Figures(1, 5, 1m, 0)));

        var (bytes, text) = await CsvAsync(report, ',');

        bytes.Take(3).ShouldBe(Bom, "UTF-8 with BOM, so a spreadsheet in es-MX opens its accents (CA2)");
        text.ShouldBe(
            "Id del centro de trabajo,Centro de trabajo,Desde,Hasta,Trabajadores,Días-trabajador,Días programados,Días esperados,Tasa de asistencia,"
            + "Días sin registro,Tasa de días trabajados,Días con marcajes huérfanos,Tasa de huérfanos,Días provisionales,Días corregidos,Días en disputa,"
            + "Días sin convenio\r\n"
            + "5a000000-0000-0000-0000-000000000001,Planta León,2027-03-01,2027-03-05,2,10,10,10,0.9,1,0.9,,,1,0,0,0\r\n"
            + "5b000000-0000-0000-0000-000000000002,Planta Bajío,2027-03-01,2027-03-05,1,5,5,5,1,0,1,,,0,0,0,0\r\n"
            + ",Total,2027-03-01,2027-03-05,3,15,15,15,0.9333,1,0.9333,,,1,0,0,0\r\n");
        ReportCsv.Lines(report).ShouldBe(2, "the line Total is not a row of the report");
    }

    [Fact]
    public void A_summary_counts_its_line_Total_so_a_file_at_the_limit_still_opens_whole_in_a_sheet()
    {
        var row = Row(Leon, "Planta León", Figures(1, 5, 1m, 0));
        var fits = Summary(Figures(1, 5, 1m, 0), [.. Enumerable.Repeat(row, 1_048_574)]);
        var over = fits with { Rows = [.. fits.Rows, row], RowCount = fits.RowCount + 1 };

        (ReportCsv.Lines(fits), ReportCsv.FileLines(fits), ReportExportRequest.FitsASheet(fits)).ShouldBe((1_048_574L, 1_048_575L, true));
        (ReportCsv.Lines(over), ReportCsv.FileLines(over), ReportExportRequest.FitsASheet(over))
            .ShouldBe((1_048_575L, 1_048_576L, false), "the header, 1,048,575 rows and Total are one line more than a sheet holds");
        ReportCsv.FileLines(Matrix()).ShouldBe(ReportCsv.Lines(Matrix()), "a matrix has no line Total");
    }

    [Fact]
    public void TST_091_the_line_Total_carries_the_totals_of_the_screen_not_the_sum_of_its_rows()
    {
        // A worker in two work sites is one worker of the totals (each worker-day once), as the screen shows; the file never adds up its rows by itself.
        var report = Summary(Figures(1, 5, 1m, 0), Row(Leon, "Planta León", Figures(1, 3, 1m, 0)), Row(Bajio, "Planta Bajío", Figures(1, 2, 1m, 0)));

        var total = ReportCsv.Table(report).Lines[^1];

        total.Take(6).ShouldBe(["", "Total", "2027-03-01", "2027-03-05", "1", "5"]);
    }

    [Fact]
    public void A_metric_without_a_source_is_an_empty_cell_never_0_and_a_noAgreement_without_a_source_as_well()
    {
        var figures = new ReportFiguresView(1, 5, Attendance(null, 0m, null), null, null, new ReportFlagsView(0, 0, 0, null));

        var line = ReportCsv.Table(Summary(figures, Row(Leon, "Planta León", figures))).Lines[0];

        line[8].ShouldBe(string.Empty, "the rate of attendance without its absences (S2) is not available");
        line[9].ShouldBe("0", "a count of 0 is a 0");
        line[^1].ShouldBe(string.Empty, "the days without agreement of a tenant without its source");
    }

    [Theory]
    [InlineData(null, "Id del grupo", "Grupo")]
    [InlineData("employer", "Id de la razón social", "Razón social")]
    [InlineData("department", "Id del área", "Área")]
    [InlineData("team", "Id del equipo", "Equipo")]
    [InlineData("manager", "Id del jefe", "Jefe")]
    [InlineData("employee", "Id del trabajador", "Trabajador")]
    public void The_first_two_columns_name_the_group_of_the_report(string? groupBy, string id, string name) =>
        ReportCsv.Table(Summary(Figures(0, 0, null, 0)) with { GroupBy = groupBy }).Headers.Take(2).ShouldBe([id, name]);

    [Fact]
    public void Each_kind_of_report_has_its_own_columns()
    {
        var worked = new ReportFiguresView(
            1,
            1,
            null,
            new ReportWorkedTimeView(Metric(8m), Metric(8m), Metric(7.5m), Metric(0m), Metric(0m), Metric(7.5m), -0.5m, Metric(0m)),
            null,
            new ReportFlagsView(0, 0, 0, 0));
        var quality = new ReportFiguresView(1, 1, null, null, Quality(), new ReportFlagsView(0, 0, 0, 0));

        var workedTable = ReportCsv.Table(Summary(worked, Row(Leon, "Planta León", worked)) with { ReportCode = "REP-010" });
        var qualityTable = ReportCsv.Table(Summary(quality) with { ReportCode = "REP-019" });

        workedTable.Headers.ShouldContain("Horas trabajadas");
        workedTable.Headers.ShouldContain("Diferencia de horas (trabajadas menos programadas)");
        workedTable.Headers.ShouldNotContain("Tasa de asistencia");
        workedTable.Lines[0][workedTable.Headers.ToList().IndexOf("Diferencia de horas (trabajadas menos programadas)")].ShouldBe("-0.5");
        qualityTable.Headers.ShouldContain("Tasa de jornadas incompletas");
        qualityTable.Headers.ShouldContain("Corte del convenio");
        qualityTable.Headers.ShouldNotContain("Horas trabajadas");
        qualityTable.Headers.Count.ShouldBe(4 + 2 + 27 + 4);
        qualityTable.Lines[^1][qualityTable.Headers.ToList().IndexOf("Corte del convenio")].ShouldBe("2027-03-05");
    }

    [Fact]
    public async Task A_name_that_starts_like_a_formula_is_not_run_but_a_negative_number_stays_a_number()
    {
        var worked = new ReportFiguresView(
            1, 1, null, new ReportWorkedTimeView(null, null, null, null, null, null, -1.25m, null), null, new ReportFlagsView(0, 0, 0, 0));

        var (_, text) = await CsvAsync(Summary(worked, Row(Leon, "=HYPERLINK(\"x\")", worked), Row(Bajio, "-Planta", worked)), ',');

        text.ShouldContain("5a000000-0000-0000-0000-000000000001,\"'=HYPERLINK(\"\"x\"\")\",2027-03-01");
        text.ShouldContain(",'-Planta,");
        text.ShouldContain(",-1.25,", Case.Sensitive, "a figure is not text a person wrote: it is not guarded");
    }

    [Theory]
    [InlineData(';', "Id del trabajador;Trabajador;Fecha;Estado;Abreviatura;Trabajó;Provisional;Corregido;En disputa;Sin convenio\r\n")]
    [InlineData('\t', "Id del trabajador\tTrabajador\tFecha\tEstado\tAbreviatura\tTrabajó\tProvisional\tCorregido\tEn disputa\tSin convenio\r\n")]
    public async Task RF_REP_012_the_separator_is_configurable(char separator, string header)
    {
        var (_, text) = await CsvAsync(Matrix(), separator);

        text.ShouldStartWith(header);
    }

    [Fact]
    public async Task The_matrix_goes_in_the_long_format_a_line_for_each_worker_and_date_with_its_status_its_abbreviation_and_its_flags()
    {
        var report = Matrix();

        var (_, text) = await CsvAsync(report, ',');

        ReportCsv.Lines(report).ShouldBe(4);
        text.ShouldBe(
            "Id del trabajador,Trabajador,Fecha,Estado,Abreviatura,Trabajó,Provisional,Corregido,En disputa,Sin convenio\r\n"
            + "e1000000-0000-0000-0000-000000000001,Persona Uno,2027-03-01,Asistió,A,Sí,No,No,No,No\r\n"
            + "e1000000-0000-0000-0000-000000000001,Persona Uno,2027-03-02,Incompleta,I,Sí,Sí,No,No,No\r\n"
            + "e2000000-0000-0000-0000-000000000002,,2027-03-01,Sin registro,SR,No,No,No,No,\r\n"
            + "e2000000-0000-0000-0000-000000000002,,2027-03-02,No vigente,—,No,No,No,No,\r\n");
    }

    [Fact]
    public void RNF_014_every_status_of_the_legend_has_its_label_and_its_own_abbreviation()
    {
        var texts = Enum.GetNames<MatrixStatus>().Select(ReportCsv.Text).ToList();

        texts.Count.ShouldBe(11);
        texts.Select(static text => text.Abbreviation).Distinct().Count().ShouldBe(texts.Count);
        texts.ShouldAllBe(static text => text.Label.Length > 0 && text.Abbreviation.Length > 0);
        Should.Throw<ArgumentOutOfRangeException>(() => ReportCsv.Text("Absent"));
    }

    [Theory]
    [InlineData(null, true, "Csv")]
    [InlineData("", true, "Csv")]
    [InlineData("csv", true, "Csv")]
    [InlineData("xlsx", true, "Xlsx")]
    [InlineData("pdf", true, "Pdf")]
    [InlineData("CSV", false, "Csv")]
    [InlineData("json", false, "Csv")]
    public void The_formats_of_07_are_csv_by_default_xlsx_and_pdf(string? format, bool valid, string value)
    {
        ReportExports.TryParseFormat(format, out var parsed).ShouldBe(valid);
        parsed.ToString().ShouldBe(value);
    }

    [Theory]
    [InlineData(null, true, ',')]
    [InlineData("comma", true, ',')]
    [InlineData("semicolon", true, ';')]
    [InlineData("tab", true, '\t')]
    [InlineData(";", false, ',')]
    [InlineData("pipe", false, ',')]
    public void The_separators_are_comma_semicolon_and_tab(string? separator, bool valid, char value)
    {
        ReportExports.TryParseSeparator(separator, out var parsed).ShouldBe(valid);
        parsed.ShouldBe(value);
    }

    [Fact]
    public void The_shape_of_an_export_is_that_of_the_report_plus_its_format_and_its_separator()
    {
        var validator = new ExportReportValidator();

        validator.Validate(new ExportReportCommand(Query(), "csv", "semicolon")).ShouldBeEmpty();
        validator.Validate(new ExportReportCommand(Query(), "xlsx", null)).ShouldBeEmpty("xlsx is of 07: 422 in the handler, not 400");
        var errors = validator.Validate(new ExportReportCommand(Query() with { From = null }, "docx", "pipe"));
        errors.SelectMany(static error => error.FieldErrors!.Keys).ShouldBe(["from", "format", "separator"], ignoreOrder: true);
    }

    [Fact]
    public async Task An_export_writes_every_row_of_the_report_and_its_audit_entry_last_with_its_filters_its_lines_and_the_sha256_of_the_file()
    {
        var report = Summary(Figures(3, 15, 0.9333m, 1), Row(Leon, "Planta León", Figures(2, 10, 0.9m, 1)), Row(Bajio, "Planta Bajío", Figures(1, 5, 1m, 0)));
        var reports = new AnsweringReports(report);
        var trail = new RecordingTrail();

        var result = await new ExportReportHandler(reports, trail)
            .Handle(new ExportReportCommand(Query() with { Limit = 50, Cursor = "next" }, null, "semicolon"), Token);

        var file = result.Value;
        reports.Asked.ShouldNotBeNull();
        reports.Asked.EveryRow.ShouldBeTrue("every row in one page");
        reports.Asked.Limit.ShouldBeNull();
        reports.Asked.Cursor.ShouldBeNull();
        file.FileName.ShouldBe("REP-005_2027-03-01_2027-03-05.csv");
        file.Lines.ShouldBe(2);
        file.Content.Take(3).ShouldBe(Bom);
        Encoding.UTF8.GetString(file.Content, 3, file.Content.Length - 3).ShouldStartWith("Id del centro de trabajo;Centro de trabajo;Desde;Hasta;");
        file.Sha256.ShouldBe(Convert.ToHexStringLower(SHA256.HashData(file.Content)));

        var entry = trail.Records.ShouldHaveSingleItem();
        (entry.Action, entry.EntityType, entry.EntityId).ShouldBe(("ReportExported", "Report", "REP-005"));
        entry.Scope.ShouldNotBeNull();
        entry.Scope["reportCode"]!.GetValue<string>().ShouldBe("REP-005");
        entry.Scope["separator"]!.GetValue<string>().ShouldBe("semicolon");
        entry.Scope["format"]!.GetValue<string>().ShouldBe("csv");
        entry.Scope["filters"]!["workSiteId"]!.GetValue<string>().ShouldBe(Leon.ToString("D"));
        entry.Scope["filters"]!["employeeId"].ShouldBeNull();
        entry.Changes.Cast<PlainChange>().Select(static change => (change.Field, change.After!.ToJsonString())).ShouldBe(
            [("lines", "2"), ("sha256", JsonValue.Create(file.Sha256).ToJsonString())]);
        entry.Scope.ToJsonString().ShouldNotContain("Planta", Case.Insensitive, "ids and dates, nothing a person wrote");
    }

    [Fact]
    public async Task The_lines_of_the_matrix_are_its_cells_and_a_report_answered_with_an_error_is_that_error()
    {
        var matrix = await new ExportReportHandler(new AnsweringReports(Matrix()), new RecordingTrail())
            .Handle(new ExportReportCommand(Query() with { View = "matrix" }, "csv", null), Token);
        var refused = Error.NotFound("ReportNotFound", "No existe.");
        var trail = new RecordingTrail();
        var failed = await new ExportReportHandler(new AnsweringReports(refused), trail).Handle(new ExportReportCommand(Query(), null, null), Token);

        matrix.Value.Lines.ShouldBe(4);
        failed.Error.ShouldBe(refused);
        trail.Records.ShouldBeEmpty();
    }

    [Fact]
    public async Task SEC_029_a_scope_that_reaches_nobody_exports_the_empty_report_of_the_screen_never_a_403_to_a_role_of_the_matrix()
    {
        var reports = new AnsweringReports(Summary(Figures(0, 0, null, 0)));
        var trail = new RecordingTrail();

        var result = await new ExportReportHandler(reports, trail).Handle(new ExportReportCommand(Query() with { Scope = EmployeeScope.Nothing }, null, null), Token);

        result.IsFailure.ShouldBeFalse("a manager without an employee record holds Report.Export: the screen shows them an empty report");
        reports.Asked!.Scope.IsNothing.ShouldBeTrue();
        result.Value.Lines.ShouldBe(0);
        var file = result.Value.Content;
        Encoding.UTF8.GetString(file, 3, file.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length.ShouldBe(2, "the header and the line Total");
        trail.Records.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("xlsx")]
    [InlineData("pdf")]
    public async Task The_export_on_screen_is_in_CSV_only_XLSX_and_PDF_are_422(string format)
    {
        var reports = new AnsweringReports(Summary(Figures(0, 0, null, 0)));

        var result = await new ExportReportHandler(reports, new RecordingTrail()).Handle(new ExportReportCommand(Query(), format, null), Token);

        (result.Error!.Type, result.Error.Code).ShouldBe((ErrorType.BusinessRule, ReportErrors.OptionNotAvailable));
        reports.Asked.ShouldBeNull();
    }

    [Fact]
    public async Task More_than_10000_lines_is_422_ReportTooLarge_and_nothing_is_audited()
    {
        var day = new ReportMatrixCellView("2027-03-01", nameof(MatrixStatus.Attended), true, false, false, false, false);
        var cells = Enumerable.Repeat(day, 101).ToList();
        var rows = Enumerable.Range(0, 100).Select(index => new ReportRowView(
            Uno, "Persona", "2027-03-01", "2027-03-05", Figures(1, 1, 1m, 0), new ReportMatrixView(cells, []))).ToList();
        var report = Matrix() with { Rows = rows, RowCount = rows.Count };
        var trail = new RecordingTrail();

        var result = await new ExportReportHandler(new AnsweringReports(report), trail).Handle(new ExportReportCommand(Query(), "csv", null), Token);

        ReportCsv.Lines(report).ShouldBe(10_100);
        (result.Error!.Type, result.Error.Code).ShouldBe((ErrorType.BusinessRule, ReportErrors.TooLarge));
        trail.Records.ShouldBeEmpty();
        var exactly = report with { Rows = [.. rows.Take(99), rows[0] with { Matrix = new ReportMatrixView([.. cells.Take(1)], []) }] };
        ReportCsv.Lines(exactly).ShouldBe(10_000);
        (await new ExportReportHandler(new AnsweringReports(exactly), trail).Handle(new ExportReportCommand(Query(), "csv", null), Token)).Value.Lines
            .ShouldBe(10_000, "10,000 lines are still one file");
    }

    [Fact]
    public async Task A_table_whose_rows_do_not_match_its_headers_is_not_written()
    {
        using var output = new MemoryStream();

        await Should.ThrowAsync<ArgumentException>(() => CsvExportWriter.WriteAsync(output, ',', ["A", "B"], [false], [], Token));
        await Should.ThrowAsync<ArgumentException>(() => CsvExportWriter.WriteAsync(output, ',', ["A", "B"], [false, false], [["1"]], Token));
    }

    private static async Task<(byte[] Bytes, string Text)> CsvAsync(ReportView report, char separator)
    {
        var table = ReportCsv.Table(report);
        using var output = new MemoryStream();
        await CsvExportWriter.WriteAsync(output, separator, table.Headers, table.Text, table.Lines, Token);
        var bytes = output.ToArray();
        return (bytes, Encoding.UTF8.GetString(bytes, Bom.Length, bytes.Length - Bom.Length));
    }

    private static GetReportQuery Query() => new(
        EmployeeScope.WholeTenant, "attendance", "2027-03-01", "2027-03-05", null, "workSite", null, null, null, Leon, null, null, null, null, null, null, null, null);

    private static ReportMetricView Metric(decimal? value) => new(value, null, null, 0, 0);

    private static ReportAttendanceView Attendance(decimal? rate, decimal without, decimal? orphans) =>
        new(Metric(5m), Metric(5m), Metric(rate), Metric(without), Metric(rate), orphans is null ? null : Metric(orphans), null);

    private static ReportFiguresView Figures(int workers, int days, decimal? rate, int without, int provisional = 0) => new(
        workers,
        days,
        new ReportAttendanceView(Metric(days), Metric(days), Metric(rate), Metric(without), Metric(rate), null, null),
        null,
        null,
        new ReportFlagsView(provisional, 0, 0, 0));

    private static ReportRecordQualityView Quality()
    {
        var parameters = typeof(ReportRecordQualityView).GetConstructors().Single().GetParameters();
        var values = parameters.Select(static parameter => parameter.ParameterType == typeof(string) ? (object)"2027-03-05" : Metric(1m)).ToArray();
        return (ReportRecordQualityView)Activator.CreateInstance(typeof(ReportRecordQualityView), values)!;
    }

    private static ReportRowView Row(Guid group, string? name, ReportFiguresView figures) => new(group, name, "2027-03-01", "2027-03-05", figures, null);

    private static ReportView Summary(ReportFiguresView totals, params ReportRowView[] rows) => new(
        "REP-005",
        "attendance",
        "met/v1",
        "2027-03-10T00:00:00Z",
        null,
        "2027-03-01",
        "2027-03-05",
        "whole",
        "workSite",
        "current",
        "summary",
        null,
        new ReportFiltersView(null, Leon, null, null, null, null, null, null),
        [],
        0,
        0,
        totals,
        null,
        null,
        null,
        rows.Length,
        rows,
        null);

    private static ReportView Matrix()
    {
        ReportRowView[] rows =
        [
            new(Uno, "Persona Uno", "2027-03-01", "2027-03-02", Figures(1, 2, 1m, 0), new ReportMatrixView(
                [
                    new("2027-03-01", nameof(MatrixStatus.Attended), true, false, false, false, false),
                    new("2027-03-02", nameof(MatrixStatus.Incomplete), true, true, false, false, false),
                ],
                [])),
            new(Dos, null, "2027-03-01", "2027-03-02", Figures(1, 1, 0m, 1), new ReportMatrixView(
                [
                    new("2027-03-01", nameof(MatrixStatus.WithoutRecord), false, false, false, false, null),
                    new("2027-03-02", nameof(MatrixStatus.NotInForce), false, false, false, false, null),
                ],
                [])),
        ];
        return Summary(Figures(2, 3, 0.6667m, 1), rows) with { ReportCode = "REP-004", View = "matrix", GroupBy = "employee", Granularity = "day" };
    }

    private sealed class AnsweringReports(Result<ReportView> answer) : IQueryHandler<GetReportQuery, ReportView>
    {
        public AnsweringReports(ReportView report)
            : this(Result.Success(report))
        {
        }

        public AnsweringReports(Error error)
            : this(Result.Failure<ReportView>(error))
        {
        }

        public GetReportQuery? Asked { get; private set; }

        public Task<Result<ReportView>> Handle(GetReportQuery query, CancellationToken cancellationToken)
        {
            Asked = query;
            return Task.FromResult(answer);
        }
    }

    private sealed class RecordingTrail : IAuditTrail
    {
        public List<AuditRecord> Records { get; } = [];

        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken)
        {
            Records.Add(record);
            return Task.FromResult((long)Records.Count);
        }
    }
}
