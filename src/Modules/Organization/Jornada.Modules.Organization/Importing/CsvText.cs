using System.Globalization;
using System.Text;

namespace Jornada.Modules.Organization.Importing;

/// <summary>A problem with the whole file of an import, before any row: its code (PascalCase, stable) and the message for human resources.</summary>
/// <param name="Code">The stable code the clients decide on.</param>
/// <param name="Message">What human resources read (es-MX), without any value of the file.</param>
internal sealed record ImportFileProblem(string Code, string Message);

/// <summary>A record of a CSV file: its row as a spreadsheet numbers it (the header is row 1) and its fields as they were written.</summary>
/// <param name="RowNumber">The row of the record in the spreadsheet: a quoted field with line breaks is still one row.</param>
/// <param name="Fields">The fields, unquoted.</param>
internal sealed record CsvRecord(int RowNumber, IReadOnlyList<string> Fields);

/// <summary>A CSV file read as text: the separator found in its header, the encoding it came in, the header and the records after it.</summary>
/// <param name="Separator">The separator: a comma, a semicolon (Excel in Spanish) or a tab (Excel's "Unicode text").</param>
/// <param name="EncodingName">The encoding: <c>utf-8</c>, <c>utf-16</c> or <c>windows-1252</c>.</param>
/// <param name="Header">The fields of the first row.</param>
/// <param name="Records">The non-blank rows after the header, at most <see cref="ImportLimits.MaxRows"/>.</param>
internal sealed record CsvDocument(char Separator, string EncodingName, IReadOnlyList<string> Header, IReadOnlyList<CsvRecord> Records);

/// <summary>The limits of a file of an import (07 §1: up to 20,000 rows and 20 MB; RF-ADM-007).</summary>
internal static class ImportLimits
{
    /// <summary>The rows of data after the header.</summary>
    public const int MaxRows = 20_000;

    /// <summary>The size of the file in bytes.</summary>
    public const int MaxBytes = 20 * 1024 * 1024;
}

/// <summary>
/// Reads the text of a CSV file as human resources export it from a spreadsheet (UX-079: "detección de codificación y separador"): RFC 4180 with the
/// separator of its header and the encoding of its bytes. It never interprets a value: that is the reader of each kind of import.
/// </summary>
internal static class CsvText
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The code page of Excel on Windows in Spanish when it saves "CSV (delimitado por comas)", in the box of .NET.</summary>
    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)
        ?? throw new InvalidOperationException("The code page 1252 is part of .NET.");

    /// <summary>The document of the bytes of a file, or the problem that stops it from being read.</summary>
    public static (CsvDocument? Document, ImportFileProblem? Problem) Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > ImportLimits.MaxBytes)
        {
            return (null, new ImportFileProblem("ImportFileTooLarge", $"El archivo pasa de {ImportLimits.MaxBytes / (1024 * 1024)} MB: divídelo en varios."));
        }

        var (text, encoding) = Decode(bytes);
        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return (null, new ImportFileProblem("ImportFileNotText", "El archivo no es un CSV de texto: guárdalo desde tu hoja de cálculo como CSV."));
        }

        var separator = SeparatorOf(text);
        List<string>? header = null;
        List<CsvRecord> records = [];
        var problem = Records(text, separator, (row, fields) =>
        {
            if (header is null)
            {
                header = fields;
                return null;
            }

            if (fields is [{ Length: 0 }] || fields.TrueForAll(static field => field.Length == 0))
            {
                return null;
            }

            if (records.Count == ImportLimits.MaxRows)
            {
                return new ImportFileProblem(
                    "ImportTooManyRows",
                    $"El archivo pasa de {ImportLimits.MaxRows.ToString("N0", CultureInfo.InvariantCulture)} filas de datos: divídelo en varios.");
            }

            records.Add(new CsvRecord(row, fields));
            return null;
        });

        if (problem is not null)
        {
            return (null, problem);
        }

        return header is null || (header is [{ Length: 0 }] && records.Count == 0)
            ? (null, new ImportFileProblem("ImportFileEmpty", "El archivo está vacío: la primera fila lleva los nombres de las columnas."))
            : (new CsvDocument(separator, encoding, header, records), null);
    }

    /// <summary>
    /// The text of the bytes: UTF-8 or UTF-16 by their byte order mark; without one, UTF-8 when the bytes are valid UTF-8, and Windows-1252 otherwise
    /// (Excel in Spanish saves its CSV in that code page, and its accents are not valid UTF-8).
    /// </summary>
    internal static (string Text, string EncodingName) Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return (Encoding.UTF8.GetString(bytes[3..]), "utf-8");
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return (Encoding.Unicode.GetString(bytes[2..]), "utf-16");
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return (Encoding.BigEndianUnicode.GetString(bytes[2..]), "utf-16");
        }

        try
        {
            return (StrictUtf8.GetString(bytes), "utf-8");
        }
        catch (DecoderFallbackException)
        {
            return (Windows1252.GetString(bytes), "windows-1252");
        }
    }

    /// <summary>The separator of the first row: the most frequent of comma, semicolon and tab outside quotes; a comma when there is none.</summary>
    internal static char SeparatorOf(string text)
    {
        int commas = 0, semicolons = 0, tabs = 0;
        var quoted = false;
        foreach (var character in text)
        {
            if (character == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && character is '\r' or '\n')
            {
                break;
            }
            else if (!quoted)
            {
                commas += character == ',' ? 1 : 0;
                semicolons += character == ';' ? 1 : 0;
                tabs += character == '\t' ? 1 : 0;
            }
        }

        return semicolons > commas && semicolons >= tabs ? ';' : tabs > commas && tabs > semicolons ? '\t' : ',';
    }

    /// <summary>
    /// Splits the text in records (RFC 4180): fields between quotes may hold separators, line breaks and doubled quotes; a record ends at CR, LF or CRLF
    /// outside quotes. Each record goes to <paramref name="onRecord"/> with its row (1 for the first); the first problem it answers, or a quote that never
    /// closes, stops the reading.
    /// </summary>
    internal static ImportFileProblem? Records(string text, char separator, Func<int, List<string>, ImportFileProblem?> onRecord)
    {
        var field = new StringBuilder();
        List<string> fields = [];
        var row = 1;
        var quoted = false;
        var startedQuoted = false;
        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"' && index + 1 < text.Length && text[index + 1] == '"')
                {
                    field.Append('"');
                    index += 2;
                    continue;
                }

                if (character == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(character);
                }

                index++;
                continue;
            }

            if (character == '"' && field.Length == 0 && !startedQuoted)
            {
                quoted = true;
                startedQuoted = true;
            }
            else if (character == separator)
            {
                fields.Add(field.ToString());
                field.Clear();
                startedQuoted = false;
            }
            else if (character is '\r' or '\n')
            {
                fields.Add(field.ToString());
                if (onRecord(row, fields) is { } problem)
                {
                    return problem;
                }

                fields = [];
                field.Clear();
                startedQuoted = false;
                row++;
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }
            }
            else
            {
                field.Append(character);
            }

            index++;
        }

        if (quoted)
        {
            return new ImportFileProblem(
                "ImportFileMalformed", $"Unas comillas que abren en la fila {row} nunca cierran: revisa esa fila o guarda el archivo otra vez como CSV.");
        }

        if (field.Length > 0 || fields.Count > 0 || startedQuoted)
        {
            fields.Add(field.ToString());
            return onRecord(row, fields);
        }

        return null;
    }
}
