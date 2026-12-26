using Jornada.Infrastructure;
using Jornada.Infrastructure.Anchors;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Contracts.Evidence;
using Jornada.Modules.Integrity.Contracts.IntegrationEvents;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Evidence;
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
    /// (<see cref="ICanonicalJson"/>), with which a module hashes what it chains (the envelope of a punch), and the evidence of the package of an
    /// authority export (<see cref="IIntegrityEvidence"/>, BLK-F1-030 part 30c), which reads the <c>anchor.json</c> of WORM where the host registered the
    /// store (<c>AddJornadaAnchorStore</c>), with the acts on the agreement of its workers as their chains record them (<see cref="IAgreementEvidence"/>,
    /// part 30f). The host provides the persistence (<c>AddJornadaPersistence</c>) and the clock (<c>AddJornadaTime</c>).
    /// </summary>
    /// <remarks>
    /// <see cref="DailyAnchorCreatedV1"/> and <see cref="IntegrityMismatchDetectedV1"/> are declared without consumer (ADR-IMP-008): no module of this
    /// version consumes them yet (07: operation and Reporting), and their messages are marked processed. The alert P1 of a mismatch is the log at
    /// <c>Critical</c> of <c>VerifyIntegrityJob</c> until the AL-22 notification exists.
    /// </remarks>
    public static IServiceCollection AddIntegrityModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<IntegrityDbContext>(Schema);
        services.TryAddScoped<IIntegrityLedger, IntegrityLedger>();
        services.TryAddScoped<IAuditChain, AuditChain>();

        // The head of the audit log of each tenant: through the context here; through the signed procedures only in the retention host
        // (AddIntegrityRetentionHost, BLK-F1-033 part 33g-1d).
        services.TryAddScoped<IAuditChainHeads, ContextAuditChainHeads>();
        services.TryAddScoped<IIntegrityEvidence, IntegrityEvidence>();
        services.TryAddScoped<IAgreementEvidence, AgreementEvidence>();
        services.TryAddSingleton<ICanonicalJson, CanonicalJson>();
        services.AddIntegrationEventWithoutConsumer<DailyAnchorCreatedV1>();
        services.AddIntegrationEventWithoutConsumer<IntegrityMismatchDetectedV1>();
        return services.AddJornadaApplication(typeof(IntegrityModule).Assembly);
    }

    /// <summary>
    /// What only the retention host registers of the module (05 §4.4: <c>jornada_retention</c>, in the Worker, on a connection of its own; 06 §8;
    /// ADR-IMP-015; BLK-F1-033 part 33g-1d), after <see cref="AddIntegrityModule"/>: the chain of the audit log locks and moves the head of the tenant through
    /// the signed procedures of <c>retention</c>, because the role of that connection has no direct access to <c>integ.AuditChainHead</c>. The hash of
    /// <c>jornada-audit/v1</c> is still computed here. No other host calls it, and the retention host stays disabled (ADR-IMP-015, point 3).
    /// </summary>
    /// <param name="services">The services of the retention host, with the module already added.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddIntegrityRetentionHost(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Replace(ServiceDescriptor.Scoped<IAuditChainHeads, SignedAuditChainHeadReader>());
    }

    /// <summary>
    /// Registers what only the worker host runs (05 §9.2; BLK-F1-015 parts 15d and 15e): the recurring <c>AnchorDailyRootsJob</c> of 00:10 UTC, which writes
    /// the <c>anchor.json</c> of every tenant with a ledger for the UTC day before, and the recurring <c>VerifyIntegrityJob</c> of 01:00 UTC, which verifies
    /// the anchors still <c>Pending</c> against WORM and the ledger. With the store of the root of the platform (<c>AddJornadaPlatformAnchorStore</c>), also
    /// the recurring <c>PlatformAnchorJob</c> of 00:40 UTC (05 §5.6; BLK-F1-031 part 31g-2), which writes the <c>platform.json</c> of the UTC day before
    /// from those anchors. Called after <see cref="AddIntegrityModule"/>, after <c>AddJornadaAnchorStore</c> and <c>AddJornadaPlatformAnchorStore</c>, and
    /// after the host registered its <see cref="Application.ILedgerTenants"/>.
    /// </summary>
    /// <remarks>
    /// Without the WORM store (<c>Anchors:ContainerUri</c> unset: Development, the tests) it registers nothing: there is nowhere to write an anchor nor to
    /// read one, and a day not anchored is anchored by the first run once the store exists (the jobs catch up the days behind).
    /// </remarks>
    public static IServiceCollection AddIntegrityWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IAnchorBlobStore)))
        {
            services.TryAddScoped<AnchorDailyRootsJob>();
            services.TryAddScoped<AnchorDailyRootsFanOut>();
            services.AddHostedService<AnchorDailyRootsSchedule>();
            services.TryAddScoped<VerifyIntegrityJob>();
            services.TryAddScoped<VerifyIntegrityFanOut>();
            services.AddHostedService<VerifyIntegritySchedule>();
        }

        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IAnchorBlobStore))
            && services.Any(static descriptor => descriptor.ServiceType == typeof(IPlatformAnchorStore)))
        {
            services.TryAddScoped<PlatformAnchorJob>();
            services.AddHostedService<PlatformAnchorSchedule>();
        }

        return services;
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
    /// Maps the module endpoints under their own <c>MapGroup</c> (05 §3.3): the chain of a worker (07 API-Integrity, BLK-F1-003 part 3b-2), the daily
    /// anchors of the tenant (BLK-F1-015 part 15f-1), the proof of inclusion of a worker in one of them (part 15f-2) and, anonymous and outside
    /// <c>/api/v1</c>, the root of the platform of a day (07 API-PublicVerify, BLK-F1-031 part 31g-2). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapIntegrityEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapChainEndpoints().MapAnchorEndpoints().MapProofEndpoints().MapPlatformAnchorEndpoints();
    }
}
