using Jornada.Modules.Platform.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.Platform;

/// <summary>
/// Platform module (05 §3.2): tenants, plans, features, metering, the versioned regulatory catalogue and assisted support access. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class PlatformModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "plat";

    /// <summary>Registers the module in the container: the command and query handlers and validators of this assembly (none yet).</summary>
    public static IServiceCollection AddPlatformModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddJornadaApplication(typeof(PlatformModule).Assembly);
    }

    /// <summary>
    /// Applies the migrations of the <c>plat</c> schema and makes the catalogue of roles (<c>plat.Role</c>, <c>plat.RolePermission</c>) equal to
    /// <c>PermissionMatrix</c> (06 ENT-Role). Called by the DbMigrator, first in the order of 06 §9.1.
    /// </summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return PlatformDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints. There are none yet: the first functional block of the module adds them under its own
    /// <c>MapGroup</c> (05 §3.3). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints;
    }
}
