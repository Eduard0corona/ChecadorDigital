using System.Globalization;
using System.Text;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Exports.ExportRows;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// The XLSX file of an export (BLK-F1-029 part 29h-1, D62, RF-REP-012): one sheet named after the file, the headers of the template in its order, each cell
/// of the type of its field (a number, a date, a duration, a boolean) or a text, the same guard against formulas as the CSV and never a formula, written
/// forward to a stream it leaves open. Each file is read back from its XML (<see cref="Xlsx.Read"/>) and, where the type matters, with MiniExcel.
/// </summary>
public sealed class XlsxExportWriterTests
{
    private static readonly ExportColumnDefinition[] Typed =
    [
        new("employee.name", "Nombre"),
        new("workday.date", "Fecha"),
        new("workday.start", "Inicio"),
        new("workday.startLocal", "Inicio local"),
        new("workday.effectiveMinutes", "Minutos"),
        new("workday.ordinaryMinutes", "Ordinarias", ExportColumnFormat.HoursAndMinutes),
        new("workday.exempt", "Exento"),
        new("workday.noAgreement", "Sin convenio", ExportColumnFormat.YesNo),
        new("workday.flags", "Banderas"),
    ];

    private static readonly string[] Flags = ["Provisional", "Open"];

    [Fact]
    public async Task Each_cell_has_the_type_of_its_field_and_the_number_format_of_its_column()
    {
        var file = XlsxFile(ExportVocabulary.Workdays, Typed);
        var start = Instant.FromUtc(2027, 1, 4, 14, 0);
        var row = new DictionaryRow(new()
        {
            ["employee.name"] = "Ana Torres",
            ["workday.date"] = new LocalDate(2027, 1, 4),
            ["workday.start"] = start.InZone(MexicoCity),
            ["workday.startLocal"] = start.InZone(Tijuana),
            ["workday.effectiveMinutes"] = 480,
            ["workday.ordinaryMinutes"] = 1_530,
            ["workday.exempt"] = false,
            ["workday.noAgreement"] = true,
            ["workday.flags"] = Flags,
        });

        var (bytes, count) = await Write(file, Async(row));

        count.ShouldBe(1);
        var cells = Xlsx.Read(bytes).Rows[1];
        cells.Select(static cell => (cell.Type ?? "n", cell.Value, cell.NumberFormat, cell.Formula)).ShouldBe(
        [
            ("inlineStr", "Ana Torres", null, false),
            ("n", Number(new DateTime(2027, 1, 4).ToOADate()), XlsxExportWriter.IsoDateFormat, false),
            ("inlineStr", "2027-01-04T08:00:00-06:00", null, false),
            ("inlineStr", "2027-01-04T06:00:00-08:00", null, false),
            ("n", "480", null, false),
            ("n", Number(TimeSpan.FromMinutes(1_530).TotalDays), XlsxExportWriter.HoursAndMinutesFormat, false),
            ("b", "0", null, false),
            ("inlineStr", "Sí", null, false),
            ("inlineStr", "Open|Provisional", null, false),
        ]);

        // As a spreadsheet reads them back: a date, numbers, a boolean and texts, never a number written as text.
        var read = Xlsx.ReadWithMiniExcel(bytes)[1];
        (read["B"], read["E"], read["G"]).ShouldBe((new DateTime(2027, 1, 4), 480d, false));
        read["F"].ShouldBeOfType<double>().ShouldBe(1_530d / (24 * 60), tolerance: 1e-12);
        (read["A"], read["C"], read["H"]).ShouldBe(("Ana Torres", "2027-01-04T08:00:00-06:00", "Sí"));

        // And each cell says what the CSV of the same row says.
        cells.Select(static cell => cell.AsCsvText()).ShouldBe(await CsvCells(file, row));
    }

