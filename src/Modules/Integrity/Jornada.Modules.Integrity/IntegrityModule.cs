using Jornada.Infrastructure;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Ledger;
using Jornada.Modules.Integrity.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jornada.Modules.Integrity;

/// <summary>
/// Integrity module (05 §3.2): the hash chain, the daily WORM anchor, verification and manifest signing. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class IntegrityModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "integ";

    /// <summary>
    /// Registers the module in the container: the context of the <c>integ</c> schema, the chain of each worker (<see cref="IIntegrityLedger"/>, 05 §5.5),
    /// which the modules that record facts call inside the transaction of their command, and the chain of the audit log of each tenant
    /// (<see cref="IAuditChain"/>, 05 §5.2), which Compliance calls in the transaction of the audited command, and its canonical JSON
    /// (<see cref="ICanonicalJson"/>), with which a module hashes what it chains (the envelope of a punch). The host provides the persistence
    /// (<c>AddJornadaPersistence</c>) and the clock (<c>AddJornadaTime</c>).
    /// </summary>
    public static IServiceCollection AddIntegrityModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<IntegrityDbContext>(Schema);
        services.TryAddScoped<IIntegrityLedger, IntegrityLedger>();
        services.TryAddScoped<IAuditChain, AuditChain>();
        services.TryAddSingleton<ICanonicalJson, CanonicalJson>();
        return services.AddJornadaApplication(typeof(IntegrityModule).Assembly);
    }

    /// <summary>Applies the migrations of the <c>integ</c> schema (06 §9.1: after the schemas of the facts it chains). Called by the DbMigrator.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return IntegrityDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints under their own <c>MapGroup</c> (05 §3.3): the chain of a worker (07 API-Integrity, BLK-F1-003 part 3b-2) and the daily
    /// anchors of the tenant (BLK-F1-015 part 15f-1). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapIntegrityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapChainEndpoints().MapAnchorEndpoints();
    }
}
