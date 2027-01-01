using Jornada.Application.Authorization;
using Jornada.Infrastructure;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Identity.Activation;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Contracts.NotificationRequests;
using Jornada.Modules.Organization.Access;
using Jornada.Modules.Organization.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Contracts.Recipients;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Geofences;
using Jornada.Modules.Organization.Importing;
using Jornada.Modules.Organization.Invitations;
using Jornada.Modules.Organization.Kiosks;
using Jornada.Modules.Organization.Network;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Policies;
using Jornada.Modules.Organization.Recipients;
using Jornada.Modules.Organization.Retention;
using Jornada.Modules.Organization.Structure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jornada.Modules.Organization;

/// <summary>
/// Organization module (05 §3.2): employers, work sites, geofences, departments, teams, employees, employments, direct managers, scoped roles, policy groups and kiosks. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class OrganizationModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "org";

    /// <summary>
    /// Registers the module in the container: the context of the <c>org</c> schema, the roles of a person with their cache (<see cref="IAssignedRoles"/>,
    /// 05 §8.5), the structure of the organization for the scope of a permission (<see cref="IEmployeeScopeFilter"/>, 05 §4.6) with the reach of a manager
    /// (<see cref="IManagerReachPolicy"/>), its queries for other modules
    /// (<see cref="IOrganizationQueries"/> and the recipients of a notification, <see cref="IRecipientQueries"/>, 05 §3.4) and the command and query
    /// handlers and validators of this assembly (the structure of BLK-F1-002). The host provides the persistence
    /// (<c>AddJornadaPersistence</c>) and the clock (<c>AddJornadaTime</c>).
    /// </summary>
    public static IServiceCollection AddOrganizationModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<OrganizationDbContext>(Schema);
        services.AddHybridCache();
        services.AddScoped<IAssignedRoles, AssignedRolesReader>();
        services.AddScoped<IPersonAccess, PersonAccessReader>();
        services.AddScoped<IEmployeeScopeFilter, OrganizationScopeFilter>();
        services.AddScoped<IManagerReachPolicy, DirectReportsPolicy>();
        services.AddScoped<Importing.ImportCommitAuthority>();
        services.AddScoped<IOrganizationQueries, OrganizationQueries>();

        // The fallback of RN-203 for whoever a step waits for (BLK-F2-004 part 4j-2): read by the calendar of Requests, nothing else yet.
        services.AddScoped<IFallbackBusinessHours, FallbackBusinessHoursQueries>();
        services.AddScoped<IReportStructure, ReportStructureQueries>();
        services.AddScoped<IMinorWorkers, MinorWorkerQueries>();

        // The recipients of a notification (05 §3.4, BLK-F1-021 part 21e-1): the account of the worker comes from identity.TenantMembership, which the API
        // and the worker may read (db/security/050_identity.sql), so every host that adds the module has it.
        services.AddScoped<IRecipientQueries, RecipientQueries>();
        services.AddEmployeeAccounts();

        // The people of the tenant come from the schema identity, which only the host that reads it provides (Jornada.Api). Elsewhere (the worker, whose
        // only grant is the role Employee of an activation, which needs no lookup) nobody is a member: it fails closed, and the container still resolves
        // the handlers of the module.
        services.TryAddScoped<ITenantMembers, NoTenantMembers>();

        // An activation (BLK-F1-009 part 9d-4): the worker delivers it; the API only registers it, like every host that adds the module.
        services.AddIntegrationEventConsumer<MembershipActivatedV1, MembershipActivatedConsumer>();

        // Published with no consumer yet (ADR-IMP-008): the worker marks its messages processed. 07 §5.2 gives it to Attendance, whose block removes this
        // line.
        services.AddIntegrationEventWithoutConsumer<PolicyChangedV1>();

        // The activation codes go to identity.ActivationCode with the pepper of the platform, which only the hosts that issue them have (Jornada.Api, and
        // the worker with e-mail on, AddActivationCodeIssuing). Elsewhere issuing one fails closed, and the container still resolves the handlers of the module.
        services.TryAddScoped<IActivationCodeIssuer, NoActivationCodeIssuer>();

        // The e-mail of an invitation goes through Notifications (INotificationRequests, 05 §3.4; BLK-F1-009 part 9e), which replaces this answer. Without
        // it e-mail is off: nobody is invited by e-mail, and the container still resolves the handlers of the module.
        services.TryAddSingleton<INotificationRequests, NoNotificationRequests>();

        // Whether the tenant accepted the data processing agreement (PRV-001, BLK-F1-020 part 20c) comes from Compliance, which replaces this answer.
        // Without it nobody registers, rehires or invites workers: it fails closed, and the container still resolves the handlers of the module.
        services.TryAddScoped<IDpaStatus, NoDpaStatus>();

        // The candidate short codes of a new kiosk (BLK-F1-024 part 24b), random from a cryptographic source; a test replaces them to draw a taken one.
        services.TryAddSingleton<IKioskShortCodeSource, RandomKioskShortCodeSource>();

        // An activation revokes the codes of the worker still open (a sheet printed after the redemption, before the worker delivered it): no pepper needed.
        services.AddActivationCodeRevoking();

        // The personal data of the stores of org (BLK-F1-033 part 33i-1c-1, D56): one handler per pair category–store of the inventory of Compliance, which
        // the pipeline and the package of the access resolve. They read only through the context of the module and the accounts of the workers.
        services.AddScoped<IPersonalDataHandler, EmployeeIdentificationHandler>();
        services.AddScoped<IPersonalDataHandler, EmployeeContactHandler>();
        services.AddScoped<IPersonalDataHandler, EmploymentHandler>();
        services.AddScoped<IPersonalDataHandler, EmployeeAssignmentHandler>();
        services.AddScoped<IPersonalDataHandler, ManagerAssignmentHandler>();
        services.AddScoped<IPersonalDataHandler, ManagerClosureHandler>();
        services.AddScoped<IPersonalDataHandler, TeamMembershipHandler>();
        services.AddScoped<IPersonalDataHandler, TeamLeaderHandler>();
        services.AddScoped<IPersonalDataHandler, WorkSiteResponsibleHandler>();
        services.AddScoped<IPersonalDataHandler, RoleAssignmentHandler>();
        services.AddScoped<IPersonalDataHandler, PolicyGroupMembershipHandler>();
        services.AddScoped<IPersonalDataHandler, PolicyValueHandler>();
        services.AddScoped<IPersonalDataHandler, InvitationHandler>();

        // The uploads of the imports (D57; BLK-F1-009 part 9f-2a): the limits of each tenant, and the keys of POST /imports, which only the API registers
        // (AddJornadaIdempotencyStore). Elsewhere a key is never reserved nor confirmed: it fails closed, and the container still resolves the handlers.
        services.AddOptions<ImportUploadLimits>()
            .BindConfiguration(ImportUploadLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:Imports: UploadsPerHour va de 1 a 10000, UploadsInProgress de 1 a 100, LeaseSeconds de 10 a 3600 y InProgressRetryAfterSeconds de 1 a 3600.")
            .ValidateOnStart();
        services.TryAddScoped<IUploadIdempotencyKeys, NoUploadIdempotencyKeys>();
        services.AddOptions<ImportOptions>().BindConfiguration(ImportOptions.Section);

        // The turn of the imports of each tenant (06 ENT-ImportJob; BLK-F1-009 part 9f-2b): its deadline, its takes back and its batches.
        services.AddOptions<ImportTurnOptions>()
            .BindConfiguration(ImportTurnOptions.Section)
            .Validate(static turn => turn.IsValid, "Imports:Turn: PhaseTimeoutSeconds va de 30 a 86400, RetakeLimit de 0 a 100 y RowsPerBatch de 1 a 5000.")
            .ValidateOnStart();

        services.AddSingleton<ImportUploadCleanup>();
        return services.AddJornadaApplication(typeof(OrganizationModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddOrganizationModule"/>, <c>AddOutboxDispatcher</c> and Hangfire): the invitations
    /// by e-mail (D58; BLK-F1-009 part 9e), the consumer of <see cref="InvitationEmailRequestedV1"/> and the job of the queue <c>notifications</c> that issues
    /// each code and sends it through Notifications; and the validation of the imports (part 9f-2b), the consumer of
    /// <see cref="ImportValidationRequestedV1"/> and the job of the queue <c>imports</c>, and its confirmation (part 9g-3a), the consumer of
    /// <see cref="ImportCommitRequestedV1"/> and its job in the same queue. The worker issues codes only with e-mail on, when it also registers their pepper
    /// (<c>AddActivationCodeIssuing</c>); with it off the job sends nothing and issues nothing.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddOrganizationWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<IInvitationEmailJobs, HangfireInvitationEmailJobs>();
        services.TryAddScoped<SendInvitationEmailJob>();
        services.AddIntegrationEventConsumer<InvitationEmailRequestedV1, InvitationEmailRequestedConsumer>();

        // The validation of the imports (06 ENT-ImportJob, 05 §9.2; BLK-F1-009 part 9f-2b): the consumer of ImportValidationRequestedV1 and the job of the
        // queue imports, which takes the turn of the tenant and reads the file with the store of the host (AddJornadaImportFiles).
        services.TryAddScoped<IImportValidationJobs, HangfireImportValidationJobs>();
        services.TryAddScoped<ImportValidationJob>();
        services.AddIntegrationEventConsumer<ImportValidationRequestedV1, ImportValidationRequestedConsumer>();

        // The confirmation of the imports (06 ENT-ImportJob, 05 §9.2; BLK-F1-009 part 9g-3a): the consumer of ImportCommitRequestedV1 and the job of the
        // queue imports, which takes the turn of the tenant by the order of 06 and, in this cut, halts the confirmation without applying any row.
        services.TryAddScoped<IImportCommitJobs, HangfireImportCommitJobs>();
        services.TryAddScoped<ImportCommitJob>();
        services.AddIntegrationEventConsumer<ImportCommitRequestedV1, ImportCommitRequestedConsumer>();

        // The maintenance of the imports (05 §9.2, BLK-F1-009 part 9f-2c-1): every hour, per tenant, in the queue maintenance. It deletes nothing yet.
        services.TryAddScoped<ImportMaintenanceFanOut>();
        services.TryAddScoped<ImportMaintenanceJob>();
        services.AddHostedService<ImportMaintenanceSchedule>();
        return services;
    }

    /// <summary>Applies the migrations of the <c>org</c> schema (06 §9.1: after <c>plat</c> and <c>identity</c>). Called by the DbMigrator.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return OrganizationDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints under their own <c>MapGroup</c> (05 §3.3): API-Admin-Organization, today the structure (employers, their registrations
    /// with the IMSS, work sites, departments and teams), the workers with their adscriptions and the roles of the people (BLK-F1-002), and the allowed
    /// IP ranges of a web punch (BLK-F1-007), the invitations of the workers and the CSV imports (BLK-F1-009); and the rules of verification of API-Admin-Policies (BLK-F1-005), with the people of the tenant for the
    /// administrator of its roles (BLK-F1-008). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapStructureEndpoints().MapEmployeeEndpoints().MapRoleAssignmentEndpoints().MapUserEndpoints().MapVerificationRuleEndpoints().MapPolicyGroupEndpoints()
            .MapPolicyValueEndpoints().MapAllowedIpRangeEndpoints().MapInvitationEndpoints().MapGeofenceEndpoints()
            .MapImportEndpoints();
    }
}
