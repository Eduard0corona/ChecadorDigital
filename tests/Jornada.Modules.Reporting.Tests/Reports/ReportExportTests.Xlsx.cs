using Jornada.Modules.Reporting.Domain.Exports;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Reports;
using Jornada.Modules.Reporting.Tests.Exports;
using NodaTime;

namespace Jornada.Modules.Reporting.Tests.Reports;

/// <summary>
/// The XLSX of a report exported in the background (07 <c>POST /exports/reports</c> with <c>format=xlsx</c>; BLK-F1-032 part 32j-1), read from its XML
/// as a third party reads it: one sheet named after the code of the report, the headers, lines and line <c>Total</c> of its CSV cell by cell (TST-091),
/// each cell of its type (a number, a date in <c>yyyy-mm-dd</c> or a text), no formula, and a name that starts like a formula guarded as in the CSV.
/// </summary>
public sealed partial class ReportExportTests
{
    [Fact]
    public async Task The_xlsx_of_a_summary_has_the_cells_of_its_csv_with_numbers_and_dates_as_such_and_a_guarded_name()
    {
        var leon = Figures(2, 3, 0.6666666666666666666666666667m, 1, provisional: 1);
        var report = Summary(Figures(3, 4, 0.75m, 1, provisional: 1), Row(Leon, "=HYPERLINK(\"x\")", leon), Row(Bajio, null, Figures(1, 1, null, 0)));

        var (sheet, table) = await XlsxAsync(report);

        sheet.Rows.Count.ShouldBe(4, "the header, a line for each row and Total");
        sheet.Rows[1].Take(4).Select(Kind).ShouldBe(["text", "text", "date", "date"]);
        sheet.Rows[1].Skip(4).Select(Kind).ShouldAllBe(static kind => kind == "number" || kind == "empty");
        sheet.Rows[1][1].Value.ShouldBe("'=HYPERLINK(\"x\")", "the guard of the CSV, as text");
        sheet.Rows[1][table.Headers.ToList().IndexOf("Tasa de asistencia")].Value.ShouldBe("0.6666666666666666666666666667", "every digit of the CSV");
        sheet.Rows[2][table.Headers.ToList().IndexOf("Tasa de asistencia")].Value.ShouldBeNull("a metric without a value is an empty cell, never 0");
        sheet.Rows[^1].Take(4).Select(static cell => (Kind(cell), cell.AsCsvText())).ShouldBe(
            [("empty", ""), ("text", "Total"), ("date", "2027-03-01"), ("date", "2027-03-05")]);
    }

    [Fact]
    public async Task The_xlsx_of_hours_and_of_record_quality_keeps_a_negative_difference_a_number_and_the_cut_of_the_agreement_a_date()
    {
        var worked = new ReportFiguresView(
            1,
            1,
            null,
            new ReportWorkedTimeView(Metric(8m), null, Metric(7.5m), Metric(0m), Metric(0m), Metric(7.5m), -0.5m, Metric(0m)),
            null,
            new ReportFlagsView(0, 0, 0, 0));
        var quality = new ReportFiguresView(1, 1, null, null, Quality(), new ReportFlagsView(0, 0, 0, 0));

        var (hours, hoursTable) = await XlsxAsync(Summary(worked, Row(Leon, "Planta León", worked)) with { ReportCode = "REP-010" });
        var (cut, cutTable) = await XlsxAsync(Summary(quality) with { ReportCode = "REP-019" });

        var difference = hours.Rows[1][hoursTable.Headers.ToList().IndexOf("Diferencia de horas (trabajadas menos programadas)")];
        (Kind(difference), difference.Value).ShouldBe(("number", "-0.5"));
        Kind(hours.Rows[1][hoursTable.Headers.ToList().IndexOf("Horas esperadas")]).ShouldBe("empty");
        var agreement = cut.Rows[^1][cutTable.Headers.ToList().IndexOf("Corte del convenio")];
        (Kind(agreement), agreement.AsCsvText()).ShouldBe(("date", "2027-03-05"));
    }

    [Fact]
    public async Task The_xlsx_of_the_matrix_has_its_dates_as_dates_and_its_statuses_abbreviations_and_flags_as_the_text_of_its_csv()
    {
        var (sheet, _) = await XlsxAsync(Matrix());

        sheet.Rows.Count.ShouldBe(5, "the header and a line for each worker and date, without Total");
        sheet.Rows[1].Select(Kind).ShouldBe(["text", "text", "date", "text", "text", "text", "text", "text", "text", "text"]);
        sheet.Rows[3].Select(static cell => cell.AsCsvText())
            .ShouldBe(["e2000000-0000-0000-0000-000000000002", "", "2027-03-01", "Sin registro", "SR", "No", "No", "No", "No", ""]);
    }

