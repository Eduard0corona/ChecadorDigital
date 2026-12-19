namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// The kind of the cells of a column of a table that is not of a template (the file of a report, BLK-F1-032 parts 32e-1 and 32j-1): what the CSV guards
/// against formulas and what the XLSX writes as a number or a date (<see cref="XlsxExportWriter"/>).
/// </summary>
internal enum TableCellKind
{
    /// <summary>A text of a fixed vocabulary or an identifier (a status, its abbreviation, <c>Sí</c>/<c>No</c>, an id), written as it is.</summary>
    Text,

    /// <summary>A text a person wrote (a name), with the guard of <see cref="FormulaGuard"/> in the CSV and in the XLSX.</summary>
    PersonText,

    /// <summary>A number: an <see cref="int"/>, a <see cref="long"/> or a <see cref="decimal"/>.</summary>
    Number,

    /// <summary>A date: a <see cref="NodaTime.LocalDate"/>.</summary>
    Date,
}