    [Fact]
    public async Task A_date_is_the_day_of_its_row_whatever_the_zone_and_an_instant_keeps_the_offset_of_its_zone_the_day_tijuana_moves_its_clock()
    {
        // 14 March 2027: Tijuana goes from -08:00 to -07:00 at 02:00; Mexico City stays at -06:00. The workday ends after midnight UTC of the 15th.
        var file = XlsxFile(
            ExportVocabulary.Workdays,
            new ExportColumnDefinition("workday.date", "Fecha", ExportColumnFormat.DayMonthYear),
            new ExportColumnDefinition("workday.start", "Inicio"),
            new ExportColumnDefinition("workday.startLocal", "Inicio local"),
            new ExportColumnDefinition("workday.endLocal", "Fin local"));
        var row = new DictionaryRow(new()
        {
            ["workday.date"] = new LocalDate(2027, 3, 14),
            ["workday.start"] = Instant.FromUtc(2027, 3, 14, 9, 30).InZone(MexicoCity),
            ["workday.startLocal"] = Instant.FromUtc(2027, 3, 14, 9, 30).InZone(Tijuana),
            ["workday.endLocal"] = Instant.FromUtc(2027, 3, 15, 1, 0).InZone(Tijuana),
        });

        var (bytes, _) = await Write(file, Async(row));

        var cells = Xlsx.Read(bytes).Rows[1];
        (cells[0].Value, cells[0].NumberFormat).ShouldBe((Number(new DateTime(2027, 3, 14).ToOADate()), XlsxExportWriter.DayMonthYearFormat));
        cells.Select(static cell => cell.AsCsvText()).ShouldBe(["14/03/2027", "2027-03-14T03:30:00-06:00", "2027-03-14T01:30:00-08:00", "2027-03-14T18:00:00-07:00"]);
        Xlsx.ReadWithMiniExcel(bytes)[1]["A"].ShouldBe(new DateTime(2027, 3, 14));
    }

