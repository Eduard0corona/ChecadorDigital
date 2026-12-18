using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MiniExcelLib;
using MiniExcelLib.OpenXml;
using Shouldly;

namespace Jornada.Modules.Reporting.Tests.Exports;

/// <summary>
/// A cell of a sheet as its XML says it (ECMA-376 part 1, §18.3.1.4): its reference, its type (<c>t</c>), its value, the number format of its style and
/// whether it holds a formula.
/// </summary>
/// <param name="Reference">Its reference (<c>B2</c>).</param>
/// <param name="Type">Its type: <c>n</c> (or none) for a number, <c>b</c> for a boolean, <c>inlineStr</c>, <c>str</c> or <c>s</c> for a text.</param>
/// <param name="Value">Its value as the XML writes it (a number in invariant text, <c>1</c> or <c>0</c>, a text with its escapes undone); null for none.</param>
/// <param name="NumberFormat">The code of the custom number format of its style; null for the general one.</param>
/// <param name="Formula">Whether it has an <c>f</c>.</param>
internal sealed record XlsxCell(string Reference, string? Type, string? Value, string? NumberFormat, bool Formula)
{
    /// <summary>Whether it is a number (with no <c>t</c> or <c>t="n"</c>) and has a value.</summary>
    public bool IsNumber => Type is null or "n" && Value is not null;

    /// <summary>Whether it is a text.</summary>
    public bool IsText => Type is "inlineStr" or "str" or "s";

    /// <summary>
    /// Its value as the CSV writes the same value (<c>ExportCellFormatter</c>): a date in the format of its column, a duration in <c>hh:mm</c>, a boolean
    /// as <c>true</c> or <c>false</c>, a number as it is, a text as it is, and nothing as an empty text. Read from the XML, not with MiniExcel.
    /// </summary>
    public string AsCsvText()
    {
        if (Value is null)
        {
            return string.Empty;
        }

        if (Type == "b")
        {
            return Value switch
            {
                "1" => "true",
                "0" => "false",
                _ => throw new InvalidOperationException($"{Reference} is a boolean of value {Value}."),
            };
        }

        if (IsText)
        {
            return Value;
        }

        var number = double.Parse(Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        return NumberFormat switch
        {
            null => Value,
            "yyyy-mm-dd" => DateTime.FromOADate(number).ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture),
            @"dd\/mm\/yyyy" => DateTime.FromOADate(number).ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture),
            @"[h]\:mm" => HoursAndMinutes(checked((long)Math.Round(number * 24 * 60))),
            _ => throw new InvalidOperationException($"{Reference} has the number format {NumberFormat}, which the exports do not write."),
        };
    }

    private static string HoursAndMinutes(long minutes) => string.Create(CultureInfo.InvariantCulture, $"{minutes / 60:00}:{minutes % 60:00}");
}

/// <summary>The single sheet of an XLSX file of an export.</summary>
/// <param name="Name">The name of the sheet in the workbook.</param>
/// <param name="Rows">Its rows in order, each with its cells in order.</param>
/// <param name="Xml">The XML of the sheet, as it is in the file.</param>
internal sealed record XlsxSheet(string Name, IReadOnlyList<IReadOnlyList<XlsxCell>> Rows, string Xml);

/// <summary>An XLSX file read from its bytes as a third party reads it: the ZIP, the workbook, the sheet and the styles, without MiniExcel.</summary>
internal static partial class Xlsx
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>The sheet of <paramref name="bytes"/>, which must hold exactly one.</summary>
    /// <param name="bytes">The bytes of the file.</param>
    public static XlsxSheet Read(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var workbook = Document(zip, "xl/workbook.xml");
        var name = workbook.Descendants(Main + "sheet").ShouldHaveSingleItem().Attribute("name")!.Value;
        zip.Entries.Count(static entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal) && entry.FullName.EndsWith(".xml", StringComparison.Ordinal))
            .ShouldBe(1, "one sheet");

        var styles = Document(zip, "xl/styles.xml");
        var formats = styles.Descendants(Main + "numFmt")
            .ToDictionary(static format => format.Attribute("numFmtId")!.Value, static format => format.Attribute("formatCode")!.Value, StringComparer.Ordinal);
        var cellFormats = styles.Descendants(Main + "cellXfs").Single().Elements(Main + "xf")
            .Select(xf => xf.Attribute("numFmtId")?.Value is { } id && formats.TryGetValue(id, out var code) ? code : null)
            .ToList();

        var xml = Text(zip, "xl/worksheets/sheet1.xml");
        var sheet = XDocument.Parse(xml);
        List<IReadOnlyList<XlsxCell>> rows = [];
        foreach (var row in sheet.Descendants(Main + "sheetData").Single().Elements(Main + "row"))
        {
            rows.Add(
            [
                .. row.Elements(Main + "c").Select(cell => new XlsxCell(
                    cell.Attribute("r")!.Value,
                    cell.Attribute("t")?.Value,
                    Value(cell),
                    cell.Attribute("s")?.Value is { } style ? cellFormats[int.Parse(style, CultureInfo.InvariantCulture)] : null,
                    cell.Element(Main + "f") is not null)),
            ]);
        }

        return new XlsxSheet(name, rows, xml);
    }

    /// <summary>The rows of the sheet as MiniExcel reads them back: a value per column letter, of the type MiniExcel gives it.</summary>
    /// <param name="bytes">The bytes of the file.</param>
    public static List<IDictionary<string, object?>> ReadWithMiniExcel(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return [.. MiniExcelV2.Importers.GetOpenXmlImporter().Query(stream, hasHeaderRow: false).Cast<IDictionary<string, object?>>()];
    }

    /// <summary>Undoes the escapes of a text of OOXML (ST_Xstring, <c>_xHHHH_</c>), as a spreadsheet reads it.</summary>
    /// <param name="text">The text as the XML holds it.</param>
    public static string Unescape(string text) =>
        Escape().Replace(text, static match => ((char)int.Parse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString());

    private static string? Value(XElement cell) => cell.Attribute("t")?.Value switch
    {
        "inlineStr" => cell.Element(Main + "is") is { } inline ? Unescape(string.Concat(inline.Descendants(Main + "t").Select(static text => text.Value))) : null,
        _ => cell.Element(Main + "v")?.Value is { Length: > 0 } value ? value : null,
    };

    private static XDocument Document(ZipArchive zip, string path) => XDocument.Parse(Text(zip, path));

    private static string Text(ZipArchive zip, string path)
    {
        using var reader = new StreamReader(zip.GetEntry(path).ShouldNotBeNull(path).Open());
        return reader.ReadToEnd();
    }

    [GeneratedRegex("_x([0-9A-Fa-f]{4})_")]
    private static partial Regex Escape();
}
