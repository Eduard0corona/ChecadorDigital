using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>The migrations of the <c>compl</c> schema, applied by the DbMigrator after <c>plat</c>, <c>identity</c> and <c>org</c> (06 §9.1).</summary>
internal static class ComplianceDatabase
{
    public static DbContextOptions<ComplianceDbContext> Options(string connectionString) => new DbContextOptionsBuilder<ComplianceDbContext>()
        .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, ComplianceModule.Schema))
        .Options;

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new ComplianceDbContext(Options(connectionString), NoTenant.Instance);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The migrator and the design-time tools run outside any tenant.</summary>
    internal sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
