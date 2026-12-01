using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>The migrations of the <c>org</c> schema, applied by the DbMigrator after <c>plat</c> and <c>identity</c> (06 §9.1).</summary>
internal static class OrganizationDatabase
{
    public static DbContextOptions<OrganizationDbContext> Options(string connectionString) => new DbContextOptionsBuilder<OrganizationDbContext>()
        .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, OrganizationModule.Schema))
        .Options;

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new OrganizationDbContext(Options(connectionString), NoTenant.Instance);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The migrator and the design-time tools run outside any tenant.</summary>
    internal sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
