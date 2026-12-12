using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>The shape of a table as the catalog describes it.</summary>
/// <param name="Columns">Its columns, in order.</param>
/// <param name="KeyColumns">The columns of its primary key (empty without one).</param>
/// <param name="IsHistory">Whether it is the history table of a temporal or ledger table (its owner's class applies).</param>
/// <param name="RowVersionColumns">
/// Its <c>rowversion</c> columns (the <c>[C]</c> block of 06 §1.4): SQL Server sets them on every update and no statement can, so they are never content a trigger guards.
/// </param>
public sealed record TableShape(IReadOnlyList<string> Columns, IReadOnlyList<string> KeyColumns, bool IsHistory, IReadOnlyList<string> RowVersionColumns);

/// <summary>
/// Reads the user tables of the database (outside <c>Security</c>), with their columns, primary key and whether they are a history table: what the generator of
/// permissions and triggers and the classification gate need.
/// </summary>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. It only reads the catalog.</remarks>
internal static class TableCatalogReader
{
    private const string Sql = """
        SELECT s.name + N'.' + t.name, c.name,
               CASE WHEN ic.column_id IS NULL THEN 0 ELSE 1 END,
               CASE WHEN t.temporal_type = 1 OR t.ledger_type = 1 THEN 1 ELSE 0 END,
               CASE WHEN TYPE_NAME(c.system_type_id) = N'timestamp' THEN 1 ELSE 0 END
        FROM sys.tables AS t
        JOIN sys.schemas AS s ON s.schema_id = t.schema_id
        JOIN sys.columns AS c ON c.object_id = t.object_id
        LEFT JOIN sys.indexes AS i ON i.object_id = t.object_id AND i.is_primary_key = 1
        LEFT JOIN sys.index_columns AS ic ON ic.object_id = t.object_id AND ic.index_id = i.index_id AND ic.column_id = c.column_id
        WHERE t.is_ms_shipped = 0 AND s.name NOT IN (N'Security')
        ORDER BY 1, c.column_id;
        """;

    /// <summary>The user tables by name (<c>schema.Table</c>, ignoring case).</summary>
    public static async Task<IReadOnlyDictionary<string, TableShape>> ReadAsync(SqlConnection connection, SqlTransaction? transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = connection.CreateCommand();
        command.CommandText = Sql;
        command.Transaction = transaction;
        var rows = new List<(string Table, string Column, bool IsKey, bool IsHistory, bool IsRowVersion)>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add((reader.GetString(0), reader.GetString(1), reader.GetInt32(2) == 1, reader.GetInt32(3) == 1, reader.GetInt32(4) == 1));
            }
        }

        return rows.GroupBy(static row => row.Table, StringComparer.OrdinalIgnoreCase).ToDictionary(
            static group => group.Key,
            static group => new TableShape(
                [.. group.Select(static row => row.Column)],
                [.. group.Where(static row => row.IsKey).Select(static row => row.Column)],
                group.First().IsHistory,
                [.. group.Where(static row => row.IsRowVersion).Select(static row => row.Column)]),
            StringComparer.OrdinalIgnoreCase);
    }
}
