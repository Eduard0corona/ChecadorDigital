namespace Jornada.Modules.Platform.Contracts.Exports;

/// <summary>The kind of file a template produces (RF-AUT-006: "formato de archivo").</summary>
public enum ExportFileFormat
{
    /// <summary>Text separated by a character, UTF-8 with BOM (05 §11.4).</summary>
    Csv,

    /// <summary>A spreadsheet, one sheet named after the file.</summary>
    Xlsx,

    /// <summary>A readable document with a title.</summary>
    Pdf,
}

/// <summary>How a column writes its value, among those its kind admits (<see cref="ExportVocabulary.Admits"/>).</summary>
public enum ExportColumnFormat
{
    /// <summary>The format of the kind: minutes as a whole number, dates <c>yyyy-MM-dd</c>, yes or no as <c>true</c> and <c>false</c>.</summary>
    Default,

    /// <summary>Minutes as hours and minutes (<c>08:30</c>, <c>25:00</c>), template token <c>hh:mm</c>.</summary>
    HoursAndMinutes,

    /// <summary>Dates as day, month and year (<c>31/01/2027</c>), template token <c>dd/MM/yyyy</c>.</summary>
    DayMonthYear,

    /// <summary>Yes or no as <c>Sí</c> and <c>No</c>, template token <c>si-no</c>.</summary>
    YesNo,
}

/// <summary>
/// A version of an authority export template, already validated against <see cref="ExportVocabulary"/> (RN-242, RF-AUT-006): the files of the package,
/// and for each its data set, its format and its columns in order with their headers. The platform keeps it as <c>DefinitionJson</c> with the shape
/// <see cref="Schema"/>; the generator of Reporting receives it parsed and fills it without code per template.
/// </summary>
/// <param name="Files">The files, in the order of the package; their names are distinct.</param>
public sealed record ExportTemplateDefinition(IReadOnlyList<ExportFileDefinition> Files)
{
    /// <summary>The shape of <c>DefinitionJson</c> this record reads; a new shape gets a new name, never a change of this one.</summary>
    public const string Schema = "jornada-export-template/v1";
}

/// <summary>A file of a template.</summary>
/// <param name="Name">Its name without extension: lowercase letters, digits and hyphens, at most 31 (it is also the name of the sheet of a spreadsheet).</param>
/// <param name="Dataset">Its data set, one of <see cref="ExportVocabulary.Datasets"/>.</param>
/// <param name="Format">Its kind of file.</param>
/// <param name="Separator">The separator of a CSV (<c>,</c> by default, <c>;</c>, tab or <c>|</c>); a comma for the other formats, which ignore it.</param>
/// <param name="Title">The title of a PDF; null for the other formats, which do not have one.</param>
/// <param name="Columns">The columns, in order.</param>
public sealed record ExportFileDefinition(
    string Name,
    string Dataset,
    ExportFileFormat Format,
    char Separator,
    string? Title,
    IReadOnlyList<ExportColumnDefinition> Columns);

/// <summary>A column of a file.</summary>
/// <param name="Field">The key of its field in <see cref="ExportVocabulary"/>, of the data set of the file.</param>
/// <param name="Header">Its header, unique in the file.</param>
/// <param name="Format">How it writes its value.</param>
public sealed record ExportColumnDefinition(string Field, string Header, ExportColumnFormat Format = ExportColumnFormat.Default);
