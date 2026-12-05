using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Jornada.Modules.Platform.Anonymizers;

/// <summary>
/// The reviewed SQL of <c>plat.AnonymizerNetwork</c> (05 §3.4 rule 5): the seek of the punch path, whether the table is empty and its monthly replacement.
/// Every value goes in a typed parameter; no text of the file reaches the SQL.
/// </summary>
internal static class AnonymizerNetworksReader
{
    private const string Table = "plat.AnonymizerNetwork";

    private const string Lookup = """
        SELECT COUNT(*) AS [Value]
        FROM (SELECT TOP (1) RangeEnd FROM plat.AnonymizerNetwork WHERE Family = @family AND RangeStart <= @address ORDER BY RangeStart DESC) AS candidate
        WHERE candidate.RangeEnd >= @address
        """;

    /// <summary>
    /// Whether a range of the family holds the address, in one seek of the key: the last range that starts at or before the address, and whether it ends at
    /// or after it. The ranges of a family never overlap (<see cref="Ip2AsnFile"/> merges them), so that range is the only one that can hold it. It runs
    /// over the connection and the transaction of the context, so inside a command it reads in the transaction of the command.
    /// </summary>
    /// <param name="database">The database of the context of the scope.</param>
    /// <param name="family">The family (<see cref="AnonymizerFamilies"/>).</param>
    /// <param name="address">The address in network order: 4 bytes or 16.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static async Task<bool> ContainsAsync(DatabaseFacade database, byte family, byte[] address, CancellationToken cancellationToken)
    {
        // varbinary(16) like the column, so the comparison seeks the key instead of converting it.
        var count = await database
            .SqlQueryRaw<int>(
                Lookup,
                new SqlParameter("@family", SqlDbType.TinyInt) { Value = family },
                new SqlParameter("@address", SqlDbType.VarBinary, 16) { Value = address })
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);
        return count > 0;
    }

    /// <summary>Whether the table has no row (the first deployment).</summary>
    /// <param name="connectionString">The connection of the worker.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    public static async Task<bool> IsEmptyAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var command = new SqlCommand("SELECT CASE WHEN EXISTS (SELECT 1 FROM plat.AnonymizerNetwork) THEN 0 ELSE 1 END;", connection);
            await using (command.ConfigureAwait(false))
            {
                return (int)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))! == 1;
            }
        }
    }

    /// <summary>
    /// Every row out and the new ones in, in one transaction: a reader sees the old base or the new one. <see cref="SqlBulkCopyOptions.CheckConstraints"/>:
    /// the CHECK of the table hold for the bulk copy too, and without it SQL Server would ask for ALTER on the table, which the worker does not have.
    /// </summary>
    /// <param name="connectionString">The connection of the worker (<c>jornada_worker_role</c>: DELETE and INSERT on the table, 060_platform.sql).</param>
    /// <param name="ranges">The merged ranges of the file.</param>
    /// <param name="cancellationToken">Cancels the replacement; nothing is committed.</param>
    public static async Task ReplaceAsync(string connectionString, IReadOnlyList<AnonymizerRange> ranges, CancellationToken cancellationToken)
    {
        using var rows = new DataTable();
        rows.Columns.Add("Family", typeof(byte));
        rows.Columns.Add("RangeStart", typeof(byte[]));
        rows.Columns.Add("RangeEnd", typeof(byte[]));
        rows.Columns.Add("Asn", typeof(long));
        foreach (var range in ranges)
        {
            rows.Rows.Add(range.Family, range.StartBytes, range.EndBytes, range.Asn);
        }

        var connection = new SqlConnection(connectionString);
        await using (connection.ConfigureAwait(false))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var delete = new SqlCommand("DELETE FROM plat.AnonymizerNetwork;", connection, transaction);
                await using (delete.ConfigureAwait(false))
                {
                    await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                using (var bulk = new SqlBulkCopy(connection, SqlBulkCopyOptions.CheckConstraints, transaction))
                {
                    bulk.DestinationTableName = Table;
                    bulk.BatchSize = 5_000;
                    bulk.BulkCopyTimeout = 300;
                    foreach (DataColumn column in rows.Columns)
                    {
                        bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
                    }

                    await bulk.WriteToServerAsync(rows, cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
