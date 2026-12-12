using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// The SQL audit of every attempt to update or delete an append-only table (06 §5.2, SEC-005, TST-046): a database audit specification
/// <c>JornadaAppendOnlyAudit</c> for <c>UPDATE</c> and <c>DELETE</c> on each append-only table by anyone, written to the server audit <c>JornadaAudit</c>; a denied
/// attempt is recorded too (with <c>succeeded = 0</c>). It is regenerated on every run, outside the security transaction (SQL Server refuses audit specifications
/// inside a user transaction, error 574).
/// </summary>
/// <remarks>
/// <para>SUPUESTO: in Azure SQL Database (engine edition 5) the audit is configured by the infrastructure as code towards Log Analytics (BLK-F0-008), not by T-SQL,
/// and this step does nothing there. On SQL Server it needs the server audit <c>JornadaAudit</c>, created by whoever administers the server (the integration tests
/// create it); without one it does nothing either.</para>
/// <para>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes.</para>
/// </remarks>
internal static class AuditSpecificationReader
{
    public const string ServerAuditName = "JornadaAudit";

    public const string SpecificationName = "JornadaAppendOnlyAudit";

    /// <summary>Regenerates the specification for the append-only tables that exist.</summary>
    /// <returns><c>true</c> when the specification was applied; <c>false</c> on Azure SQL Database or without the server audit.</returns>
    public static async Task<bool> ApplyAsync(SqlConnection connection, IReadOnlyList<string> appendOnlyTables, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(appendOnlyTables);

        var applicable = Convert.ToInt32(await ScalarAsync(connection, $"""
            SELECT CASE WHEN CAST(SERVERPROPERTY('EngineEdition') AS int) <> 5 AND EXISTS (SELECT 1 FROM sys.server_audits WHERE name = N'{ServerAuditName}')
                        THEN 1 ELSE 0 END;
            """, cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture) == 1;
        if (!applicable)
        {
            return false;
        }

        await ExecuteAsync(connection, $"""
            IF EXISTS (SELECT 1 FROM sys.database_audit_specifications WHERE name = N'{SpecificationName}')
            BEGIN
                ALTER DATABASE AUDIT SPECIFICATION [{SpecificationName}] WITH (STATE = OFF);
                DROP DATABASE AUDIT SPECIFICATION [{SpecificationName}];
            END;
            """, cancellationToken).ConfigureAwait(false);

        if (appendOnlyTables.Count > 0)
        {
            var actions = string.Join(", ", appendOnlyTables.Select(static table => $"ADD (UPDATE, DELETE ON OBJECT::{QuoteTable(table)} BY [public])"));
            await ExecuteAsync(connection, $"CREATE DATABASE AUDIT SPECIFICATION [{SpecificationName}] FOR SERVER AUDIT [{ServerAuditName}] {actions} WITH (STATE = ON);", cancellationToken)
                .ConfigureAwait(false);
        }

        return true;
    }

    private static string QuoteTable(string table)
    {
        var dot = table.IndexOf('.', StringComparison.Ordinal);
        return $"[{table[..dot].Replace("]", "]]", StringComparison.Ordinal)}].[{table[(dot + 1)..].Replace("]", "]]", StringComparison.Ordinal)}]";
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
