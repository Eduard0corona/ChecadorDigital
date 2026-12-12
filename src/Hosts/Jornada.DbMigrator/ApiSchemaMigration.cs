using Jornada.Application;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>api</c> schema of the API host (06 §1.2, §3.12: <c>api.IdempotencyRecord</c>), with their history in
/// <c>api.__EFMigrationsHistory</c>. 06 §9.1: <c>api</c>/<c>outbox</c> after the modules and before <c>db/security</c>, which then covers the table with
/// row-level security and the permissions of its class.
/// </summary>
internal sealed class ApiSchemaMigration : ISchemaMigration
{
    /// <summary>With the outbox, after the modules (06 §9.1).</summary>
    public int Order => 905;

    /// <inheritdoc />
    public async Task ApplyAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<ApiDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, ApiDbContext.Schema))
            .Options;
        await using var context = new ApiDbContext(options, NoTenant.Instance);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The migrator runs outside any tenant.</summary>
    private sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
