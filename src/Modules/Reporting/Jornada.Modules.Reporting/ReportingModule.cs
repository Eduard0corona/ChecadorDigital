using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Reporting.Contracts.Exports;
using Jornada.Modules.Reporting.Contracts.IntegrationEvents;
using Jornada.Modules.Reporting.DailyFacts;
using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Exports;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Reports;
using Jornada.Modules.Reporting.Retention;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Reporting;

/// <summary>
/// Reporting module (05 §3.2): daily and weekly facts, unit and period aggregates, close snapshots, dashboards, asynchronous exports, the authority export and payroll layouts. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class ReportingModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "rep";

    /// <summary>
    /// Registers the module in the container: the context of the <c>rep</c> schema (BLK-F1-017 part 17f-1), the command and query handlers and
    /// validators of this assembly (the exports of part 29e), the limit of the exports in progress of a tenant (part 29e-3) and the handler of the personal
    /// data of the daily facts (BLK-F1-033 part 33i-1d-1).
    /// </summary>
    public static IServiceCollection AddReportingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Wrong limits fail the start of the host, not the first export.
        services.AddOptions<ExportQueueLimits>()
            .BindConfiguration(ExportQueueLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:Exports: InProgress va de 1 a 10000 y RetryAfterSeconds de 1 a 3600.")
            .ValidateOnStart();
        services.AddTenantDbContext<ReportingDbContext>(Schema);

        // The boards of today compute inside the factory of their cache, with a scope of their own (parts 32c-1 and 32c-2). The module registers the
        // cache itself, as Organization does: a host or a test that loads Reporting without Organization must still build its handlers (idempotent).
        services.AddHybridCache();
        services.TryAddScoped<TodayBoardReader>();
        services.TryAddScoped<TeamTodayReader>();
        services.TryAddScoped<ITeamTodayBoards, TeamTodayBoards>();

        // What a scope reaches on the date of each row (S6, D54 DD-1): the reports on screen and "Mi equipo hoy" of a past date read the same reach.
        services.TryAddScoped<ReportReaches>();

        // The report as the screen builds it, for the request of its asynchronous export and its generation (BLK-F1-032 part 32i-1), which also read the
        // workers its rows hold.
        services.TryAddScoped<GetReportHandler>();

        // The end of the generation of an export (part 29g-3), published with no consumer yet (ADR-IMP-008): the worker marks its messages processed.
        // 07 §5.2 gives it to Notifications, whose block removes this line.
        services.AddIntegrationEventWithoutConsumer<ExportCompletedV1>();

        // The package of the access of an ARCO request is Compliance's (BLK-F1-033 part 33i-1a): without it, an export of that kind fails instead of being
        // written without its data; the registration of Compliance replaces this one, whatever the order of the modules.
        services.TryAddScoped<IArcoAccessPackages, UnconfiguredArcoAccessPackages>();

        // The personal data of rep.DailyEmployeeFact (BLK-F1-033 part 33i-1d-1, D56): the handler of the pair category–store of the inventory of
        // Compliance, which the pipeline and the package of the access resolve. It reads only through the context of the module.
        services.AddScoped<IPersonalDataHandler, DailyEmployeeFactHandler>();
        return services.AddJornadaApplication(typeof(ReportingModule).Assembly);
    }

    /// <summary>
    /// Registers what only the API needs to issue the download links of the exports and to download their files (D39, SEC-054; BLK-F1-029 parts 29i-1
    /// and 29i-2): the key of <c>Exports:DownloadLinkKey</c> and the container of <c>Exports:ContainerUri</c>, validated at the start of the host (both
    /// fail closed outside Development and the tests, where the key is ephemeral and the container may be missing). The worker issues no links and
    /// serves no downloads, so it does not need the key.
    /// </summary>
    /// <remarks>
    /// After <c>AddJornadaExportFiles</c>, whose store of the container is the one the downloads read; without a container (Development, the tests) the
    /// store registered here fails any use, because no export completes there.
    /// </remarks>
    public static IServiceCollection AddReportingDownloads(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddScoped<IExportBlobStore, UnconfiguredExportBlobStore>();
        services.AddOptions<ExportDownloadOptions>().BindConfiguration(ExportDownloadOptions.SectionName).ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<ExportDownloadOptions>, ExportDownloadOptionsSetup>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ExportDownloadOptions>, ExportDownloadOptionsValidator>());
        return services;
    }

    /// <summary>
    /// Registers what only the worker runs of the module: the consumer that rebuilds the daily fact of each date whose workdays were recalculated
    /// (<see cref="WorkdayRecalculatedV1"/>, BLK-F1-017 part 17f-2), the nightly reconciliation of the daily fact of each tenant (part 17f-3) and, with the
    /// store of the files of the exports (<c>AddJornadaExportFiles</c> with <c>Exports:ContainerUri</c>, before this), the generation of the exports in the
    /// queue <c>exports</c> (<see cref="ExportRequestedV1"/>, BLK-F1-029 part 29g-3), which writes the evidence package of each one
    /// (<see cref="EvidencePackageWriter"/>, BLK-F1-030 part 30d-2), and the daily cleanup of the exports whose files expired (part 29i-3): without a store
    /// there is nowhere to write their files, nothing is registered, the worker marks the requests processed (ADR-IMP-008) and the exports wait in the
    /// queue. It needs <see cref="AddReportingModule"/>, the queries of Attendance, Organization, TimeTracking and Integrity, the evidence of Integrity
    /// (<c>IIntegrityEvidence</c>, <c>AddIntegrityModule</c>), the signer of the manifests (<c>IManifestSigner</c>, <c>AddJornadaManifestSigning</c>), the
    /// templates and the tenants of Platform, and Hangfire. Without a store it registers the one that fails any use, only so that every handler of the
    /// module resolves: the worker downloads nothing. The package of an ARCO access (BLK-F1-033 part 33i-1a) is read through
    /// <see cref="IArcoAccessPackages"/>, which <c>AddComplianceModule</c> registers; without it, an export of that kind fails
    /// with <c>ArcoAccessNotComposed</c>.
    /// </summary>
    public static IServiceCollection AddReportingWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddIntegrationEventConsumer<WorkdayRecalculatedV1, WorkdayRecalculatedConsumer>();
        services.AddIntegrationEventConsumer<WorkdayInputsChangedV1, PunchStatusChangedConsumer>();
        services.TryAddScoped<DailyFactReconciliationJob>();
        services.TryAddScoped<DailyFactReconciliationFanOut>();
        services.AddHostedService<DailyFactReconciliationSchedule>();

        // The exports other modules ask for (RequestExportV1: the access of an ARCO request, BLK-F1-033 part 33i-1a) are queued with or without a store.
        services.AddIntegrationEventConsumer<RequestExportV1, RequestExportConsumer>();
        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IExportBlobStore)))
        {
            services.AddIntegrationEventConsumer<ExportRequestedV1, ExportRequestedConsumer>();
            services.TryAddScoped<IExportGenerationJobs, HangfireExportGenerationJobs>();
            services.TryAddScoped<AuthorityExportGenerator>();
            services.TryAddScoped<EvidencePackageWriter>();
            services.TryAddScoped<ReportExportGenerator>();
            services.TryAddScoped<ArcoAccessExportGenerator>();
            services.TryAddScoped<GenerateExportJob>();
            services.TryAddScoped<ExpiredExportsJob>();
            services.TryAddScoped<ExpiredExportsFanOut>();
            services.AddHostedService<ExpiredExportsSchedule>();
        }
        else
        {
            // Without a store (Development, the tests) nothing can generate an export, and a request the worker does not know would be retried until it
            // is poison (ADR-IMP-008): it is declared without consumer, its message is marked processed and the export stays queued.
            services.AddIntegrationEventWithoutConsumer<ExportRequestedV1>();
        }

        // The worker serves no downloads, but AddJornadaApplication registers every handler of the module, the download among them (part 29i-2): without a
        // container its store is the one that fails any use, after the check above, so the generation stays unregistered.
        services.TryAddScoped<IExportBlobStore, UnconfiguredExportBlobStore>();
        return services;
    }

    /// <summary>
    /// Applies the migrations of the <c>rep</c> schema (06 §3.11: today the daily fact of each worker). Only <c>Jornada.DbMigrator</c> calls it (06 §9.1).
    /// </summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return ReportingDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints: the exports of API-Exports (BLK-F1-029 part 29e), the boards of today (BLK-F1-032 parts 32c-1 and 32c-2), the reports
    /// on screen of API-Reports (part 32d-1) and the summary of the worker (BLK-F1-027 part 27b-2). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapExportEndpoints().MapDashboardEndpoints().MapReportEndpoints().MapMySummaryEndpoints();
    }
}
