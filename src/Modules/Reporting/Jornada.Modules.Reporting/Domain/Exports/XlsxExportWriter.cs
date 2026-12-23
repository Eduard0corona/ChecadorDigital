using System.Globalization;
using System.Runtime.CompilerServices;
using Jornada.Modules.Platform.Contracts.Exports;
using MiniExcelLib;
using MiniExcelLib.Core.Attributes;
using MiniExcelLib.OpenXml;
using NodaTime;
using NodaTime.Text;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// Writes an XLSX file of an export (05 §11.4; D62: MiniExcel; BLK-F1-029 part 29h-1): one sheet named after the file of the template, a first row with
/// its headers, and a row per row of the data set, each cell with the type its field has where a spreadsheet has that type (RF-REP-012: "XLSX con tipos de
/// dato correctos (no texto)"). The rows are written as they are read, to a stream that only goes forward (the upload to Blob), which stays open.
/// </summary>
/// <remarks>
/// <para>
/// The cell of each kind of field, and its number format: a whole number, a decimal, minutes and yes or no as numbers and booleans; minutes in
/// <see cref="ExportColumnFormat.HoursAndMinutes"/> as a duration in <c>[h]:mm</c>; a date as a date in <c>yyyy-mm-dd</c> or, in
/// <see cref="ExportColumnFormat.DayMonthYear"/>, <c>dd/mm/yyyy</c> (the separators escaped, so no regional setting changes them). Everything else is
/// written as text, with the text of <see cref="ExportCellFormatter"/>, the same as the CSV: an instant (its offset has no place in a date of a spreadsheet,
/// and RF-AUT-002 CA1 asks for it), the flags, the references to the chain, yes or no in <see cref="ExportColumnFormat.YesNo"/> ("Sí", "No"), and the few
/// values a spreadsheet would change (negative minutes in <c>[h]:mm</c>, a date before 1 March 1900, a decimal of more than 15 significant digits, an
/// integer beyond 2⁵³).
/// </para>
/// <para>
/// A text a person wrote carries the guard of <see cref="FormulaGuard"/>, as in the CSV. No cell is ever written as a formula: MiniExcel writes every text
/// as an inline string. The headers are not guarded: the catalogue refuses a header that starts like a formula (<c>ExportTemplateParser</c>).
/// </para>
/// <para>
/// A table that is not of a template (the file of a report, BLK-F1-032 part 32j-1) goes the same way, its columns of a <see cref="TableCellKind"/>: a
/// number as a number in the general format, a date as a date in <c>yyyy-mm-dd</c>, and a text as a text, guarded when a person wrote it.
/// </para>
/// </remarks>
internal static class XlsxExportWriter
{
    /// <summary>The media type of an XLSX file.</summary>
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>The rows of data a sheet holds: 1,048,576 rows, the header included.</summary>
    public const long MaxRows = 1_048_575;

    /// <summary>The number format of a date (the format of ISO 8601, as the CSV).</summary>
    internal const string IsoDateFormat = "yyyy-mm-dd";

    /// <summary>The number format of a date in <see cref="ExportColumnFormat.DayMonthYear"/>, its separators escaped so they are always a slash.</summary>
    internal const string DayMonthYearFormat = @"dd\/mm\/yyyy";

    /// <summary>The number format of minutes in <see cref="ExportColumnFormat.HoursAndMinutes"/>: the hours without a limit (<c>25:00</c>), as the CSV.</summary>
    internal const string HoursAndMinutesFormat = @"[h]\:mm";

    /// <summary>The writes to the stream: the size of the buffer of the sheet.</summary>
    private const int BufferSize = 64 * 1024;

    /// <summary>The largest integer a cell keeps exactly (a cell is a double): 2⁵³.</summary>
    private const long MaxExactInteger = 1L << 53;

    /// <summary>
    /// The first date a spreadsheet writes as it is: before 1 March 1900, Excel counts 29 February 1900, a day that never was, and before 1900 it has no
    /// date at all.
    /// </summary>
    private static readonly LocalDate FirstDate = new(1900, 3, 1);

