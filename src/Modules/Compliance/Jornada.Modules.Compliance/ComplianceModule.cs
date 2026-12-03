using Jornada.Application.Auditing;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jornada.Modules.Compliance;

/// <summary>
/// Compliance module (05 §3.2): the time-recording agreement, privacy notice, consents, DPA, ARCO requests, retention, blocking, legal hold and the audit log. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class ComplianceModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "compl";

    /// <summary>
    /// Registers the module in the container: the store of the data keys of the envelope encryption (<see cref="ITenantDataKeyStore"/> over
    /// <c>compl.TenantDataKey</c>, ADR-004), on a connection of its own outside the unit of work; the business audit log (<see cref="IAuditTrail"/> over
    /// <c>compl.AuditEntry</c>, BLK-F1-003 part 3c-2b), on the shared connection in the transaction of the command; and the command and query handlers and
    /// validators of this assembly (none yet). The host provides the persistence (<c>AddJornadaPersistence</c>), the clock (<c>AddJornadaTime</c>), the
    /// encryption (<c>AddJornadaEncryption</c>, which uses the store), the chain of the audit log (the Integrity module) and the actor of the audit log
    /// (<see cref="IAuditActorAccessor"/>: without one, recording fails instead of naming the system).
    /// </summary>
    public static IServiceCollection AddComplianceModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddStandaloneTenantDbContextOptions<ComplianceDbContext>(Schema);
        services.AddTenantDbContext<ComplianceDbContext>(Schema);
        services.AddSingleton<ITenantDataKeyStore, SqlTenantDataKeyStore>();
        services.TryAddScoped<IAuditTrail, AuditTrail>();
        return services.AddJornadaApplication(typeof(ComplianceModule).Assembly);
    }

    /// <summary>Applies the migrations of the <c>compl</c> schema (06 §9.1: after <c>plat</c>, <c>identity</c> and <c>org</c>). Called by the DbMigrator.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return ComplianceDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints. There are none yet: the first functional block of the module adds them under its own
    /// <c>MapGroup</c> (05 §3.3). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapComplianceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints;
    }
}
