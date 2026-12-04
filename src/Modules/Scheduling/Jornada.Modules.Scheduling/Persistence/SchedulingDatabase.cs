using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>The migrations of the <c>sched</c> schema, applied by the DbMigrator after the schemas of <c>org</c> and <c>compl</c> (06 §9.1).</summary>
internal static class SchedulingDatabase
{
    public static DbContextOptions<SchedulingDbContext> Options(string connectionString) => new DbContextOptionsBuilder<SchedulingDbContext>()
        .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, SchedulingModule.Schema))
        .Options;

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new SchedulingDbContext(Options(connectionString), NoTenant.Instance);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The migrator and the design-time tools run outside any tenant.</summary>
    internal sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
