using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>The migrations of the <c>time</c> schema, applied by the DbMigrator after <c>plat</c>, <c>identity</c>, <c>org</c>, <c>compl</c> and <c>sched</c> (06 §9.1).</summary>
internal static class TimeTrackingDatabase
{
    public static DbContextOptions<TimeTrackingDbContext> Options(string connectionString) => new DbContextOptionsBuilder<TimeTrackingDbContext>()
        .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, TimeTrackingModule.Schema))
        .Options;

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new TimeTrackingDbContext(Options(connectionString), NoTenant.Instance);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The migrator and the design-time tools run outside any tenant.</summary>
    internal sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
