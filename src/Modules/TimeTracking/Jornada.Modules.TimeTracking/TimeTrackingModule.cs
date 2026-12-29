using Jornada.Infrastructure;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.Modules.TimeTracking.Retention;
using Jornada.Modules.TimeTracking.Time;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jornada.Modules.TimeTracking;

/// <summary>
/// TimeTracking module (05 §3.2): punches, verification, risk signals, review, devices, corrections and their acceptance. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class TimeTrackingModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "time";

    /// <summary>
    /// Registers the module in the container: the context of the <c>time</c> schema and the command and query handlers and validators of this assembly
    /// (the online punch path of BLK-F1-006, its reads and the notes of the worker) and the queries of other modules. The host provides the persistence (<c>AddJornadaPersistence</c>) and
    /// the clock (<c>AddJornadaTime</c>).
    /// </summary>
    public static IServiceCollection AddTimeTrackingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<TimeTrackingDbContext>(Schema);

        // 05 §7.1 step 5: the evaluators of the methods of verification, one per method (BLK-F1-007: WebIp).
        services.AddScoped<IMethodEvaluator, WebIpEvaluator>();
        services.AddScoped<IMethodEvaluator, FreeLocationEvaluator>();
        services.AddScoped<IMethodEvaluator, GeofenceEvaluator>();

        // 05 §3.4: the queries of other modules (BLK-F1-017: the punches in force for the calculation of the workday).
        services.AddScoped<ITimeTrackingQueries, TimeTrackingQueries>();

        // The corrections the package of an authority export writes (04 REP-028 datos/correcciones.csv; BLK-F1-030 part 30e).
        services.AddScoped<ICorrectionExportQueries, CorrectionExportQueries>();

        // ADR-020: the card of a correction that the module of approvals stores with its step (BLK-F1-019 part 19h-1).
        services.AddScoped<IApprovalSubjectProvider, CorrectionApprovalSubject>();
        services.AddScoped<IApprovalSubjectValidator, CorrectionApprovalValidator>();

        // The personal data of the stores of time (BLK-F1-033 parts 33i-1b-1 and 33i-1b-2, D56): one handler per pair category–store of the inventory of
        // Compliance, which the pipeline and the package of the access resolve: the punch and what surrounds it, the corrections with their events, the
        // outcomes of the operations of the port of the objection (part 28f-2a-3) and the notes (TimeRecord), and the risk signals (RiskSignals). They read only through the context of the module.
        services.AddScoped<IPersonalDataHandler, PunchHandler>();
        services.AddScoped<IPersonalDataHandler, PunchAttemptHandler>();
        services.AddScoped<IPersonalDataHandler, PunchAnnotationHandler>();
        services.AddScoped<IPersonalDataHandler, PunchStatusChangeHandler>();
        services.AddScoped<IPersonalDataHandler, EmployeePunchStateHandler>();
        services.AddScoped<IPersonalDataHandler, PunchViewHandler>();
        services.AddScoped<IPersonalDataHandler, PunchCorrectionHandler>();
        services.AddScoped<IPersonalDataHandler, PunchCorrectionEventHandler>();
        services.AddScoped<IPersonalDataHandler, PunchCorrectionOperationOutcomeHandler>();
        services.AddScoped<IPersonalDataHandler, PunchNoteHandler>();
        services.AddScoped<IPersonalDataHandler, RiskSignalHandler>();

        // Location and Network (BLK-F1-033 part 33g-1e): their access reads through the context; their suppression and their retention by term erase only
        // through the signed procedures of retention, which only the role of retention executes (any other identity fails closed with error 229).
        services.AddScoped<SignedPunchSuppressionReader>();
        services.AddScoped<IPersonalDataHandler, PunchLocationHandler>();
        services.AddScoped<IPersonalDataHandler, PunchNetworkHandler>();
        services.AddScoped<IPersonalDataHandler, RejectedSubmissionHandler>();

        // What the module publishes that no module consumes yet (ADR-IMP-008): the worker marks their messages processed instead of retrying them until
        // they are poison. 07 §5.2 gives them to Attendance and Notifications; the block of the first consumer of each one removes its line
        // (CorrectionResolvedV1 and CorrectionReminderDueV1: Notifications, BLK-F1-021 part 21e-1; PunchStatusChangedV1: Notifications, part 21e-2).
        services.AddIntegrationEventWithoutConsumer<PunchSignalAddedV1>();
        services.AddIntegrationEventWithoutConsumer<PunchAttemptRecordedV1>();
        services.AddIntegrationEventWithoutConsumer<CorrectionRespondedV1>();
        return services.AddJornadaApplication(typeof(TimeTrackingModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddTimeTrackingModule"/> and <c>AddOutboxDispatcher</c>): the consumer of the
    /// command <c>AddRiskSignalV1</c> of other modules, which adds a signal to a punch after it was recorded (05 §7.1 step 9; BLK-F1-018 part 18b), and the
    /// detector of impossible travel, which reads <c>PunchRecordedV1</c> (RN-147; part 18d), and the deferred <c>CorrectionDeadlineJob</c> of each proposal of
    /// the employer, which <c>CorrectionProposedV1</c> schedules: its reminders and its <c>NoResponse</c> at the deadline (05 §9.2, RN-163; BLK-F1-019 part
    /// 19f); and the consumer of <c>ApprovalDecidedV1</c>, which applies the decision of the approver to a request of the worker (ADR-020; part 19h-3b).
    /// It needs the client of Hangfire.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddTimeTrackingWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddIntegrationEventConsumer<AddRiskSignalV1, AddRiskSignalConsumer>();
        services.AddIntegrationEventConsumer<PunchRecordedV1, ImpossibleTravelDetector>();
        services.AddIntegrationEventConsumer<CorrectionProposedV1, CorrectionDeadlineScheduler>();
        services.AddIntegrationEventConsumer<ApprovalDecidedV1, ApprovalDecidedConsumer>();
        services.TryAddScoped<ICorrectionDeadlineJobs, HangfireCorrectionDeadlineJobs>();
        services.TryAddScoped<CorrectionDeadlineJob>();
        return services;
    }

    /// <summary>Applies the migrations of the <c>time</c> schema (06 §9.1: after <c>plat</c>, <c>identity</c>, <c>org</c>, <c>compl</c> and <c>sched</c>). Called by the DbMigrator.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return TimeTrackingDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints on the group of the host, which enforces the permission each one declares (05 §3.3): the punches of 07 §4
    /// (<see cref="PunchEndpoints"/>: record, history, search, detail, receipt, notes and the context of the person), the corrections
    /// (<see cref="CorrectionEndpoints"/>, BLK-F1-019) and the time of the server (<c>GET /api/v1/time</c>). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapTimeTrackingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapPunchEndpoints().MapCorrectionEndpoints().MapServerTimeEndpoints();
    }
}
