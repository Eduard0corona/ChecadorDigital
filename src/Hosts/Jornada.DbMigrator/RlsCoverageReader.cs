using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// The gate of row-level security coverage (SEC-002, TST-048, 06 §4.3 points 1 and 7). It finds every table with a <c>TenantId</c> column outside the exempt
/// schemas that lacks the filter or one of the three block predicates of <c>Security.fn_TenantPredicate</c> in an enabled policy, and every table with a
/// <c>TenantId</c> column inside the exempt schemas that 06 §4.2 does not list (a new one breaks the gate until it is justified there). A history table
/// (temporal or ledger) needs the filter only: SQL Server refuses block predicates on it (error 33510), and it takes no direct DML.
/// </summary>
/// <remarks>
/// A predicate counts only when its definition is exactly <see cref="TenantPredicateDefinition"/>, the normalized text SQL Server stores for
/// <c>Security.fn_TenantPredicate(TenantId)</c> however it was written: a function of the same name in another schema, one whose name starts the same, or
/// the right function on another column do not isolate the table by its tenant.
/// </remarks>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. It only reads the catalog.</remarks>
internal static class RlsCoverageReader
{
    /// <summary>The schemas without row-level security (06 §4.2), plus the ones of the security itself.</summary>
    public static IReadOnlyList<string> ExemptSchemas { get; } = ["plat", "identity", "outbox", "hangfire", "Security", "retention"];

    /// <summary>The tables of the exempt schemas that may have a <c>TenantId</c> column (06 §4.2): they hold no personal data of workers.</summary>
    public static IReadOnlyList<string> ListedExemptTables { get; } =
    [
        "plat.Subscription", "plat.UsageDaily", "plat.SupportAccessGrant", "plat.PublicVerificationRecord",
        "identity.TenantMembership", "identity.ActivationCode", "outbox.OutboxMessage",
    ];

    /// <summary>The definition that SQL Server stores for <c>Security.fn_TenantPredicate(TenantId)</c> in <c>sys.security_predicates</c>.</summary>
    public const string TenantPredicateDefinition = "([Security].[fn_TenantPredicate]([TenantId]))";

    private const string UncoveredSql = $"""
        WITH Covered AS (
            SELECT p.target_object_id,
                   SUM(CASE WHEN p.predicate_type = 0 THEN 1 ELSE 0 END) AS Filters,
                   SUM(CASE WHEN p.predicate_type = 1 AND p.operation = 1 THEN 1 ELSE 0 END) AS AfterInsert,
                   SUM(CASE WHEN p.predicate_type = 1 AND p.operation = 2 THEN 1 ELSE 0 END) AS AfterUpdate,
                   SUM(CASE WHEN p.predicate_type = 1 AND p.operation = 3 THEN 1 ELSE 0 END) AS BeforeUpdate
            FROM sys.security_predicates AS p
            JOIN sys.security_policies AS sp ON sp.object_id = p.object_id AND sp.is_enabled = 1
            WHERE p.predicate_definition = N'{TenantPredicateDefinition}'
            GROUP BY p.target_object_id)
        SELECT s.name + N'.' + t.name
        FROM sys.tables AS t
        JOIN sys.schemas AS s ON s.schema_id = t.schema_id
        JOIN sys.columns AS c ON c.object_id = t.object_id AND c.name = N'TenantId'
        LEFT JOIN Covered AS cv ON cv.target_object_id = t.object_id
        WHERE s.name NOT IN (N'plat', N'identity', N'outbox', N'hangfire', N'Security', N'retention')
          AND t.is_ms_shipped = 0
          AND (cv.target_object_id IS NULL
               OR cv.Filters < 1
               OR (t.temporal_type <> 1 AND t.ledger_type <> 1 AND (cv.AfterInsert < 1 OR cv.AfterUpdate < 1 OR cv.BeforeUpdate < 1)))
        ORDER BY 1;
        """;

    private const string ExemptWithTenantSql = """
        SELECT s.name + N'.' + t.name
        FROM sys.tables AS t
        JOIN sys.schemas AS s ON s.schema_id = t.schema_id
        JOIN sys.columns AS c ON c.object_id = t.object_id AND c.name = N'TenantId'
        WHERE s.name IN (N'plat', N'identity', N'outbox', N'hangfire', N'Security', N'retention')
          AND t.is_ms_shipped = 0
        ORDER BY 1;
        """;

    /// <summary>The tables with a <c>TenantId</c> column outside the exempt schemas that lack the filter or a block predicate.</summary>
    public static Task<IReadOnlyList<string>> FindUncoveredAsync(SqlConnection connection, CancellationToken cancellationToken) =>
        ReadNamesAsync(connection, UncoveredSql, cancellationToken);

    /// <summary>The tables of the exempt schemas with a <c>TenantId</c> column that 06 §4.2 does not list.</summary>
    public static async Task<IReadOnlyList<string>> FindUnlistedExemptAsync(SqlConnection connection, CancellationToken cancellationToken) =>
        [.. (await ReadNamesAsync(connection, ExemptWithTenantSql, cancellationToken).ConfigureAwait(false))
            .Where(static table => !ListedExemptTables.Contains(table, StringComparer.Ordinal))];

    private static async Task<IReadOnlyList<string>> ReadNamesAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
