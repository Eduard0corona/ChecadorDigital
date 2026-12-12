using System.Text;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Reporting.Domain.Exports;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Exports.ExportRows;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>The CSV of an export (05 §11.4): UTF-8 with BOM, CR LF, quoted as RFC 4180 says, and a text that starts like a formula is not run.</summary>
public sealed class CsvExportWriterTests
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    [Fact]
    public async Task A_file_of_workdays_is_utf8_with_bom_with_its_header_and_each_start_and_end_in_iso_8601_with_offset()
    {
        var file = File(
            ExportVocabulary.Workdays,
            new ExportColumnDefinition("employee.name", "Nombre"),
            new ExportColumnDefinition("workday.date", "Fecha"),
            new ExportColumnDefinition("workday.start", "Inicio"),
            new ExportColumnDefinition("workday.end", "Fin"),
            new ExportColumnDefinition("workday.flags", "Banderas"));
        var rows = Async(
            Workday("José Núñez", new LocalDate(2027, 1, 4), Instant.FromUtc(2027, 1, 4, 15, 0), Instant.FromUtc(2027, 1, 4, 23, 30), ["MissingPunch"]),
            Workday("Ana Pérez", new LocalDate(2027, 1, 5), Instant.FromUtc(2027, 1, 5, 15, 0), null, []));

        var (bytes, count) = await Write(file, rows);

        count.ShouldBe(2);
        bytes.Take(3).ShouldBe(Bom);
        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).ShouldBe(
            "Nombre,Fecha,Inicio,Fin,Banderas\r\n"
            + "José Núñez,2027-01-04,2027-01-04T09:00:00-06:00,2027-01-04T17:30:00-06:00,MissingPunch\r\n"
            + "Ana Pérez,2027-01-05,2027-01-05T09:00:00-06:00,,\r\n");
    }

    [Fact]
    public async Task A_file_without_rows_has_its_bom_and_its_header()
    {
        var (bytes, count) = await Write(File(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número")), Async());

        count.ShouldBe(0);
        bytes.ShouldBe([.. Bom, .. Encoding.UTF8.GetBytes("Número\r\n")]);
    }

    [Theory]
    [InlineData("Pérez, Ana", ',', "\"Pérez, Ana\"")]
    [InlineData("Pérez, Ana", ';', "Pérez, Ana")]
    [InlineData("Pérez; Ana", ';', "\"Pérez; Ana\"")]
    [InlineData("Pérez|Ana", '|', "\"Pérez|Ana\"")]
    [InlineData("Pérez\tAna", '\t', "\"Pérez\tAna\"")]
    [InlineData("Ana \"la jefa\"", ',', "\"Ana \"\"la jefa\"\"\"")]
    [InlineData("Ana\nPérez", ',', "\"Ana\nPérez\"")]
    [InlineData("Ana\rPérez", ',', "\"Ana\rPérez\"")]
    [InlineData("", ',', "")]
    [InlineData(" Ana ", ',', " Ana ")]
    public void A_cell_is_quoted_only_when_it_has_the_separator_a_quote_or_a_line_break(string value, char separator, string cell) =>
        CsvExportWriter.Cell(value, separator, guard: true).ShouldBe(cell);

    [Theory]
    [InlineData("=HYPERLINK(\"http://x\")", "\"'=HYPERLINK(\"\"http://x\"\")\"")]
    [InlineData("+52 81 1234", "'+52 81 1234")]
    [InlineData("-Ana", "'-Ana")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tAna", "'\tAna")]
    [InlineData("\rAna", "\"'\rAna\"")]
    [InlineData("Ana=1", "Ana=1")]
    public void A_text_that_starts_like_a_formula_gets_an_apostrophe_before_it_is_quoted(string value, string cell) =>
        CsvExportWriter.Cell(value, ',', guard: true).ShouldBe(cell);

    [Fact]
    public async Task Only_text_is_guarded_so_a_negative_coordinate_is_written_as_it_is()
    {
        var file = File(
            ExportVocabulary.Punches,
            new ExportColumnDefinition("punch.folio", "Folio"),
            new ExportColumnDefinition("punch.longitude", "Longitud"),
            new ExportColumnDefinition("employee.name", "Nombre"));
        var row = new DictionaryRow(new() { ["punch.folio"] = "P-1", ["punch.longitude"] = -100.3161126m, ["employee.name"] = "=1+1" });
        var layout = ExportLayout.For(file, includeSensitive: true);

        var (bytes, _) = await Write(layout, Async(row));

        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).ShouldBe("Folio,Longitud,Nombre\r\nP-1,-100.3161126,'=1+1\r\n");
    }

    [Fact]
    public async Task The_separator_is_the_one_of_the_template_and_a_header_with_it_is_quoted()
    {
        var file = File(ExportVocabulary.Workdays, new ExportColumnDefinition("employee.number", "Número; clave"), new ExportColumnDefinition("workday.exempt", "Exento"))
            with { Separator = ';' };
        var row = new DictionaryRow(new() { ["employee.number"] = "E-1", ["workday.exempt"] = false });

        var (bytes, _) = await Write(file, Async(row));

        Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).ShouldBe("\"Número; clave\";Exento\r\nE-1;false\r\n");
    }

    [Fact]
    public async Task The_references_to_the_chain_are_not_guarded_and_a_list_of_them_is_quoted_when_the_separator_is_the_vertical_bar()
    {
        byte[] first = [.. Enumerable.Range(0, 32).Select(static value => (byte)value)];
        byte[] second = [.. Enumerable.Range(0xe0, 32).Select(static value => (byte)value)];
        var hex = (Convert.ToHexStringLower(first), Convert.ToHexStringLower(second));
        var file = File(
            ExportVocabulary.Workdays,
            new ExportColumnDefinition("employee.number", "Número"),
            new ExportColumnDefinition(ExportVocabulary.WorkdayEntryHashes, "Hashes"));
        var row = new DictionaryRow(new()
        {
            ["employee.number"] = "E-1",
            [ExportVocabulary.WorkdayEntryHashes] = (IReadOnlyList<ReadOnlyMemory<byte>>)[first, second],
        });

        var (comma, _) = await Write(file, Async(row));
        var (bar, _) = await Write(file with { Separator = '|' }, Async(row));

        // 31c-2 reads the cell with RFC 4180 and splits it at the vertical bar (SUPUESTO 60 of the BLK-F1-031 note), whatever the separator of the file.
        Encoding.UTF8.GetString(comma, 3, comma.Length - 3).ShouldBe($"Número,Hashes\r\nE-1,{hex.Item1}|{hex.Item2}\r\n");
        Encoding.UTF8.GetString(bar, 3, bar.Length - 3).ShouldBe($"Número|Hashes\r\nE-1|\"{hex.Item1}|{hex.Item2}\"\r\n");
    }

    [Fact]
    public async Task It_writes_to_a_stream_that_cannot_seek_and_leaves_it_open()
    {
        var file = File(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número"));
        using var target = new MemoryStream();
        await using var forwardOnly = new ForwardOnlyStream(target);

        await CsvExportWriter.WriteAsync(forwardOnly, ExportLayout.For(file, includeSensitive: false), Async(), TestContext.Current.CancellationToken);

        forwardOnly.Disposed.ShouldBeFalse();
        target.ToArray().ShouldBe([.. Bom, .. Encoding.UTF8.GetBytes("Número\r\n")]);
    }

    [Theory]
    [InlineData(ExportFileFormat.Xlsx)]
    [InlineData(ExportFileFormat.Pdf)]
    public async Task A_file_that_is_not_a_csv_is_not_written_as_one(ExportFileFormat format)
    {
        var file = File(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número")) with { Format = format };

        await Should.ThrowAsync<InvalidOperationException>(() => Write(file, Async()));
    }

    [Fact]
    public async Task Cancelling_stops_the_writing()
    {
        var file = File(ExportVocabulary.Employees, new ExportColumnDefinition("employee.number", "Número"));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        using var output = new MemoryStream();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            CsvExportWriter.WriteAsync(output, ExportLayout.For(file, includeSensitive: false), Async(new DictionaryRow(new() { ["employee.number"] = "E-1" })), cancellation.Token));
    }

    private static DictionaryRow Workday(string name, LocalDate date, Instant start, Instant? end, string[] flags) => new(new()
    {
        ["employee.name"] = name,
        ["workday.date"] = date,
        ["workday.start"] = start.InZone(MexicoCity),
        ["workday.end"] = end?.InZone(MexicoCity),
        ["workday.flags"] = flags,
    });

    private static Task<(byte[] Bytes, long Count)> Write(ExportFileDefinition file, IAsyncEnumerable<IExportRow> rows) =>
        Write(ExportLayout.For(file, includeSensitive: false), rows);

    private static async Task<(byte[] Bytes, long Count)> Write(ExportLayout layout, IAsyncEnumerable<IExportRow> rows)
    {
        using var output = new MemoryStream();
        var count = await CsvExportWriter.WriteAsync(output, layout, rows, TestContext.Current.CancellationToken);
        return (output.ToArray(), count);
    }

    /// <summary>A stream like the upload of a blob: it only writes forward and says whether it was disposed.</summary>
    private sealed class ForwardOnlyStream(Stream inner) : Stream
    {
        public bool Disposed { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
