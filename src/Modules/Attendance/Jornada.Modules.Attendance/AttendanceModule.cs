using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
    /// (BLK-F1-017), the attendance by date that other modules query (<see cref="IAttendanceQueries"/>, part 17f-2), and the command and query handlers
    /// and validators of this assembly (today the recalculation of the workdays of a date).
    /// </summary>
    public static IServiceCollection AddAttendanceModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<AttendanceDbContext>(Schema);
        services.AddScoped<WorkdayInputsReader>();
        services.AddScoped<IAttendanceQueries, AttendanceQueries>();

        // Published with no consumer yet (ADR-IMP-008): the worker marks its messages processed. 07 §5.2 gives it to Notifications, whose block removes
        // this line.
        services.AddIntegrationEventWithoutConsumer<MissingPunchDetectedV1>();
        return services.AddJornadaApplication(typeof(AttendanceModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddAttendanceModule"/>, <c>AddOutboxDispatcher</c> and the Hangfire client): the
    /// consumer of <c>WorkdayInputsChangedV1</c> that queues the dates to recalculate in <c>att.RecalcQueue</c>, the one of <c>AgreementAcceptedV1</c> that
    /// queues those an acceptance of the agreement of register can tie (BLK-F1-020 part 20h), the job of the tenant that recalculates
    /// them, in the queue <c>recalc</c> (05 §9.2, §11.2; BLK-F1-017 part 17c-2), and the recurring <c>MissingPunchDetectionJob</c> that queues the open
    /// workdays whose deadline passed, every 5 minutes and per tenant, in the queue <c>default</c> (05 §9.2, RN-025 a; part 17d-2). It needs the
    /// <c>ITenantDirectory</c> of the Platform module.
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
        services.TryAddScoped<MissingPunchDetectionJob>();
        services.AddHostedService<MissingPunchDetectionSchedule>();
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
    /// Maps the module endpoints. There are none yet: the first functional block of the module adds them under its own
    /// <c>MapGroup</c> (05 §3.3). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapAttendanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints;
    }
}
