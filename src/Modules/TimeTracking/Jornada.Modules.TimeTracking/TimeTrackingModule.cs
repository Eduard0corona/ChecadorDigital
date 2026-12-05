using Jornada.Infrastructure;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.Modules.TimeTracking.Time;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.TimeTracking;

/// <summary>
/// TimeTracking module (05 §3.2): punches, verification, risk signals, review, devices, corrections and their acceptance. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class TimeTrackingModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "time";

    /// <summary>
    /// Registers the module in the container: the context of the <c>time</c> schema and the command and query handlers and validators of this assembly
    /// (today the provisional punch of the walking skeleton, 10 BLK-F0-012). The host provides the persistence (<c>AddJornadaPersistence</c>) and the clock
    /// (<c>AddJornadaTime</c>).
    /// </summary>
    public static IServiceCollection AddTimeTrackingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<TimeTrackingDbContext>(Schema);
        return services.AddJornadaApplication(typeof(TimeTrackingModule).Assembly);
    }

    /// <summary>Applies the migrations of the <c>time</c> schema (06 §9.1: after <c>plat</c>, <c>identity</c>, <c>org</c>, <c>compl</c> and <c>sched</c>). Called by the DbMigrator.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return TimeTrackingDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints on the group of the host, which enforces the permission each one declares (05 §3.3): today the provisional punch of the
    /// walking skeleton (<c>POST /api/v1/punches</c>, <c>GET /api/v1/me/punches</c>), which BLK-F1-006 replaces, and the time of the server
    /// (<c>GET /api/v1/time</c>). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapTimeTrackingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapPunchEndpoints().MapServerTimeEndpoints();
    }
}
