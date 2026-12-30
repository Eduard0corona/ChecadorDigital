using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Retention;
using Jornada.Modules.Attendance.Timesheets;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Attendance;

/// <summary>
/// Attendance module (05 §3.2): the calculated workday (WorkdayRecord), missing punches, late arrivals and absences, notices, justifications, detected overtime, the weekly timesheet, the objection case and pay-period close. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class AttendanceModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "att";

    /// <summary>
    /// Registers the module in the container: the context of the <c>att</c> schema, the reading of the inputs of the calculation of a workday
    /// (BLK-F1-017), the attendance by date that other modules query (<see cref="IAttendanceQueries"/>, part 17f-2), the handlers of the personal data of
    /// its stores (BLK-F1-033 part 33i-1d-1; the weekly summary, BLK-F1-028 part 28c), and the command and query handlers
    /// and validators of this assembly (today the recalculation of the workdays of a date).
    /// </summary>
    public static IServiceCollection AddAttendanceModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<AttendanceDbContext>(Schema);
        services.AddScoped<WorkdayInputsReader>();
        services.AddScoped<IAttendanceQueries, AttendanceQueries>();

        // The personal data of the stores of att (BLK-F1-033 part 33i-1d-1, D56): one handler per pair category–store of the inventory of Compliance, which
        // the pipeline and the package of the access resolve. They read only through the context of the module. The versions of the weekly summary, their
        // answers and their cases of objection have theirs since BLK-F1-028 part 28c, before any part writes a row of real data in them (D56).
        services.AddScoped<IPersonalDataHandler, WorkdayRecordHandler>();
        services.AddScoped<IPersonalDataHandler, MissingPunchHandler>();
        services.AddScoped<IPersonalDataHandler, TimesheetHandler>();
        services.AddScoped<IPersonalDataHandler, TimesheetAcknowledgementHandler>();
        services.AddScoped<IPersonalDataHandler, TimesheetObjectionCaseHandler>();
        // The events of the transitions of a case and the notes with their explanation, since BLK-F1-028 part 28f-1b-1, before /assign and /resolve write
        // them (part 28f-1b-2; D56, PA-028-19).
        services.AddScoped<IPersonalDataHandler, AttendanceEventHandler>();
        services.AddScoped<IPersonalDataHandler, AttendanceNoteHandler>();

        // The operations and the links of a case of objection, since BLK-F1-028 part 28f-2a-2, before the port and the scan of references write them (D56).
        services.AddScoped<IPersonalDataHandler, TimesheetObjectionCaseOperationHandler>();
        services.AddScoped<IPersonalDataHandler, TimesheetObjectionCaseLinkHandler>();

        // MissingPunchDetectedV1 (N-14, BLK-F1-021 part 21e-2) and MissingPunchEscalatedV1 (RN-025, D59; part 21g-1) are consumed by Notifications, which
        // removed their declarations without consumer (ADR-IMP-008).
        // TimesheetIssuedV1 (BLK-F1-028 part 28d-1): Notifications (N-24, part 28h) and Reporting (part 28i) consume it, once their parts exist (ADR-IMP-008).
        services.AddIntegrationEventWithoutConsumer<TimesheetIssuedV1>();
        // TimesheetRespondedV1 (part 28d-2, the NoResponse; part 28e, the answers of the worker): Notifications and Reporting (part 28i) consume it later.
        services.AddIntegrationEventWithoutConsumer<TimesheetRespondedV1>();
        // TimesheetObjectionCaseOpenedV1 (part 28e-1): Notifications (N-35, part 28h) and Reporting consume it later.
        services.AddIntegrationEventWithoutConsumer<TimesheetObjectionCaseOpenedV1>();

        // The answers of the worker to their weekly summary (part 28e-1): one service for the agreement and the objection.
        services.AddScoped<TimesheetAnswers>();
        // The transitions of a case of objection by HR (part 28f-1b-2): one service for /assign and /resolve.
        services.AddScoped<ObjectionCaseTransitions>();
        return services.AddJornadaApplication(typeof(AttendanceModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddAttendanceModule"/>, <c>AddOutboxDispatcher</c> and the Hangfire client): the
    /// consumer of <c>WorkdayInputsChangedV1</c> that queues the dates to recalculate in <c>att.RecalcQueue</c>, the one of <c>AgreementAcceptedV1</c> that
    /// queues those an acceptance of the agreement of register can tie (BLK-F1-020 part 20h), the job of the tenant that recalculates
    /// them, in the queue <c>recalc</c> (05 §9.2, §11.2; BLK-F1-017 part 17c-2), and the recurring <c>MissingPunchDetectionJob</c> that queues the open
    /// workdays whose deadline passed, every 5 minutes and per tenant, in the queue <c>default</c> (05 §9.2, RN-025 a; part 17d-2), and since part 17d-3b
    /// escalates the missing punches whose deadline passed behind the switch of the platform <c>Attendance:MissingPunchEscalation:Enabled</c>, off by
    /// default (<see cref="MissingPunchEscalationOptions"/>; RN-025, D59); and since BLK-F1-028 part 28d-1 the hourly <c>IssueTimesheetsJob</c> per tenant,
    /// in the queue <c>default</c> (05 §9.2, RN-169, D37), and since part 28d-2 the hourly <c>TimesheetDeadlineJob</c> per tenant (RN-188, D14). It needs the <c>ITenantDirectory</c> of the Platform module.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddAttendanceWorker(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddScoped<WorkdayRecalcRequests>();
        services.AddIntegrationEventConsumer<WorkdayInputsChangedV1, WorkdayInputsChangedConsumer>();
        services.AddIntegrationEventConsumer<AgreementAcceptedV1, AgreementAcceptedConsumer>();
        services.TryAddScoped<IWorkdayRecalculationJobs, HangfireWorkdayRecalculationJobs>();
        services.TryAddScoped<RecalculateWorkdaysJob>();
        services.TryAddScoped<MissingPunchDetectionFanOut>();
        services.AddOptions<MissingPunchEscalationOptions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<MissingPunchEscalationOptions>, MissingPunchEscalationOptionsSetup>());
        services.TryAddScoped<MissingPunchEscalator>();
        services.TryAddScoped<MissingPunchDetectionJob>();
        services.AddHostedService<MissingPunchDetectionSchedule>();
        services.TryAddScoped<IssueTimesheetsFanOut>();
        services.TryAddScoped<IssueTimesheetsJob>();
        services.AddHostedService<IssueTimesheetsSchedule>();
        services.TryAddScoped<TimesheetDeadlineFanOut>();
        services.TryAddScoped<TimesheetDeadlineJob>();
        services.AddHostedService<TimesheetDeadlineSchedule>();
        return services;
    }

    /// <summary>
    /// Applies the migrations of the <c>att</c> schema (06 §3.7: today the calculated workdays, the queue of their recalculation and the missing punches).
    /// Only <c>Jornada.DbMigrator</c> calls it (06 §9.1).
    /// </summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return AttendanceDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// The backfill of the occurrence of the missing punches (06 ENT-MissingPunch: <c>OccurrenceId = Id</c> on the rows with <c>NULL</c>, deterministic and
    /// idempotent; BLK-F1-017 part 17d-3a), tenant by tenant, each in its own scope (row-level security exempts no one). Only <c>Jornada.DbMigrator</c>
    /// calls it, on every run, right after <see cref="MigrateAsync"/>: running the migrator again repeats it.
    /// </summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="tenants">Every tenant of the platform, whatever its state.</param>
    /// <param name="cancellationToken">Cancels the backfill; what was done stays and the next run goes on.</param>
    /// <returns>How many rows took their occurrence (0 when none was left without one).</returns>
    public static Task<int> BackfillMissingPunchOccurrencesAsync(string connectionString, IEnumerable<TenantId> tenants, CancellationToken cancellationToken) =>
        MissingPunchOccurrenceBackfill.RunAsync(connectionString, tenants, cancellationToken);

    /// <summary>
    /// Maps the module endpoints, each under its own <c>MapGroup</c> (05 §3.3): since BLK-F1-022 part 22a, the reads of the calculated workday
    /// (<c>GET /me/workdays</c> and <c>GET /employees/{employeeId}/workdays</c>), and since BLK-F1-028 part 28e-1 the answers of the worker to their weekly
    /// summary (<c>POST /me/timesheets/{timesheetId}/acknowledge</c> and <c>/object</c>). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapAttendanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapWorkdayEndpoints().MapTimesheetEndpoints();
    }
}
