using Jornada.Infrastructure;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Scheduling.Approvers;
using Jornada.Modules.Scheduling.Assignments;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.Modules.Scheduling.Contracts.Approvers;
using Jornada.Modules.Scheduling.Contracts.IntegrationEvents;
using Jornada.Modules.Scheduling.Holidays;
using Jornada.Modules.Scheduling.Overrides;
using Jornada.Modules.Scheduling.Persistence;
using Jornada.Modules.Scheduling.Retention;
using Jornada.Modules.Scheduling.Rotations;
using Jornada.Modules.Scheduling.Schedules;
using Jornada.Modules.Scheduling.WorkModes;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Modules.Scheduling;

/// <summary>
/// Scheduling module (05 §3.2): work schedules, shifts, rotations, holidays, the effective work mode of the day, business trips and the remote-work address. It is the only public entry point of the
/// assembly; every other type in it is internal (05 §3.3).
/// </summary>
public static class SchedulingModule
{
    /// <summary>
    /// SQL schema owned by this module (05 §3.2). Architecture rule 3 (05 §3.4) compares it with the schema its DbContext maps, so
    /// the value here is the single source of truth for the schema name.
    /// </summary>
    internal const string Schema = "sched";

    /// <summary>
    /// Registers the module in the container: the context of the <c>sched</c> schema, the effective schedule of a worker (RN-040, part 4d-2), their
    /// effective work mode (RN-140, part 4e-2), the queries of other modules (<see cref="ISchedulingQueries"/>, part 4f-1), the handlers of its personal
    /// data (BLK-F1-033 part 33i-1c-2) and the command and query handlers and validators of this assembly.
    /// The host provides the persistence (<c>AddJornadaPersistence</c>, with the outbox of the integration events), the clock, the audit log
    /// (Compliance), the legal parameters (Platform) and the queries of the structure (Organization).
    /// </summary>
    public static IServiceCollection AddSchedulingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<SchedulingDbContext>(Schema);
        services.AddScoped<EffectiveSchedules>();
        services.AddScoped<MinorChecks>();
        services.AddScoped<EffectiveWorkModes>();
        services.AddScoped<ISchedulingQueries, SchedulingQueries>();

        // The calendar of an approver, the only query of Scheduling the approval engine of Requests reads (ADR-020 §2, PA-F2-004-4; BLK-F2-004 part 4j-1).
        services.AddScoped<IApproverCalendar, ApproverCalendar>();

        // Published with no consumer yet (ADR-IMP-008): the worker marks its messages processed. 07 §5.2 gives it to Attendance, whose block removes this
        // line.
        services.AddIntegrationEventWithoutConsumer<ScheduleAssignmentChangedV1>();

        // The personal data of the stores of sched (BLK-F1-033 part 33i-1c-2, D56): one handler per pair category–store of the inventory of Compliance, which
        // the pipeline and the package of the access resolve. They read only through the context of the module.
        services.AddScoped<IPersonalDataHandler, ScheduleAssignmentHandler>();
        services.AddScoped<IPersonalDataHandler, HybridPatternHandler>();
        services.AddScoped<IPersonalDataHandler, WorkModeAssignmentHandler>();
        services.AddScoped<IPersonalDataHandler, ShiftOverrideHandler>();
        return services.AddJornadaApplication(typeof(SchedulingModule).Assembly);
    }

    /// <summary>Applies the migrations of the <c>sched</c> schema (06 §9.1: after <c>org</c> and <c>compl</c>). Called by the DbMigrator.</summary>
    /// <param name="connectionString">The connection string of the migrator.</param>
    /// <param name="cancellationToken">Cancels the migration.</param>
    public static Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return SchedulingDatabase.MigrateAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Maps the module endpoints under their own <c>MapGroup</c> (05 §3.3): the schedule templates (07 API-Admin-Policies <c>/work-schedules</c>,
    /// BLK-F1-004 part 4b), the holidays (<c>/holiday-calendars</c> and <c>/holidays</c>, part 4c), the assignments of schedule
    /// (<c>/schedule-assignments</c>, part 4d-1), the work modes (<c>/employees/{employeeId}/work-modes</c> and <c>/hybrid-patterns</c>, part 4e-1) and the
    /// rotations (<c>/shift-rotations</c>, BLK-F2-003 part 3e) and the changes of shift by date (<c>/employees/{employeeId}/shift-overrides</c>, part 3f).
    /// Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapSchedulingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapWorkScheduleEndpoints().MapHolidayEndpoints().MapScheduleAssignmentEndpoints().MapWorkModeEndpoints().MapShiftRotationEndpoints()
            .MapShiftOverrideEndpoints();
    }
}
