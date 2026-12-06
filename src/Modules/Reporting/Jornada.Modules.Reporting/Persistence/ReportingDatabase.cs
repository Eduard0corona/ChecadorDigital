using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Reporting.Persistence;

/// <summary>The migrations of the <c>rep</c> schema, applied by the DbMigrator after the schema of <c>integ</c> (06 §9.1).</summary>
internal static class ReportingDatabase
{
    public static DbContextOptions<ReportingDbContext> Options(string connectionString) => new DbContextOptionsBuilder<ReportingDbContext>()
        .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, ReportingModule.Schema))
        .Options;

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new ReportingDbContext(Options(connectionString), NoTenant.Instance);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The migrator and the design-time tools run outside any tenant.</summary>
    internal sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