    [Fact]
    public async Task The_sheet_is_named_after_the_file_and_has_the_headers_and_the_order_of_the_template_as_the_csv()
    {
        var file = XlsxFile(ExportVocabulary.Workdays, Typed) with { Name = "jornadas-stps" };
        var row = new DictionaryRow(new()
        {
            ["employee.name"] = "Beto Ruiz",
            ["workday.date"] = new LocalDate(2027, 2, 1),
            ["workday.start"] = Instant.FromUtc(2027, 2, 1, 15, 0, 0).PlusNanoseconds(250_000_000).InZone(MexicoCity),
            ["workday.startLocal"] = null,
            ["workday.effectiveMinutes"] = 0,
            ["workday.ordinaryMinutes"] = 59,
            ["workday.exempt"] = true,
            ["workday.noAgreement"] = false,
            ["workday.flags"] = Array.Empty<string>(),
        });

        var (bytes, _) = await Write(file, Async(row, row));

        var sheet = Xlsx.Read(bytes);
        sheet.Name.ShouldBe("jornadas-stps");
        sheet.Rows.Count.ShouldBe(3);
        sheet.Rows[0].Select(static cell => (cell.Type, cell.Value)).ShouldBe(Typed.Select(static column => ((string?)"inlineStr", (string?)column.Header)));
        sheet.Rows[1].Select(static cell => cell.Reference).ShouldBe(["A2", "B2", "C2", "D2", "E2", "F2", "G2", "H2", "I2"]);
        var csv = await CsvCells(file, row);
        sheet.Rows[1].Select(static cell => cell.AsCsvText()).ShouldBe(csv);
        sheet.Rows[2].Select(static cell => cell.AsCsvText()).ShouldBe(csv);
        csv[2].ShouldBe("2027-02-01T09:00:00.25-06:00", "control: the milliseconds, as the CSV");
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+52 81 1234 5678")]
    [InlineData("-5")]
    [InlineData("@SUMA(A1:A2)")]
    [InlineData("\tTabulador")]
    [InlineData("\rRetorno")]
    [InlineData("=HYPERLINK(\"https://example.com\",\"Abrir\")")]
    public async Task A_text_that_starts_like_a_formula_gets_the_apostrophe_of_the_csv_and_no_cell_is_ever_a_formula(string text)
    {
        var file = XlsxFile(
            ExportVocabulary.Punches,
            new ExportColumnDefinition("employee.name", "Nombre"),
            new ExportColumnDefinition("punch.folio", "Folio"),
            new ExportColumnDefinition("punch.longitude", "Longitud"));
        var row = new DictionaryRow(new() { ["employee.name"] = text, ["punch.folio"] = "P-1", ["punch.longitude"] = -100.3161126m });

        var (bytes, _) = await Write(ExportLayout.For(file, includeSensitive: true), Async(row));
        using var csv = new MemoryStream();
        await CsvExportWriter.WriteAsync(
            csv, ExportLayout.For(file with { Format = ExportFileFormat.Csv }, includeSensitive: true), Async(row), TestContext.Current.CancellationToken);

        // A carriage return is kept in the XML of the sheet, and every reader of XML (a spreadsheet too) reads it as a line feed (XML 1.0 §2.11).
        var sheet = Xlsx.Read(bytes);
        var cells = sheet.Rows[1];
        var read = "'" + text.Replace('\r', '\n');
        (cells[0].Type, cells[0].Value).ShouldBe(("inlineStr", read));
        cells.Select(static cell => cell.AsCsvText())
            .ShouldBe(Csv.Read(csv.ToArray()).ShouldHaveSingleItem().Values.Select(static value => value.Replace('\r', '\n')), "the same guard as the CSV");
        (cells[1].Type, cells[1].Value).ShouldBe(("inlineStr", "P-1"));
        (cells[2].IsNumber, cells[2].Value).ShouldBe((true, "-100.3161126"), "a negative number is a number, not guarded");
        sheet.Rows.SelectMany(static cells => cells).ShouldAllBe(static cell => !cell.Formula);
        sheet.Xml.ShouldNotContain("<x:f", Case.Sensitive);
        sheet.Xml.ShouldNotContain("<f>", Case.Sensitive);
        Xlsx.ReadWithMiniExcel(bytes)[1]["A"].ShouldBe(read);
    }

    [Fact]
    public async Task A_cell_without_value_and_a_withheld_coordinate_are_empty_and_a_file_without_rows_keeps_its_headers()
    {
        var file = XlsxFile(
            ExportVocabulary.Punches,
            new ExportColumnDefinition("punch.folio", "Folio"),
            new ExportColumnDefinition("punch.latitude", "Latitud"),
            new ExportColumnDefinition("punch.breakType", "Pausa"),
            new ExportColumnDefinition("punch.workdayDate", "Fecha"));
        var row = new DictionaryRow(new() { ["punch.folio"] = "P-1", ["punch.breakType"] = null, ["punch.workdayDate"] = null });

        var (bytes, count) = await Write(file, Async(row));
        var (empty, none) = await Write(file, Async());

        count.ShouldBe(1);
        row.Read.ShouldBe(["punch.folio", "punch.breakType", "punch.workdayDate"], "a withheld coordinate is never read");
        var cells = Xlsx.Read(bytes).Rows[1];
        cells.Skip(1).ShouldAllBe(static cell => cell.Value == null && !cell.Formula);
        Xlsx.ReadWithMiniExcel(bytes)[1].Values.Skip(1).ShouldAllBe(static value => value == null);
        none.ShouldBe(0);
        var sheet = Xlsx.Read(empty);
        sheet.Rows.ShouldHaveSingleItem().Select(static cell => cell.Value).ShouldBe(["Folio", "Latitud", "Pausa", "Fecha"]);
    }

    [Fact]
    public async Task A_text_outside_the_basic_plane_a_control_character_and_an_escape_come_back_as_they_were()
    {
        const string Text = "Zoë 😀 𝄞 Ñandú";
        const string Control = "línea\u0001uno";
        const string Escape = "_x0041_ literal";
        var file = XlsxFile(
            ExportVocabulary.Employees,
            new ExportColumnDefinition("employee.name", "Nombre"),
            new ExportColumnDefinition("workSite.name", "Centro"),
            new ExportColumnDefinition("employer.legalName", "Razón social"));
        var row = new DictionaryRow(new() { ["employee.name"] = Text, ["workSite.name"] = Control, ["employer.legalName"] = Escape });

        var (bytes, _) = await Write(file, Async(row));

        Xlsx.Read(bytes).Rows[1].Select(static cell => cell.Value).ShouldBe([Text, Control, Escape]);
        var read = Xlsx.ReadWithMiniExcel(bytes)[1];
        (read["A"], read["B"], read["C"]).ShouldBe((Text, Control, Escape));
    }

    [Fact]
    public async Task What_a_spreadsheet_would_change_goes_as_the_text_of_the_csv()
    {
        var file = XlsxFile(
            ExportVocabulary.Punches,
            new ExportColumnDefinition("punch.workdayDate", "Fecha"),
            new ExportColumnDefinition("punch.longitude", "Longitud"));
        var row = new DictionaryRow(new() { ["punch.workdayDate"] = new LocalDate(1900, 2, 28), ["punch.longitude"] = 1.0000000000000001m });
        var first = new DictionaryRow(new() { ["punch.workdayDate"] = new LocalDate(1900, 3, 1), ["punch.longitude"] = 123456789.012345m });

        var (bytes, _) = await Write(ExportLayout.For(file, includeSensitive: true), Async(row, first));

        var sheet = Xlsx.Read(bytes);
        sheet.Rows[1].Select(static cell => (cell.Type, cell.Value)).ShouldBe([("inlineStr", "1900-02-28"), ("inlineStr", "1.0000000000000001")]);
        sheet.Rows[2].Select(static cell => (cell.IsNumber, cell.AsCsvText())).ShouldBe([(true, "1900-03-01"), (true, "123456789.012345")]);

        // Minutes in hh:mm below zero, which a sheet cannot show as a duration, and an integer past 2⁵³ (no field of the vocabulary has one yet).
        var minutes = new ExportLayoutColumn(
            new ExportColumnDefinition("workday.ordinaryMinutes", "Ordinarias", ExportColumnFormat.HoursAndMinutes),
            ExportVocabulary.Field(ExportVocabulary.Workdays, "workday.ordinaryMinutes")!,
            Withheld: false);
        XlsxExportWriter.Cell(minutes, new DictionaryRow(new() { ["workday.ordinaryMinutes"] = -90 })).ShouldBe("-01:30");
        var whole = new ExportLayoutColumn(new ExportColumnDefinition("x", "X"), new ExportField("x", ExportFieldType.WholeNumber), Withheld: false);
        XlsxExportWriter.Cell(whole, new DictionaryRow(new() { ["x"] = (1L << 53) + 1 })).ShouldBe("9007199254740993");
        XlsxExportWriter.Cell(whole, new DictionaryRow(new() { ["x"] = 1L << 53 })).ShouldBe(1L << 53);
        XlsxExportWriter.Cell(whole, new DictionaryRow(new() { ["x"] = -7 })).ShouldBe(-7);
    }

    [Fact]
    public async Task The_rows_past_the_limit_of_a_sheet_fail_before_they_are_read()
    {
        var file = XlsxFile(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número"));
        DictionaryRow[] rows = [.. Enumerable.Range(1, 4).Select(static number => new DictionaryRow(new() { ["employee.number"] = $"E-{number}" }))];
        var layout = ExportLayout.For(file, includeSensitive: false);
        using var full = new MemoryStream();
        using var past = new MemoryStream();

        var count = await XlsxExportWriter.WriteAsync(full, layout, Async(rows[..3]), maxRows: 3, TestContext.Current.CancellationToken);
        var failure = await Should.ThrowAsync<ExportFileTooLargeException>(
            () => XlsxExportWriter.WriteAsync(past, layout, Async(rows), maxRows: 3, TestContext.Current.CancellationToken));

        count.ShouldBe(3);
        Xlsx.Read(full.ToArray()).Rows.Count.ShouldBe(4, "the header and the 3 rows");
        failure.Message.ShouldBe("The export file archivo has more than the 3 rows a sheet holds.");
        rows[3].Read.ShouldBeEmpty();
        XlsxExportWriter.MaxRows.ShouldBe(1_048_576 - 1, "a sheet holds 1,048,576 rows, the header included");
    }

    [Fact]
    public async Task It_writes_to_a_stream_that_cannot_seek_and_leaves_it_open()
    {
        var file = XlsxFile(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número"));
        await using var forwardOnly = new ForwardOnlyStream();

        await XlsxExportWriter.WriteAsync(
            forwardOnly,
            ExportLayout.For(file, includeSensitive: false),
            Async(new DictionaryRow(new() { ["employee.number"] = "E-1" })),
            TestContext.Current.CancellationToken);

        forwardOnly.Disposed.ShouldBeFalse();
        Xlsx.Read(forwardOnly.Bytes).Rows.Select(static cells => cells.Single().Value).ShouldBe(["Número", "E-1"]);
    }

    [Theory]
    [InlineData(ExportFileFormat.Csv)]
    [InlineData(ExportFileFormat.Pdf)]
    public async Task A_file_that_is_not_an_xlsx_is_not_written_as_one(ExportFileFormat format)
    {
        var file = XlsxFile(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número")) with { Format = format };

        await Should.ThrowAsync<InvalidOperationException>(() => Write(file, Async()));
    }

    [Fact]
    public async Task A_value_or_a_format_that_does_not_fit_its_field_fails_instead_of_being_written()
    {
        var date = XlsxFile(ExportVocabulary.Workdays, new ExportColumnDefinition("workday.date", "Fecha"));
        var yesNoDate = XlsxFile(ExportVocabulary.Workdays, new ExportColumnDefinition("workday.date", "Fecha", ExportColumnFormat.YesNo));

        await Should.ThrowAsync<InvalidOperationException>(() => Write(date, Async(new DictionaryRow(new() { ["workday.date"] = "2027-01-04" }))));
        await Should.ThrowAsync<InvalidOperationException>(() => Write(yesNoDate, Async()));
    }

    [Fact]
    public async Task Cancelling_stops_the_writing()
    {
        var file = XlsxFile(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número"));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var output = new MemoryStream();

        await Should.ThrowAsync<OperationCanceledException>(() => XlsxExportWriter.WriteAsync(
            output,
            ExportLayout.For(file, includeSensitive: false),
            Async(new DictionaryRow(new() { ["employee.number"] = "E-1" })),
            cancellation.Token));
    }

    private static ExportFileDefinition XlsxFile(string dataset, params ExportColumnDefinition[] columns) =>
        File(dataset, columns) with { Format = ExportFileFormat.Xlsx };

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    // The cells of the CSV of the same file and row, as the CSV writer writes them, without the guard's quotes (none of these rows has a separator).
    private static async Task<string[]> CsvCells(ExportFileDefinition file, DictionaryRow row)
    {
        using var output = new MemoryStream();
        await CsvExportWriter.WriteAsync(
            output, ExportLayout.For(file with { Format = ExportFileFormat.Csv, Separator = '\t' }, includeSensitive: false), Async(row), TestContext.Current.CancellationToken);
        var text = Encoding.UTF8.GetString(output.ToArray(), 3, (int)output.Length - 3);
        return text.Split("\r\n")[1].Split('\t');
    }

    private static Task<(byte[] Bytes, long Count)> Write(ExportFileDefinition file, IAsyncEnumerable<IExportRow> rows) =>
        Write(ExportLayout.For(file, includeSensitive: false), rows);

    private static async Task<(byte[] Bytes, long Count)> Write(ExportLayout layout, IAsyncEnumerable<IExportRow> rows)
    {
        using var output = new MemoryStream();
        var count = await XlsxExportWriter.WriteAsync(output, layout, rows, TestContext.Current.CancellationToken);
        return (output.ToArray(), count);
    }
}
