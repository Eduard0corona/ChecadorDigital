using System.Net;
using Jornada.Infrastructure.Basemaps;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Platform.Anonymizers;
using Jornada.Modules.Platform.Contracts.Exports;
using Jornada.Modules.Platform.Contracts.Features;
using Jornada.Modules.Platform.Contracts.Geography;
using Jornada.Modules.Platform.Contracts.Network;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.Modules.Platform.Contracts.Regulatory;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Platform.Exports;
using Jornada.Modules.Platform.Features;
using Jornada.Modules.Platform.Geography;
using Jornada.Modules.Platform.Maps;
using Jornada.Modules.Platform.Persistence;
using Jornada.Modules.Platform.PublicVerification;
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
    /// of <c>AddJornadaPersistence</c>), the source of the short codes of new tenants, the lookup of the local base of the networks of anonymizers
    /// (<see cref="IAnonymizerNetworks"/>, over the context of the scope), the tenants in operation for the jobs that run per tenant
    /// (<see cref="ITenantDirectory"/>), the default zone of the tenant of a request (<see cref="ITenantTimeZones"/>, BLK-F2-004 part 4h-2b-1), the catalogue of authority export templates (<see cref="IAuthorityExportTemplates"/>), the reads of the public
    /// registry of verification (<see cref="IPublicVerificationRecords"/>, BLK-F1-031 part 31d), the read-only mark of the cutover of 19h to 4i
    /// (<see cref="IApprovalsCutover"/>, BLK-F2-004 part 4i-3b-1) and the command and query handlers and validators of this
    /// assembly.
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
        services.TryAddScoped<IAnonymizerNetworks, SqlAnonymizerNetworks>();
        services.TryAddScoped<IMunicipalityLocator, SqlMunicipalityLocator>();
        services.TryAddScoped<ITenantDirectory, TenantDirectory>();
        services.TryAddScoped<ITenantTimeZones, TenantTimeZones>();
        services.TryAddScoped<IAuthorityExportTemplates, SqlAuthorityExportTemplates>();
        services.TryAddScoped<IPublicVerificationRecords, PublicVerificationRecords>();
        services.TryAddScoped<IApprovalsCutover, ApprovalsCutover>();
        return services.AddJornadaApplication(typeof(PlatformModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module: the monthly <c>AnonymizerNetworksJob</c> (05 §7.6, BLK-F1-007 part 7d) with its client of
    /// iptoasn.com (no redirects, a timeout, no automatic decompression) and the hosted service that schedules it; and, when the host has the store of the
    /// base maps (<c>AddJornadaBasemaps</c>, before this call), the monthly <c>MunicipalitiesJob</c> (05 §7.2, BLK-F1-010 part 10c-3) and its schedule;
    /// and the consumer of <see cref="RegisterPublicVerificationV1"/>, the command with which Reporting registers the code of a completed export in the
    /// public registry of verification (07 §5.2, BLK-F1-031 part 31d); and the provisioning of new tenants (06 §9.3; BLK-F2-004 part 4h-2b-3a): a fan-out
    /// every minute over the pending rows of <c>plat.TenantProvisioning</c> and a step per tenant, in its scope, that writes <c>TenantCreatedV1</c>. After
    /// <see cref="AddPlatformModule"/> and <c>AddJornadaJobServer</c>.
    /// </summary>
    /// <param name="services">The service collection of the worker.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddPlatformWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services
            .AddHttpClient<AnonymizerNetworksJob>(static client =>
            {
                client.BaseAddress = AnonymizerNetworksJob.Origin;
                client.Timeout = TimeSpan.FromMinutes(5);
            })
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.None,
            });
        services.AddHostedService<AnonymizerNetworksSchedule>();
        services.AddIntegrationEventConsumer<RegisterPublicVerificationV1, RegisterPublicVerificationConsumer>();

        // The provisioning of new tenants (part 4h-2b-3a): the durable pending row is picked up every minute, and the step runs in the scope of its tenant.
        services.TryAddScoped<ProvisionTenantsFanOut>();
        services.TryAddScoped<ProvisionTenantJob>();
        services.AddHostedService<ProvisionTenantsSchedule>();

        // Without the container of the base maps (Development, the tests) there is nothing to read: the locator keeps the base it has, empty or not.
        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IBasemapStore)))
        {
            services.TryAddTransient<MunicipalitiesJob>();
            services.AddHostedService<MunicipalitiesSchedule>();
        }

        return services;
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
    /// Maps the endpoints of the module: the regulatory catalogue of API-Platform and <c>GET /legal-parameters</c> (BLK-F1-001), the authority export
    /// templates of API-Platform (BLK-F1-029 part 29c-2), the tenants of API-Platform (BLK-F1-002 part 2f), the base map of the web (<c>/map</c>,
    /// ADR-022, BLK-F1-010 part 10f-1) and the public verification of API-PublicVerify (<c>/verify</c>, anonymous, BLK-F1-031 part 31e). Returns the
    /// same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapPlatformEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapRegulatoryEndpoints().MapAuthorityExportTemplateEndpoints().MapTenantEndpoints().MapBasemapEndpoints()
            .MapPublicVerificationEndpoints();
    }
}