    /// <summary>Writes the header and <paramref name="rows"/> to <paramref name="output"/>, which stays open.</summary>
    /// <param name="output">Where to write; it only needs to go forward.</param>
    /// <param name="layout">The columns of the file, a file in <see cref="ExportFileFormat.Xlsx"/>.</param>
    /// <param name="rows">The rows, in the order of the file.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>How many rows it wrote, the header not counted.</returns>
    /// <exception cref="ExportFileTooLargeException">There are more rows than <see cref="MaxRows"/>.</exception>
    /// <exception cref="InvalidOperationException">The layout is not of an XLSX, or a value does not fit the kind of its field.</exception>
    public static Task<long> WriteAsync(Stream output, ExportLayout layout, IAsyncEnumerable<IExportRow> rows, CancellationToken cancellationToken) =>
        WriteAsync(output, layout, rows, MaxRows, cancellationToken);

    /// <summary>Writes the file with a lower limit of rows (the tests of the limit).</summary>
    /// <param name="output">Where to write; it only needs to go forward.</param>
    /// <param name="layout">The columns of the file, a file in <see cref="ExportFileFormat.Xlsx"/>.</param>
    /// <param name="rows">The rows, in the order of the file.</param>
    /// <param name="maxRows">The rows of data the sheet takes.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>How many rows it wrote, the header not counted.</returns>
    internal static Task<long> WriteAsync(
        Stream output,
        ExportLayout layout,
        IAsyncEnumerable<IExportRow> rows,
        long maxRows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);
        if (layout.File.Format != ExportFileFormat.Xlsx)
        {
            throw new InvalidOperationException($"The export file {layout.File.Name} is a {layout.File.Format}, not an XLSX.");
        }

        // The CSV checks the format of each cell as it formats it; a typed cell does not go through that text, so the columns are checked once, here.
        if (layout.Columns.FirstOrDefault(static column => !ExportVocabulary.Admits(column.Field.Type, column.Definition.Format)) is { } misfit)
        {
            throw new InvalidOperationException(
                $"The export field {misfit.Field.Key} of kind {misfit.Field.Type} does not admit the format {misfit.Definition.Format}.");
        }

