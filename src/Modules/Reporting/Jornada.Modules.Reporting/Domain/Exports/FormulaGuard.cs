namespace Jornada.Modules.Reporting.Domain.Exports;

/// <summary>
/// The guard of a text cell against formulas, the same in every file of an export that a spreadsheet opens (OWASP CSV injection): a text that starts
/// like a formula (<c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, a tab or a carriage return) gets a leading apostrophe, so the spreadsheet shows it instead of
/// running it.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> of BLK-F1-029 part 29a, kept for the XLSX of part 29h-1: only text a person wrote is guarded (a name, a folio); a number, a date or a
/// negative coordinate is written as it is. In an XLSX the text already goes as a string cell, never as a formula; it carries the same apostrophe all the
/// same, so a CSV and an XLSX of the same template say the same thing and a text copied out of the sheet stays inert.
/// </remarks>
internal static class FormulaGuard
{
    /// <summary>Whether <paramref name="text"/> starts like a formula.</summary>
    /// <param name="text">The text of a cell.</param>
    public static bool StartsLikeFormula(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r';
    }

    /// <summary><paramref name="text"/> with a leading apostrophe when it starts like a formula; otherwise as it is.</summary>
    /// <param name="text">The text of a cell.</param>
    public static string Guard(string text) => StartsLikeFormula(text) ? "'" + text : text;
}
