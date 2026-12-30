using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Platform.Contracts.IntegrationEvents;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.Modules.Requests.Requests;
using Jornada.Modules.Requests.Retention;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Requests;

/// <summary>
/// Requests module (05 §3.2): requests with approval routes, delegations, vacation balances and the approval engine of every module (the Requests.Contracts.Approvals port, ADR-020). It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class RequestsModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "req";

    /// <summary>
    /// Registers the module in the container: the context of the <c>req</c> schema (BLK-F1-019 part 19h-1), the handlers of the personal data of its
    /// stores (BLK-F1-033 parts 33i-1e-2b and 33i-1e-3) and the command and query handlers and validators of this assembly (today the inbox of approvals).
    /// </summary>
    public static IServiceCollection AddRequestsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<RequestsDbContext>(Schema);

        // The personal data of the stores of req (parts 33i-1e-2b, 33i-1e-3 and 33i-1e-4, D56): one handler per pair category–store of the inventory, which the
        // pipeline and the package of the access resolve. They read only through the context of the module, and find the user of the worker in
        // identity.TenantMembership (IEmployeeAccounts, registered once whatever the order of the modules).
        services.AddEmployeeAccounts();
        services.AddScoped<IPersonalDataHandler, ApprovalStepHandler>();
        services.AddScoped<IPersonalDataHandler, RequestNoteHandler>();
        services.AddScoped<IPersonalDataHandler, ApprovalDelegationHandler>();
        services.AddScoped<IPersonalDataHandler, ApprovalEscalationHandler>();
        services.AddScoped<IPersonalDataHandler, RequestHandler>();
        services.AddScoped<IPersonalDataHandler, RequestEventHandler>();
        services.AddScoped<IPersonalDataHandler, ApprovalRouteSnapshotHandler>();

        // The routes of approval (BLK-F2-004 part 4h-1): their seed and the route that applies to a worker, for /approval-routes (4h-2a) and the port (4i).
        services.AddScoped<ApprovalRouteCatalog>();
        services.AddScoped<TenantCalendar>();

        // Whether the routes of the tenant are provisioned (part 4h-2b-3b): approval-preview says it, and the opening of a flow (4i) waits for it.
        services.AddScoped<IApprovalRoutesReadiness, ApprovalRoutesReadiness>();

        // The opening of the next level of a route (part 4i-3a), published with no consumer yet (ADR-IMP-008): 07 §5.2 gives it to Notifications, whose
        // block removes this line.
        services.AddIntegrationEventWithoutConsumer<ApprovalStepOpenedV1>();
        return services.AddJornadaApplication(typeof(RequestsModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddRequestsModule"/> and <c>AddOutboxDispatcher</c>): the consumers of the
    /// commands of other modules, <c>OpenApprovalV1</c>, which opens the first level of the route of a subject (ADR-020; BLK-F1-019 part 19h-1), and
    /// <c>CancelApprovalV1</c>, which cancels its pending steps when the subject no longer waits for them (part 19h-2), and the consumer of
    /// <c>ManagerChangedV1</c> of Organization, which moves the pending steps of the worker to their new manager (RN-205; BLK-F2-004 part 4d). The first one
    /// needs the <c>IApprovalSubjectProvider</c> of each type of subject, which the module that owns it registers (TimeTracking: <c>PunchCorrection</c>).
    /// Since BLK-F2-004 part 4h-2b-2, also the recurring seed of the default routes of approval in every tenant in operation (06 ENT-ApprovalRoute), and
    /// since part 4h-2b-3a the consumer of <c>TenantCreatedV1</c> of Platform, which seeds them when a tenant is created (06 §9.3); the hourly job stays as
    /// the reconciliation.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddRequestsWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddIntegrationEventConsumer<OpenApprovalV1, OpenApprovalConsumer>();

        // Whether the opening freezes the route of the subject (part 4i-1): off by default, from the section Approvals of the host.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<ApprovalFlowOptions>, ApprovalFlowOptionsSetup>());
        services.AddIntegrationEventConsumer<CancelApprovalV1, CancelApprovalConsumer>();
        services.AddIntegrationEventConsumer<ManagerChangedV1, ManagerChangedConsumer>();
        services.AddIntegrationEventConsumer<TenantCreatedV1, TenantCreatedConsumer>();

        // The seed of the default routes in the tenants that exist (part 4h-2b-2): a fan-out every hour, and a job per tenant with its scope.
        services.TryAddScoped<SeedApprovalRoutesFanOut>();
        services.TryAddScoped<SeedApprovalRoutesJob>();
        services.AddHostedService<SeedApprovalRoutesSchedule>();
        return services;
    }

    /// <summary>
    /// Applies the migrations of the <c>req</c> schema (06 §3.8: today the steps of the approvals). Only <c>Jornada.DbMigrator</c> calls it (06 §9.1).
    /// </summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return RequestsDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// The backfill of the frozen routes of the flows that 19h opened or reassigned (06 ENT-ApprovalStep, «Flujos en curso al desplegar 4i»; BLK-F2-004 part
    /// 4i-2b), tenant by tenant: only <c>Jornada.DbMigrator</c> calls it, and only when <c>Approvals:BackfillRoutes</c> is true. Idempotent.
    /// </summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="tenants">The tenants of <c>plat.Tenant</c>.</param>
    /// <param name="cancellationToken">Cancels the run between subjects.</param>
    /// <returns>How many instances it opened and how many revisions it reconstructed: (0, 0) once nothing is pending.</returns>
    public static async Task<(int Backfilled, int Reconstructed)> BackfillApprovalRoutesAsync(
        string connectionString, IEnumerable<TenantId> tenants, CancellationToken cancellationToken)
    {
        var result = await ApprovalRouteBackfill.RunAsync(connectionString, tenants, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        return (result.Backfilled, result.Reconstructed);
    }

    /// <summary>
    /// Maps the module endpoints under their own <c>MapGroup</c> (05 §3.3): the inbox and the decisions of approvals (API-Approvals, BLK-F1-019 parts 19h-1
    /// and 19h-3), the delegations (BLK-F2-004 part 4c-1), the routes of approval (API-Admin-Policies, part 4h-2a) and the reads of the requests
    /// (API-Requests, part 4e-2a). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapRequestsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapApprovalEndpoints().MapApprovalDelegationEndpoints().MapRequestEndpoints().MapApprovalRouteEndpoints();
    }
}
