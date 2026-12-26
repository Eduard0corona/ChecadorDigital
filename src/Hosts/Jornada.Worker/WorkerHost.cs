using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Attendance;
using Jornada.Modules.Compliance;
using Jornada.Modules.Integrity;
using Jornada.Modules.Notifications;
using Jornada.Modules.Organization;
using Jornada.Modules.Platform;
using Jornada.Modules.Reporting;
using Jornada.Modules.Requests;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jornada.Worker;

/// <summary>
/// Composition root of the worker host (BLK-F0-003): the shared services and the ten modules. It lives in a method, not in the
/// top-level statements of <c>Program</c>, so a test can build it and check the container without starting a process.
/// Background processing: the outbox dispatcher and the Hangfire server (BLK-F0-005); the jobs themselves arrive with the module blocks.
/// The only HTTP endpoints are the probes of ServiceDefaults (<c>/health</c> and <c>/alive</c>): App Service runs the worker as a container
/// and restarts one that does not answer its HTTP ping, and its health check reads <c>/alive</c> (BLK-F0-008). The app has no public access
/// nor private endpoint (05 §18.3), so only the platform reaches them.
/// </summary>
public static class WorkerHost
{
    /// <summary>
    /// The ten modules in the order of 05 §3.2, as a list a test can compare with the one of the Api (<c>ModuleRegistration</c>): written as a chain of calls,
    /// a module dropped from the worker went unnoticed. The worker registers modules and maps no endpoint, so it keeps its own list of names and
    /// <c>Add{X}Module</c> calls.
    /// </summary>
    internal static IReadOnlyList<(string Name, Func<IServiceCollection, IServiceCollection> Add)> Modules { get; } =
    [
        ("Platform", PlatformModule.AddPlatformModule),
        ("Organization", OrganizationModule.AddOrganizationModule),
        ("Compliance", ComplianceModule.AddComplianceModule),
        ("Scheduling", SchedulingModule.AddSchedulingModule),
        ("TimeTracking", TimeTrackingModule.AddTimeTrackingModule),
        ("Attendance", AttendanceModule.AddAttendanceModule),
        ("Requests", RequestsModule.AddRequestsModule),
        ("Reporting", ReportingModule.AddReportingModule),
        ("Notifications", NotificationsModule.AddNotificationsModule),
        ("Integrity", IntegrityModule.AddIntegrityModule),
    ];

