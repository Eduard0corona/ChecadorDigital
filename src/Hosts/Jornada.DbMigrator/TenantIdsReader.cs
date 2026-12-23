using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;

namespace Jornada.DbMigrator;

/// <summary>
/// The identifiers of every tenant of <c>plat.Tenant</c>, whatever its state, in their order: the steps of the migrator that touch the rows of each tenant
/// open one scope per tenant with them, because row-level security exempts no principal (<c>db/security/010_rls.sql</c>). <c>plat</c> has no predicate
/// (06 §4.2), so the migrator reads it without a tenant.
/// </summary>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. It only reads identifiers.</remarks>
internal static class TenantIdsReader
{
    private const string Sql = "SELECT Id FROM plat.Tenant ORDER BY Id;";

    /// <summary>Every tenant, in the order of its identifier.</summary>
    public static async Task<IReadOnlyList<TenantId>> ReadAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = Sql;
        var tenants = new List<TenantId>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            tenants.Add(TenantId.From(reader.GetGuid(0)));
        }

        return tenants;
    }
}
