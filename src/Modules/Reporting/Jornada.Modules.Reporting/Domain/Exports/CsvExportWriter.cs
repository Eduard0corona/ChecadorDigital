using System.Text;
using Jornada.Modules.Platform.Contracts.Exports;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// Writes a CSV file of an export (05 §11.4): UTF-8 with BOM, so a spreadsheet opens the accents right; lines ended in CR LF; a header line with the
/// headers of the template; and each cell quoted as RFC 4180 says when it has the separator, a quote or a line break.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-029 part 29a): a text cell that starts like a formula (<c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a carriage return)
/// gets a leading apostrophe, so a spreadsheet that opens the file shows it instead of running it (OWASP CSV injection). Only text: a negative coordinate
/// or a number is written as it is. The file the package hashes is the one written, so the evidence of integrity covers it as it is.
/// </remarks>
internal static class CsvExportWriter
{
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    /// <summary>Writes the header and <paramref name="rows"/> to <paramref name="output"/>, which stays open.</summary>
    /// <param name="output">Where to write; the BOM goes first when nothing was written to it.</param>
    /// <param name="layout">The columns of the file; its separator is the one of the template.</param>
    /// <param name="rows">The rows, in the order of the file.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>How many rows it wrote, the header not counted.</returns>
    public static async Task<long> WriteAsync(Stream output, ExportLayout layout, IAsyncEnumerable<IExportRow> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(rows);
        if (layout.File.Format != ExportFileFormat.Csv)
        {
            throw new InvalidOperationException($"The export file {layout.File.Name} is a {layout.File.Format}, not a CSV.");
        }

        var separator = layout.File.Separator;
        var line = new StringBuilder();
        long count = 0;
        var writer = new StreamWriter(output, Utf8WithBom, bufferSize: 64 * 1024, leaveOpen: true);
        await using (writer.ConfigureAwait(false))
        {
            AppendLine(line, layout.Headers, separator, guarded: null);
            await writer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
            var guarded = layout.Columns.Select(static column => column.Field.Type == ExportFieldType.Text).ToArray();
            await foreach (var row in rows.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                AppendLine(line.Clear(), layout.Cells(row), separator, guarded);
                await writer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
                count++;
            }

            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        return count;
    }

    /// <summary>
    /// Writes a table that is not of a template (the export of a report on screen, BLK-F1-032 part 32e-1) to <paramref name="output"/>, which stays open:
    /// the same BOM, line ends, quotes and guard against formulas as <see cref="WriteAsync(Stream, ExportLayout, IAsyncEnumerable{IExportRow}, CancellationToken)"/>.
    /// </summary>
    /// <param name="output">Where to write; the BOM goes first when nothing was written to it.</param>
    /// <param name="separator">The separator of the cells.</param>
    /// <param name="headers">The header line.</param>
    /// <param name="text">For each column, whether it holds text a person wrote (a name), guarded against formulas.</param>
    /// <param name="rows">The rows, each with a cell for each header.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>How many rows it wrote, the header not counted.</returns>
    /// <exception cref="ArgumentException">A row or <paramref name="text"/> has not a cell for each header.</exception>
    public static async Task<long> WriteAsync(
        Stream output,
        char separator,
        IReadOnlyList<string> headers,
        IReadOnlyList<bool> text,
        IEnumerable<IReadOnlyList<string>> rows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(rows);
        if (text.Count != headers.Count)
        {
            throw new ArgumentException("The table has a guard for each header.", nameof(text));
        }

        var guarded = text.ToArray();
        var line = new StringBuilder();
        long count = 0;
        var writer = new StreamWriter(output, Utf8WithBom, bufferSize: 64 * 1024, leaveOpen: true);
        await using (writer.ConfigureAwait(false))
        {
            AppendLine(line, headers, separator, guarded: null);
            await writer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
            foreach (var row in rows)
            {
                if (row.Count != headers.Count)
                {
                    throw new ArgumentException("Each row of the table has a cell for each header.", nameof(rows));
                }

                AppendLine(line.Clear(), row, separator, guarded);
                await writer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
                count++;
            }

            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        return count;
    }

    /// <summary>
    /// Writes a table that is not of a template and whose rows are read as they are written (<c>datos/correcciones.csv</c> of the package for the authority,
    /// BLK-F1-030 part 30e) to <paramref name="output"/>, which stays open: the same BOM, line ends, quotes and guard against formulas as
    /// <see cref="WriteAsync(Stream, char, IReadOnlyList{string}, IReadOnlyList{bool}, IEnumerable{IReadOnlyList{string}}, CancellationToken)"/>.
    /// </summary>
    /// <param name="output">Where to write; the BOM goes first when nothing was written to it.</param>
    /// <param name="separator">The separator of the cells.</param>
    /// <param name="headers">The header line.</param>
    /// <param name="text">For each column, whether it holds text a person wrote, guarded against formulas.</param>
    /// <param name="rows">The rows, each with a cell for each header.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <returns>How many rows it wrote, the header not counted.</returns>
    /// <exception cref="ArgumentException">A row or <paramref name="text"/> has not a cell for each header.</exception>
    public static async Task<long> WriteAsync(
        Stream output,
        char separator,
        IReadOnlyList<string> headers,
        IReadOnlyList<bool> text,
        IAsyncEnumerable<IReadOnlyList<string>> rows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(rows);
        if (text.Count != headers.Count)
        {
            throw new ArgumentException("The table has a guard for each header.", nameof(text));
        }

        var guarded = text.ToArray();
        var line = new StringBuilder();
        long count = 0;
        var writer = new StreamWriter(output, Utf8WithBom, bufferSize: 64 * 1024, leaveOpen: true);
        await using (writer.ConfigureAwait(false))
        {
            AppendLine(line, headers, separator, guarded: null);
            await writer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
            await foreach (var row in rows.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                if (row.Count != headers.Count)
                {
                    throw new ArgumentException("Each row of the table has a cell for each header.", nameof(rows));
                }

                AppendLine(line.Clear(), row, separator, guarded);
                await writer.WriteAsync(line, cancellationToken).ConfigureAwait(false);
                count++;
            }

            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        return count;
    }

    /// <summary>The text of a cell as it goes in the file, guarded against formulas when <paramref name="guard"/> and quoted when it must be.</summary>
    internal static string Cell(string value, char separator, bool guard)
    {
        if (guard && value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny([separator, '"', '\r', '\n']) < 0 ? value : "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    private static void AppendLine(StringBuilder line, IReadOnlyList<string> cells, char separator, bool[]? guarded)
    {
        for (var index = 0; index < cells.Count; index++)
        {
            if (index > 0)
            {
                line.Append(separator);
            }

            line.Append(Cell(cells[index], separator, guarded?[index] ?? false));
        }

        line.Append("\r\n");
    }
}