    [Fact]
    public void A_value_goes_in_a_cell_of_its_kind_and_a_date_before_March_1900_is_its_text()
    {
        XlsxExportWriter.TableCell(TableCellKind.Date, new LocalDate(2027, 3, 1)).ShouldBe(new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Unspecified));
        XlsxExportWriter.TableCell(TableCellKind.Date, new LocalDate(1900, 2, 28)).ShouldBe("1900-02-28", "before the day a sheet counts wrong");
        XlsxExportWriter.TableCell(TableCellKind.Number, 1.25m).ShouldBe(1.25m);
        XlsxExportWriter.TableCell(TableCellKind.PersonText, "=1+1").ShouldBe("'=1+1");
        XlsxExportWriter.TableCell(TableCellKind.Text, "-").ShouldBe("-", "a text of the report itself is written as the CSV writes it, unguarded");
        XlsxExportWriter.TableCell(TableCellKind.Number, null).ShouldBeNull();
        Should.Throw<InvalidOperationException>(() => XlsxExportWriter.TableCell(TableCellKind.Number, "1"));
        Should.Throw<InvalidOperationException>(() => XlsxExportWriter.TableCell(TableCellKind.Date, "2027-03-01"));
        Should.Throw<InvalidOperationException>(() => XlsxExportWriter.TableCell(TableCellKind.Number, 1.25d));
    }

    [Fact]
    public async Task A_table_whose_rows_or_kinds_do_not_match_its_headers_or_pass_its_limit_is_not_written_as_xlsx()
    {
        using var output = new MemoryStream();
        TableCellKind[] kinds = [TableCellKind.Text, TableCellKind.Number];

        await Should.ThrowAsync<ArgumentException>(() => XlsxExportWriter.WriteAsync(output, "REP-005", ["A", "B"], [TableCellKind.Text], [], Token));
        await Should.ThrowAsync<ArgumentException>(() => XlsxExportWriter.WriteAsync(output, "REP-005", ["A", "B"], kinds, [["x"]], Token));
        var limit = await Should.ThrowAsync<ExportFileTooLargeException>(
            () => XlsxExportWriter.WriteAsync(output, "REP-005", ["A", "B"], kinds, [["x", 1], ["y", 2], ["z", 3]], maxRows: 2, Token));
        limit.Message.ShouldBe("The export file REP-005 has more than the 2 rows a sheet holds.");
    }

    [Fact]
    public async Task The_file_of_a_report_in_csv_and_in_xlsx_has_the_same_lines_and_a_pdf_is_not_written()
    {
        var report = Summary(Figures(1, 1, 1m, 0), Row(Leon, "Planta León", Figures(1, 1, 1m, 0)));
        using var csv = new MemoryStream();
        using var xlsx = new MemoryStream();

        var csvLines = await ReportExportGenerator.WriteAsync(csv, report, ReportFileFormat.Csv, ';', Token);
        var xlsxLines = await ReportExportGenerator.WriteAsync(xlsx, report, ReportFileFormat.Xlsx, ';', Token);

        (csvLines, xlsxLines).ShouldBe((2L, 2L), "a row and Total");
        csv.ToArray().Take(3).ShouldBe(Bom);
        xlsx.ToArray().Take(2).ShouldBe("PK"u8.ToArray(), "a ZIP");
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => ReportExportGenerator.WriteAsync(Stream.Null, report, ReportFileFormat.Pdf, ',', Token));
    }

    /// <summary>
    /// The XLSX of <paramref name="report"/> as the job writes it, checked against its CSV: one sheet named after the code of the report, the headers as
    /// text, every line of the CSV with the same cells (its guard included) and no formula.
    /// </summary>
    private static async Task<(XlsxSheet Sheet, ReportTable Table)> XlsxAsync(ReportView report)
    {
        using var output = new MemoryStream();
        var lines = await ReportExportGenerator.WriteAsync(output, report, ReportFileFormat.Xlsx, ',', Token);
        var table = ReportCsv.Table(report);
        var sheet = Xlsx.Read(output.ToArray());

        lines.ShouldBe(table.Lines.Count);
        sheet.Name.ShouldBe(report.ReportCode);
        sheet.Rows.Count.ShouldBe(table.Lines.Count + 1);
        sheet.Rows[0].Select(static cell => (cell.IsText, cell.Value)).ShouldBe(table.Headers.Select(static header => (true, (string?)header)));
        for (var line = 0; line < table.Lines.Count; line++)
        {
            sheet.Rows[line + 1].Select(static cell => cell.AsCsvText())
                .ShouldBe(table.Lines[line].Select((cell, index) => table.Text[index] ? FormulaGuard.Guard(cell) : cell), $"line {line + 1} of the CSV");
        }

        sheet.Rows.SelectMany(static row => row).ShouldAllBe(static cell => !cell.Formula);
        return (sheet, table);
    }

    private static string Kind(XlsxCell cell) => cell switch
    {
        { Value: null } => "empty",
        { IsText: true } => "text",
        { IsNumber: true, NumberFormat: "yyyy-mm-dd" } => "date",
        { IsNumber: true, NumberFormat: null } => "number",
        _ => $"{cell.Type} {cell.NumberFormat}",
    };
}
