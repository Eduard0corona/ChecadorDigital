using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>The migrations of the <c>req</c> schema, applied by the DbMigrator after the schema of <c>att</c> (06 §9.1).</summary>
internal static class RequestsDatabase
{
    public static DbContextOptions<RequestsDbContext> Options(string connectionString) => new DbContextOptionsBuilder<RequestsDbContext>()
        .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, RequestsModule.Schema))
        .Options;

    public static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var context = new RequestsDbContext(Options(connectionString), NoTenant.Instance);
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The migrator and the design-time tools run outside any tenant.</summary>
    internal sealed class NoTenant : ITenantContext
    {
        public static readonly NoTenant Instance = new();

        public TenantId? TenantId => null;
    }
}
