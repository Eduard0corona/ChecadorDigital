using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The backfill of <c>att.MissingPunch.OccurrenceId</c> (06 ENT-MissingPunch: <c>OccurrenceId = Id</c> on the rows with <c>NULL</c>; RN-025, D59; BLK-F1-017
/// part 17d-3a). Deterministic (a row always takes its own <c>Id</c>) and idempotent (it only touches rows without an occurrence, so a second run changes
/// nothing and a row that has one keeps it). <c>Jornada.DbMigrator</c> runs it on every run, right after the migrations of <c>att</c>: the operator repeats
/// it by running the migrator again, with no new migration, once no instance of the code of the previous version is left (06: before the escalation is
/// switched on), because that code leaves <c>NULL</c> on the rows it writes.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> it runs here and not inside the EF migration. The predicate of row-level security exempts no principal (<c>db/security/010_rls.sql</c>),
/// and the policy of the previous deployment already covers the table while the migrations run, so an <c>UPDATE</c> of the migration would see no row of
/// any tenant; and a migration runs once, so it could not be repeated. Here each tenant runs in its own scope (<see cref="TenantScope"/>), with the tenant
/// in the session of the connection (the interceptor of the hosts) and the filter of the context, as every process that works on several tenants does
/// (05 §4.3). Each statement takes at most <see cref="BatchSize"/> rows, sought through the filtered index of the rows without an occurrence.
/// </remarks>
internal static class MissingPunchOccurrenceBackfill
{
    /// <summary>The rows of one statement: well under the 5,000 locks at which SQL Server escalates to the whole table, so the code in line keeps writing it.</summary>
    internal const int BatchSize = 1000;

    /// <summary>Backfills the rows of each tenant of <paramref name="tenants"/>; returns how many rows took their occurrence.</summary>
    public static async Task<int> RunAsync(string connectionString, IEnumerable<TenantId> tenants, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(tenants);

        // The persistence of the hosts (05 §3.5): the session of each connection carries the tenant of the scope, and the filter of the context too.
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>($"ConnectionStrings:{SqlConnectionStringSource.ConnectionStringName}", connectionString)])
            .Build();
        var services = new ServiceCollection();
        services.AddJornadaPersistence(configuration);
        services.AddTenantDbContext<AttendanceDbContext>(AttendanceModule.Schema);
        await using var provider = services.BuildServiceProvider();

        var total = 0;
        foreach (var tenant in tenants)
        {
            using var tenantScope = TenantScope.Begin(tenant);
            await using var scope = provider.CreateAsyncScope();
            total += await OfTenantAsync(scope.ServiceProvider.GetRequiredService<AttendanceDbContext>(), cancellationToken).ConfigureAwait(false);
        }

        return total;
    }

    /// <summary>The rows of the tenant of <paramref name="context"/> without an occurrence take their <c>Id</c>, in batches; returns how many.</summary>
    internal static async Task<int> OfTenantAsync(AttendanceDbContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var total = 0;
        int batch;
        do
        {
            batch = await context.MissingPunches
                .Where(static row => row.OccurrenceId == null)
                .OrderBy(static row => row.Id)
                .Take(BatchSize)
                .ExecuteUpdateAsync(static setters => setters.SetProperty(static row => row.OccurrenceId, static row => (Guid?)row.Id), cancellationToken)
                .ConfigureAwait(false);
            total += batch;
        }
        while (batch == BatchSize);

        return total;
    }
}
