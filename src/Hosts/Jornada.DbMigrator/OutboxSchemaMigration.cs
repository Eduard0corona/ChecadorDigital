using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>outbox</c> schema (06 §9.1: <c>api</c>/<c>outbox</c> after the modules and before <c>db/security</c>; 06 §3.12, ADR-011), with
/// their history in <c>outbox.__EFMigrationsHistory</c>.
/// </summary>
internal sealed class OutboxSchemaMigration : ISchemaMigration
{
    /// <summary>After the module migrations (06 §9.1 order: plat … rep, then api/outbox).</summary>
    public int Order => 900;

    /// <inheritdoc />
    public async Task ApplyAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, OutboxDbContext.Schema))
            .Options;
        await using var context = new OutboxDbContext(options);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }
}
