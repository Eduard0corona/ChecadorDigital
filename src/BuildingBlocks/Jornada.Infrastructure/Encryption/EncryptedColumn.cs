using System.Text.RegularExpressions;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// A column whose values <see cref="IFieldEncryptor"/> encrypts (06 §6), named as the database knows it. Its name goes into the AAD of every value, with
/// the tenant and the row: a value copied to another column, row or tenant no longer decrypts.
/// </summary>
public sealed partial record EncryptedColumn
{
    /// <summary>Names the column.</summary>
    /// <param name="schema">The schema of its table (<c>org</c>).</param>
    /// <param name="table">Its table (<c>Employee</c>).</param>
    /// <param name="column">The column itself (<c>CurpCipher</c>).</param>
    public EncryptedColumn(string schema, string table, string column)
    {
        Schema = Identifier(schema, nameof(schema));
        Table = Identifier(table, nameof(table));
        Column = Identifier(column, nameof(column));
    }

    /// <summary>The schema of the table.</summary>
    public string Schema { get; }

    /// <summary>The table.</summary>
    public string Table { get; }

    /// <summary>The column.</summary>
    public string Column { get; }

    /// <summary>The part of the AAD that names the column: <c>esquema.tabla|columna</c> (06 §6).</summary>
    internal string AadName => $"{Schema}.{Table}|{Column}";

    /// <summary>Identifiers of SQL Server without quoting: they never carry the separators of the AAD.</summary>
    internal static string Identifier(string value, string parameter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameter);
        return IdentifierPattern().IsMatch(value) ? value : throw new ArgumentException("A schema, table or column is a plain identifier: letters, digits and underscores.", parameter);
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierPattern();
}
