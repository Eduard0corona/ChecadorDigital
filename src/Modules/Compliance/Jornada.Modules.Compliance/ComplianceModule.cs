using Jornada.Application.Auditing;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Compliance.Agreements;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Dpa;
using Jornada.Modules.Compliance.Persistence;
using Jornada.Modules.Compliance.PrivacyNotices;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Organization.Contracts.Dpa;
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
    /// <c>compl.AuditEntry</c>, BLK-F1-003 part 3c-2b), on the shared connection in the transaction of the command; whether the tenant accepted the data
    /// processing agreement (<see cref="IDpaStatus"/>, the guard of PRV-001 that Organization declares and asks, BLK-F1-020 part 20c; it replaces the
    /// answer of Organization without Compliance, whatever the order of the modules); the projection of the standings before the agreement and its
    /// consumer of the changes of the versions in force (<see cref="AgreementStandingProjector"/>, part 20d-2); the queries of other modules
    /// (<see cref="IComplianceQueries"/>: the versions a worker accepted, which Attendance ties each workday to, part 20h; <see cref="ILegalHoldQueries"/>:
    /// <c>IsHeld()</c> of D28 with the placements of Organization, BLK-F1-033 part 33c-1); the events of the legal hold, published without a consumer
    /// yet (<see cref="LegalHoldPlacedV1"/>, <see cref="LegalHoldReleasedV1"/>, part 33d); and the command and query handlers and
    /// validators of this assembly (the query of the audit log, part 3c-3c; the single pipeline of personal data over the <c>IPersonalDataHandler</c>s the
    /// modules register, part 33c-2a; the package of the access of an ARCO request, <see cref="IArcoAccessPackages"/>, part 33i-1a); and the
    /// handlers of the personal data of its own stores (part 33i-1e-1). The host provides the persistence (<c>AddJornadaPersistence</c>), the clock
    /// (<c>AddJornadaTime</c>), the encryption (<c>AddJornadaEncryption</c>, which uses the store), the chain of the audit log (the Integrity module), the
    /// actor of the audit log (<see cref="IAuditActorAccessor"/>: without one, recording fails instead of naming the system) and, for the query, the scope
    /// of the caller and the members of the tenant (<c>IEmployeeScopeFilter</c> and <c>ITenantMembers</c>, from Organization and the host).
    /// </summary>
    public static IServiceCollection AddComplianceModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddStandaloneTenantDbContextOptions<ComplianceDbContext>(Schema);
        services.AddTenantDbContext<ComplianceDbContext>(Schema);
        services.AddSingleton<ITenantDataKeyStore, SqlTenantDataKeyStore>();
        services.TryAddScoped<IAuditTrail, AuditTrail>();

        // How the audit log writes its entry and its network: through the context here; through the signed procedure only in the retention host
        // (AddComplianceRetentionHost, BLK-F1-033 part 33g-1d).
        services.TryAddScoped<IAuditEntryWrites, ContextAuditEntryWrites>();
        services.Replace(ServiceDescriptor.Scoped<IDpaStatus, DpaStatus>());
        services.AddScoped<AgreementStandingProjector>();
        services.AddIntegrationEventConsumer<AgreementVersionPublishedV1, AgreementVersionsChangedConsumer>();
        services.AddIntegrationEventConsumer<AgreementVersionRetiredV1, AgreementVersionsChangedConsumer>();
        services.AddScoped<IComplianceQueries, ComplianceQueries>();
        services.AddScoped<ILegalHoldQueries, LegalHoldQueries>();

        // What the pipeline and IsHeld() read: through the context and Organization here; through the signed procedures only in the retention host
        // (AddComplianceRetentionHost, BLK-F1-033 part 33g-1b).
        services.TryAddScoped<IRetentionReads, ContextRetentionReads>();

        // What the pipeline writes of an operation (the purge log, the summary of the run, the execution of an ARCO measure): through the context here; through
        // the signed procedures only in the retention host (AddComplianceRetentionHost, BLK-F1-033 part 33g-1c).
        services.TryAddScoped<IRetentionWrites, ContextRetentionWrites>();

        // The package of the access of an ARCO request, which the export engine of Reporting writes and records (part 33i-1a).
        services.AddScoped<IArcoAccessPackages, ArcoAccessPackages>();

        // The personal data of the stores of compl (parts 33i-1e-1 and 33i-1e-2a, D56): one handler per pair category–store of the inventory, which the
        // pipeline and the package of the access resolve. They read only through the context of the module; those of the DPA, the audit log and its
        // network find the user of the worker in identity.TenantMembership (IEmployeeAccounts, registered once whatever the order of the modules).
        services.AddEmployeeAccounts();
        services.AddScoped<IPersonalDataHandler, AgreementAcceptanceHandler>();
        services.AddScoped<IPersonalDataHandler, EmployeeAgreementStatusHandler>();
        services.AddScoped<IPersonalDataHandler, ConsentEventHandler>();
        services.AddScoped<IPersonalDataHandler, DpaAcceptanceHandler>();
        services.AddScoped<IPersonalDataHandler, ArcoRequestHandler>();
        services.AddScoped<IPersonalDataHandler, ArcoRequestEventHandler>();
        services.AddScoped<IPersonalDataHandler, ArcoResolutionHandler>();
        services.AddScoped<IPersonalDataHandler, ArcoCommandRunHandler>();
        services.AddScoped<IPersonalDataHandler, AuditEntryHandler>();
        services.AddScoped<IPersonalDataHandler, AuditEntryNetworkHandler>();

        // The cancellation of the network of the audit log erases only through its signed procedure (part 33g-1f-1), in every host: only the role of
        // retention executes it, so anywhere else it fails closed (229) and the pipeline rolls the operation back.
        services.AddScoped<SignedAuditNetworkSuppressionReader>();
        services.AddScoped<IPersonalDataHandler, LegalHoldHandler>();
        services.AddScoped<IPersonalDataHandler, PurgeLogEntryHandler>();

        // The events of the legal hold (part 33d): published in the transaction of the hold, and no module consumes them yet (ADR-IMP-008).
        services.AddIntegrationEventWithoutConsumer<LegalHoldPlacedV1>();
        services.AddIntegrationEventWithoutConsumer<LegalHoldReleasedV1>();
        return services.AddJornadaApplication(typeof(ComplianceModule).Assembly);
    }

    /// <summary>
    /// What only the retention host registers of the module (05 §4.4: <c>jornada_retention</c>, in the Worker, on a connection of its own; 06 §8;
    /// ADR-IMP-015; BLK-F1-033 parts 33g-1b to 33g-1d), after <see cref="AddComplianceModule"/>: the pipeline of personal data and <c>IsHeld()</c> read
    /// the run, the ARCO request with its resolution, what a measure already executed, the legal holds and the placements of the worker, and the pipeline
    /// writes its purge log, the summary of the run, the execution of an ARCO measure and the entry of the audit log with its network, through the signed
    /// procedures of <c>retention</c>, because the role of that connection has no direct access to any of those tables. The head of the audit log is the
    /// part of Integrity (<c>IntegrityModule.AddIntegrityRetentionHost</c>). No other host calls it: their roles go through the context of the module. The
    /// handlers that suppress through signed procedures (33g-1e and 33g-1f) are not here yet, so the host stays disabled (ADR-IMP-015, point 3).
    /// </summary>
    /// <param name="services">The services of the retention host, with the module already added.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddComplianceRetentionHost(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Replace(ServiceDescriptor.Scoped<IRetentionReads, SignedRetentionReader>())
            .Replace(ServiceDescriptor.Scoped<IRetentionWrites, SignedRetentionReader>())
            .Replace(ServiceDescriptor.Scoped<IAuditEntryWrites, SignedRetentionReader>());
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
    /// Maps the module endpoints under its own <c>MapGroup</c> (05 §3.3): the audit log (<c>GET /audit-entries</c>, BLK-F1-003 part 3c-3c), the data
    /// processing agreement (<c>GET /dpa</c>, <c>POST /dpa/accept</c>, BLK-F1-020 part 20c), the agreements of the employers (<c>/agreements</c>, part
    /// 20d), their privacy notices (<c>/privacy-notices</c>, part 20e), the agreement as the person answers it (<c>/me/agreement</c>, part 20f-1) and the
    /// legal holds (<c>/legal-holds</c>, BLK-F1-033 part 33d). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapComplianceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapAuditEndpoints().MapDpaEndpoints().MapAgreementEndpoints().MapPrivacyNoticeEndpoints().MapMyAgreementEndpoints()
            .MapMyPrivacyNoticeEndpoints().MapLegalHoldEndpoints();
    }
}
