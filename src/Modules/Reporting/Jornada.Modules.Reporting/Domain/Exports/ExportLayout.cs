using Jornada.Modules.Platform.Contracts.Exports;

namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>A row of a data set of an export: the value of each key of <see cref="ExportVocabulary"/> it has.</summary>
internal interface IExportRow
{
    /// <summary>The value of <paramref name="key"/>, of the type <see cref="ExportCellFormatter"/> expects for its kind; null when the row has none.</summary>
    /// <param name="key">A key of the data set of the row.</param>
    object? Value(string key);
}

/// <summary>A column of a file, with its field and whether its value is withheld.</summary>
/// <param name="Definition">The column of the template.</param>
/// <param name="Field">Its field in the vocabulary.</param>
/// <param name="Withheld">
/// True for a sensitive field the request did not include (PRV-035, RF-AUT-002): the column stays, so the file has the shape of the template, but empty.
/// </param>
internal sealed record ExportLayoutColumn(ExportColumnDefinition Definition, ExportField Field, bool Withheld);

/// <summary>
/// The columns of a file of a template for one request, and the cells of each row (RN-242: the template says the columns, their order, their names and
/// their format, without code per template). The exact coordinates stay empty unless the request includes them with a justification (RF-AUT-002 CA2):
/// the value of a withheld column is never read, so its source does not even decrypt it.
/// </summary>
internal sealed class ExportLayout
{
    private ExportLayout(ExportFileDefinition file, IReadOnlyList<ExportLayoutColumn> columns)
    {
        File = file;
        Columns = columns;
        Headers = [.. columns.Select(static column => column.Definition.Header)];
    }

    /// <summary>The file of the template.</summary>
    public ExportFileDefinition File { get; }

    /// <summary>The columns, in the order of the template.</summary>
    public IReadOnlyList<ExportLayoutColumn> Columns { get; }

    /// <summary>The headers, in the order of the template.</summary>
    public IReadOnlyList<string> Headers { get; }

    /// <summary>The layout of <paramref name="file"/> for a request that includes the sensitive fields or not.</summary>
    /// <param name="file">A file of a template the catalogue validated.</param>
    /// <param name="includeSensitive">Whether the request includes the exact coordinates, with its justification already recorded.</param>
    /// <exception cref="InvalidOperationException">The file names a field this version of the vocabulary does not have.</exception>
    public static ExportLayout For(ExportFileDefinition file, bool includeSensitive)
    {
        ArgumentNullException.ThrowIfNull(file);
        var columns = file.Columns
            .Select(column => ExportVocabulary.Field(file.Dataset, column.Field) is { } field
                ? new ExportLayoutColumn(column, field, Withheld: field.Sensitive && !includeSensitive)
                : throw new InvalidOperationException($"The export file {file.Name} names the field {column.Field}, which the data set {file.Dataset} does not have."))
            .ToList();
        return new ExportLayout(file, columns);
    }

    /// <summary>The text of each cell of <paramref name="row"/>, in the order of the columns; empty for a withheld column or a value the row lacks.</summary>
    /// <param name="row">A row of the data set of the file.</param>
    public string[] Cells(IExportRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var cells = new string[Columns.Count];
        for (var index = 0; index < cells.Length; index++)
        {
            var column = Columns[index];
            cells[index] = column.Withheld
                ? string.Empty
                : ExportCellFormatter.Format(column.Field, column.Definition.Format, row.Value(column.Field.Key));
        }

        return cells;
    }
}
