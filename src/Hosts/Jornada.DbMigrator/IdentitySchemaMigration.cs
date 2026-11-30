using Jornada.Infrastructure.Identity;
using Jornada.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Jornada.DbMigrator;

/// <summary>
/// The migrations of the <c>identity</c> schema (06 §3.2: users, memberships and the stores of OpenIddict), with their history in
/// <c>identity.__EFMigrationsHistory</c>. 06 §9.1: right after <c>plat</c>, before the modules.
/// </summary>
internal sealed class IdentitySchemaMigration : ISchemaMigration
{
    /// <summary>Second in the order of 06 §9.1 (plat, identity, org, …).</summary>
    public int Order => 20;

    /// <inheritdoc />
    public async Task ApplyAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<JornadaIdentityDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, JornadaIdentityDbContext.Schema))
            .Options;
        await using var context = new JornadaIdentityDbContext(options);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }
}