        return ExportAsync(
            output, layout.File.Name, layout.Headers, [.. layout.Columns.Select(NumberFormat)], rows, (row, index) => Cell(layout.Columns[index], row), maxRows,
            cancellationToken);
    }

    /// <summary>
    /// Writes a table that is not of a template (the file of a report in the background, BLK-F1-032 part 32j-1) to <paramref name="output"/>, which stays
    /// open: one sheet named <paramref name="sheetName"/>, a first row with <paramref name="headers"/> and a row per row of <paramref name="rows"/>, each
    /// cell of the kind of its column (<see cref="TableCell"/>), with the filter, the frozen header, the guard against formulas and the limit of rows of the
    /// file of a template.
    /// </summary>
    /// <param name="output">Where to write; it only needs to go forward.</param>
    /// <param name="sheetName">The name of the sheet: at most 31 characters, none of <c>: \ / ? * [ ]</c>.</param>
    /// <param name="headers">The header row.</param>
    /// <param name="kinds">The kind of the cells of each column.</param>
    /// <param name="rows">The rows, each with a value for each header, read one at a time as they are written.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>How many rows it wrote, the header not counted.</returns>
    /// <exception cref="ExportFileTooLargeException">There are more rows than <see cref="MaxRows"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="kinds"/> or a row has not a value for each header.</exception>
    /// <exception cref="InvalidOperationException">A value does not fit the kind of its column.</exception>
    public static Task<long> WriteAsync(
        Stream output,
        string sheetName,
        IReadOnlyList<string> headers,
        IReadOnlyList<TableCellKind> kinds,
        IEnumerable<IReadOnlyList<object?>> rows,
        CancellationToken cancellationToken) =>
        WriteAsync(output, sheetName, headers, kinds, rows, MaxRows, cancellationToken);

    /// <summary>Writes the table with a lower limit of rows (the tests of the limit).</summary>
    /// <param name="output">Where to write; it only needs to go forward.</param>
    /// <param name="sheetName">The name of the sheet.</param>
    /// <param name="headers">The header row.</param>
    /// <param name="kinds">The kind of the cells of each column.</param>
    /// <param name="rows">The rows, each with a value for each header.</param>
    /// <param name="maxRows">The rows of data the sheet takes.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>How many rows it wrote, the header not counted.</returns>
    internal static Task<long> WriteAsync(
        Stream output,
        string sheetName,
        IReadOnlyList<string> headers,
        IReadOnlyList<TableCellKind> kinds,
        IEnumerable<IReadOnlyList<object?>> rows,
        long maxRows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);
        if (kinds.Count != headers.Count)
        {
            throw new ArgumentException("The table has a kind for each header.", nameof(kinds));
        }

        var shaped = rows.Select(row => row.Count == headers.Count
            ? row
            : throw new ArgumentException("Each row of the table has a value for each header.", nameof(rows)));
        return ExportAsync(
            output,
            sheetName,
            headers,
            [.. kinds.Select(NumberFormat)],
            shaped.ToAsyncEnumerable(),
            (row, index) => TableCell(kinds[index], row[index]),
            maxRows,
            cancellationToken);
    }

    /// <summary>The value of the cell of <paramref name="column"/> in <paramref name="row"/>, of the type MiniExcel writes as the cell of its kind.</summary>
    /// <param name="column">A column of the file.</param>
    /// <param name="row">A row of the data set of the file.</param>
    /// <returns>Null for no value (a withheld column, a value the row lacks); otherwise a number, a boolean, a date, a duration or a text.</returns>
    /// <exception cref="InvalidOperationException">The value does not fit the kind of the field.</exception>
    internal static object? Cell(ExportLayoutColumn column, IExportRow row)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(row);
        if (column.Withheld)
        {
            return null;
        }

        var format = column.Definition.Format;
        var value = row.Value(column.Field.Key);
        return (column.Field.Type, value) switch
        {
            (_, null) => null,
            (ExportFieldType.Text, string text) => FormulaGuard.Guard(text),
            (ExportFieldType.WholeNumber, int number) => number,
            (ExportFieldType.WholeNumber, long number) when number is >= -MaxExactInteger and <= MaxExactInteger => number,
            (ExportFieldType.DecimalNumber, decimal number) when (decimal)(double)number == number => number,
            (ExportFieldType.Minutes, int minutes) when format == ExportColumnFormat.Default => minutes,
            (ExportFieldType.Minutes, int minutes) when minutes >= 0 => TimeSpan.FromMinutes(minutes),
            (ExportFieldType.Date, LocalDate date) when date >= FirstDate => date.ToDateTimeUnspecified(),
            (ExportFieldType.Boolean, bool yes) when format == ExportColumnFormat.Default => yes,

            // What a cell of a spreadsheet cannot hold as the template says, and a value of another kind, which fails there.
            _ => ExportCellFormatter.Format(column.Field, format, value),
        };
    }

    /// <summary>The number format of the cells of <paramref name="column"/>; null for the general one.</summary>
    /// <param name="column">A column of the file.</param>
    internal static string? NumberFormat(ExportLayoutColumn column) => (column.Field.Type, column.Definition.Format) switch
    {
        (ExportFieldType.Date, ExportColumnFormat.DayMonthYear) => DayMonthYearFormat,
        (ExportFieldType.Date, _) => IsoDateFormat,
        (ExportFieldType.Minutes, ExportColumnFormat.HoursAndMinutes) => HoursAndMinutesFormat,
        _ => null,
    };

    /// <summary>
    /// The value of a cell of a table that is not of a template, of the type MiniExcel writes as the cell of its kind (BLK-F1-032 part 32j-1): a text as
    /// it is, a text a person wrote with the guard of <see cref="FormulaGuard"/>, a number as it is (MiniExcel writes a decimal with all its digits, the
    /// text of the CSV) and a date as a date, or as its text before 1 March 1900, as in the file of a template.
    /// </summary>
    /// <remarks>
    /// SUPUESTO: unlike the file of a template, a decimal of more than 15 significant digits stays a number: almost every rate of a report has 28 (a
    /// division in <see cref="decimal"/>), and a spreadsheet reads it with 15, as it reads the same value of the CSV.
    /// </remarks>
    /// <param name="kind">The kind of the column.</param>
    /// <param name="value">The value; null for none.</param>
    /// <returns>Null for no value; otherwise a number, a date or a text.</returns>
    /// <exception cref="InvalidOperationException">The value does not fit the kind of its column.</exception>
    internal static object? TableCell(TableCellKind kind, object? value) => (kind, value) switch
    {
        (_, null) => null,
        (TableCellKind.Text, string text) => text,
        (TableCellKind.PersonText, string text) => FormulaGuard.Guard(text),
        (TableCellKind.Number, int or long or decimal) => value,
        (TableCellKind.Date, LocalDate date) => date >= FirstDate ? date.ToDateTimeUnspecified() : LocalDatePattern.Iso.Format(date),
        _ => throw new InvalidOperationException($"A value of type {value.GetType().Name} does not fit a column of {kind}."),
    };

    /// <summary>The number format of the cells of a column of <paramref name="kind"/>; null for the general one.</summary>
    /// <param name="kind">The kind of the column.</param>
    internal static string? NumberFormat(TableCellKind kind) => kind == TableCellKind.Date ? IsoDateFormat : null;

    // The sheet of a template or of a table: the header row first (not MiniExcel's own, so a file without rows keeps its headers), then a row per row.
    private static async Task<long> ExportAsync<TRow>(
        Stream output,
        string sheetName,
        IReadOnlyList<string> headers,
        IReadOnlyList<string?> numberFormats,
        IAsyncEnumerable<TRow> rows,
        Func<TRow, int, object?> cell,
        long maxRows,
        CancellationToken cancellationToken)
    {
        // A key per column, so two headers or fields alike never share one; the order and the number format of each column go with its key.
        var keys = headers.Select(static (_, index) => string.Create(CultureInfo.InvariantCulture, $"c{index}")).ToArray();
        var configuration = new OpenXmlConfiguration
        {
            DynamicColumns =
            [
                .. keys.Select((key, index) => new DynamicExcelColumn(key) { Index = index, Format = numberFormats[index] }),
            ],
            BufferSize = BufferSize,
            AutoFilter = true,
            FreezeRowCount = 1,
        };
        var written = new Count();
        await MiniExcelV2.Exporters.GetOpenXmlExporter()
            .ExportAsync(
                output,
                Sheet(sheetName, headers, keys, rows, cell, maxRows, written, cancellationToken),
                printHeader: false,
                sheetName: sheetName,
                configuration: configuration,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        return written.Rows;
    }

    // The rows of the sheet as MiniExcel takes them: the headers, then each row, one at a time; the rows past the limit fail before they are read.
    private static async IAsyncEnumerable<IDictionary<string, object?>> Sheet<TRow>(
        string name,
        IReadOnlyList<string> headers,
        string[] keys,
        IAsyncEnumerable<TRow> rows,
        Func<TRow, int, object?> cell,
        long maxRows,
        Count written,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var header = new Dictionary<string, object?>(keys.Length, StringComparer.Ordinal);
        for (var index = 0; index < keys.Length; index++)
        {
            header[keys[index]] = headers[index];
        }

        yield return header;
        await foreach (var row in rows.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (written.Rows == maxRows)
            {
                throw new ExportFileTooLargeException(
                    string.Create(CultureInfo.InvariantCulture, $"The export file {name} has more than the {maxRows} rows a sheet holds."));
            }

            var cells = new Dictionary<string, object?>(keys.Length, StringComparer.Ordinal);
            for (var index = 0; index < keys.Length; index++)
            {
                cells[keys[index]] = cell(row, index);
            }

            written.Rows++;
            yield return cells;
        }
    }

    private sealed class Count
    {
        public long Rows { get; set; }
    }
}

/// <summary>A file of an export has more rows than its format holds (a sheet of a spreadsheet: <see cref="XlsxExportWriter.MaxRows"/>).</summary>
internal sealed class ExportFileTooLargeException : Exception
{
    /// <summary>Creates the exception.</summary>
    public ExportFileTooLargeException()
        : this("The export file has more rows than its format holds.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    public ExportFileTooLargeException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    /// <param name="message">The message, in English and without personal data.</param>
    /// <param name="innerException">The cause.</param>
    public ExportFileTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