    /// <summary>Creates the host builder with the shared defaults, time, the application layer and every module registered.</summary>
    /// <param name="args">Command-line arguments (the environment can be given as <c>--environment</c>).</param>
    public static WebApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // The Server response header only advertises the web server (and version) to whoever scans the host.
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.AddServerHeader = false);

        builder.AddServiceDefaults();
        builder.Services.AddJornadaTime();

        // Modules register their own handlers and validators (each AddXModule scans its assembly), so no assembly is listed here.
        builder.Services.AddJornadaApplication();

        // The multi-tenant persistence (05 §4.3) and the dispatcher of the outbox (05 §9.1): each message runs its consumers inside its own tenant.
        builder.Services.AddJornadaPersistence(builder.Configuration);
        builder.Services.AddOutboxDispatcher();
        builder.Services.AddJornadaJobServer(); // Hangfire on the queues of 05 §9.2; each job runs inside its TenantId (TenantJobFilter)

        // The tzdb that can be updated without a deployment (05 §12): the store of the versions (Tzdb:ContainerUri) and, with it, the weekly TzdbUpdateJob.
        builder.Services.AddJornadaTzdb(builder.Configuration);
        builder.Services.AddJornadaTzdbUpdates();

        // The envelope encryption of the personal data (ADR-004): the handlers of the workers of the Organization module encrypt and decrypt CURP, RFC
        // and NSS, so every host of the module provides it (Key Vault outside Development, Encryption:KeyVaultUri).
        builder.Services.AddJornadaEncryption(builder.Configuration, builder.Environment);

        // The actor of the audit log (BLK-F1-003 part 3c-2b): no person acts in the worker, so what its jobs and reactions record names the system.
        builder.Services.AddSingleton<IAuditActorAccessor, SystemAuditActorAccessor>();
        foreach (var module in Modules)
        {
            module.Add(builder.Services);
        }

        // What only the worker runs of a module: the monthly loads of the local bases of the networks of anonymizers (05 §7.6, BLK-F1-007 part 7d) and,
        // with the container of the base maps (Basemaps:ContainerUri), of the municipalities of INEGI (05 §7.2, BLK-F1-010 part 10c-3).
        builder.Services.AddJornadaBasemaps(builder.Configuration);
        builder.Services.AddPlatformWorker();

        // And the signals added to a punch after it was recorded (05 §7.1 step 9, BLK-F1-018): the consumer of AddRiskSignalV1 of other modules (part 18b)
        // and the detector of impossible travel on PunchRecordedV1 (part 18d).
        builder.Services.AddTimeTrackingWorker();

        // And the recalculation of the workdays (05 §11.2, BLK-F1-017 part 17c-2): the consumer that queues the dates whose inputs changed and the job of
        // each tenant that recalculates them.
        builder.Services.AddAttendanceWorker();

        // And the approvals of the subjects of other modules (ADR-020, BLK-F1-019 part 19h-1): the consumer of OpenApprovalV1 that opens their first step;
        // and the recurring seed of the default routes of approval in every tenant in operation (06 ENT-ApprovalRoute, BLK-F2-004 part 4h-2b-2).
        builder.Services.AddRequestsWorker();

        // And the daily fact of each worker (05 §11.1, BLK-F1-017 part 17f-2): the consumer that rebuilds the date whose workdays were recalculated.
        // With the container of the exports (Exports:ContainerUri), the files the exports write (05 §11.4, BLK-F1-029 part 29g-2).
        builder.Services.AddJornadaExportFiles(builder.Configuration);
        builder.Services.AddReportingWorker();

        // And the notifications of the events of F1 to the worker (05 §10.2, BLK-F1-021 part 21e-1): the consumers of the corrections, in-app only while
        // push and e-mail are off (D58, D60).
        builder.Services.AddNotificationsWorker();

        // And the invitations by e-mail (D58, BLK-F1-009 part 9e): the job of the queue notifications that issues each code and sends it through the e-mail
        // of Notifications. Only with e-mail on does the worker issue codes, with the pepper of Activation:CodePepper (Key Vault, validated at start, fails
        // closed outside Development); with it off the worker needs no pepper and its job sends nothing.
        // And the validation of the imports (05 §9.2, D57; BLK-F1-009 part 9f-2b): the job of the queue imports reads each CSV from the container imports
        // (Imports:ContainerUri). Without it the job cannot read and is retried; Imports:Enabled stays off, so no upload reaches it.
        builder.Services.AddJornadaImportFiles(builder.Configuration);
        builder.Services.AddOrganizationWorker();
        if (NotificationsModule.EmailEnabled(builder.Configuration))
        {
            builder.Services.AddActivationCodeIssuing();
        }

        // And the signature of the manifest of the evidence packages with the active key export-signing-v{n} of Key Vault (Exports:Signing; 05 §5.7,
        // ADR-IMP-011), local keys only in Development: the job of the queue exports signs with it (BLK-F1-030 parts 30b and 30d).
        builder.Services.AddJornadaManifestSigning(builder.Configuration, builder.Environment);

        // With the container anchors of the WORM account (Anchors:ContainerUri), where the daily anchors are written once (05 §5.6, BLK-F1-015 part 15c),
        // the job of 00:10 UTC that writes them (part 15d), over the tenants with a ledger (all but the purged) that this host reads from Platform for it,
        // and the job of 00:40 UTC that writes the root of the platform from them (BLK-F1-031 part 31g-2), the only one that writes outside a tenant.
        builder.Services.AddJornadaAnchorStore(builder.Configuration);
        builder.Services.AddJornadaPlatformAnchorStore();
        builder.Services.TryAddScoped<ILedgerTenants, LedgerTenants>();
        builder.Services.AddIntegrityWorker();
        return builder;
    }

    /// <summary>Builds the host and maps the probes, its only endpoints.</summary>
    /// <param name="builder">The builder of <see cref="CreateBuilder"/>.</param>
    public static WebApplication Build(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var app = builder.Build();
        app.MapDefaultEndpoints();
        return app;
    }
}
