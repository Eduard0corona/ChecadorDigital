using System.Data;
using System.Data.Common;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Persistence;

/// <summary>
/// The SQL that puts the tenant into the session of a connection (05 §4.3, 06 §4.1): <c>sp_set_session_context</c> with <c>@read_only = 1</c>, so nothing
/// that runs later on the same session can change it, and the row-level security predicate reads it. The pool resets the session context
/// (<c>sp_reset_connection</c>) when it hands a connection out again, so it is set on EVERY opening.
/// </summary>
/// <remarks>
/// Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes, and this is the reviewed place of
/// these two statements (a constant text with one typed parameter). It also reads the value back, for the diagnostics and the tests.
/// </remarks>
internal static class SessionContextReader
{
    private const string SetTenantSql = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenantId, @read_only = 1;";

    private const string ReadTenantSql = "SELECT CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);";

    /// <summary>Sets the tenant of the session of an open connection.</summary>
    public static void SetTenant(DbConnection connection, TenantId tenantId, DbTransaction? transaction = null)
    {
        using var command = SetTenantCommand(connection, tenantId, transaction);
        command.ExecuteNonQuery();
    }

    /// <summary>Sets the tenant of the session of an open connection.</summary>
    public static async Task SetTenantAsync(DbConnection connection, TenantId tenantId, CancellationToken cancellationToken, DbTransaction? transaction = null)
    {
        await using var command = SetTenantCommand(connection, tenantId, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The tenant in the session of an open connection, or <c>null</c> when none was set.</summary>
    public static async Task<Guid?> ReadTenantAsync(DbConnection connection, CancellationToken cancellationToken, DbTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = ReadTenantSql;
        command.Transaction = transaction;
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is Guid tenant ? tenant : null;
    }

    private static DbCommand SetTenantCommand(DbConnection connection, TenantId tenantId, DbTransaction? transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (tenantId == default)
        {
            throw new ArgumentException("The empty tenant id is not a tenant.", nameof(tenantId));
        }

        var command = connection.CreateCommand();
        command.CommandText = SetTenantSql;
        command.Transaction = transaction;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@tenantId";
        parameter.DbType = DbType.Guid;
        parameter.Value = tenantId.Value;
        command.Parameters.Add(parameter);
        return command;
    }
}
