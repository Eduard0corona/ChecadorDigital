using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Persistence;
using Jornada.Modules.Platform.Regulatory;
using Jornada.Modules.Platform.Tenants;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;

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

    /// <summary>
    /// Registers the module in the container: the regulatory catalogue (<see cref="ILegalParameters"/>, one per host, read from SQL with the connection
    /// of <c>AddJornadaPersistence</c>), the source of the short codes of new tenants and the command and query handlers and validators of this assembly.
    /// </summary>
    public static IServiceCollection AddPlatformModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddJornadaTime();

        // The writes of the platform (the catalogue, BLK-F1-001 part 1b) join the transaction of the command, over the shared connection of the scope. The
        // schema has no tenant: no interceptor of the tenant (06 §4.2).
        services.AddDbContext<PlatformDbContext>(static (provider, options) => options.UseSqlServer(
            provider.GetRequiredService<UnitOfWorkConnection>().Connection,
            static sql => sql.MigrationsHistoryTable(TenantDbContext.MigrationsHistoryTableName, Schema)));
        services.TryAddSingleton<ICatalogSource>(static provider => new SqlCatalogSource(provider.GetRequiredService<SqlConnectionStringSource>()));
        services.TryAddSingleton(static provider => new LegalCatalog(provider.GetRequiredService<ICatalogSource>(), provider.GetRequiredService<IClock>()));
        services.TryAddSingleton<ILegalParameters>(static provider => provider.GetRequiredService<LegalCatalog>());
        services.TryAddSingleton<ILegalImprovements>(static provider => new LegalImprovements(provider.GetRequiredService<ILegalParameters>()));
        services.TryAddSingleton<IRegistrationRules>(static provider => new RegistrationRules(provider.GetRequiredService<ILegalParameters>()));
        services.TryAddSingleton<IShortCodeSource, RandomShortCodeSource>();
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
    /// Maps the endpoints of the module: the regulatory catalogue of API-Platform and <c>GET /legal-parameters</c> (BLK-F1-001), and the tenants of
    /// API-Platform (BLK-F1-002 part 2f). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapRegulatoryEndpoints().MapTenantEndpoints();
    }
}
