using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts.IntegrationEvents;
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
    /// (BLK-F1-017), the attendance by date that other modules query (<see cref="IAttendanceQueries"/>, part 17f-2), and the command and query handlers
    /// and validators of this assembly (today the recalculation of the workdays of a date).
    /// </summary>
    public static IServiceCollection AddAttendanceModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddTenantDbContext<AttendanceDbContext>(Schema);
        services.AddScoped<WorkdayInputsReader>();
        services.AddScoped<IAttendanceQueries, AttendanceQueries>();

        // MissingPunchDetectedV1 is consumed by Notifications (N-14, BLK-F1-021 part 21e-2), which removed its declaration without consumer (ADR-IMP-008).
        // MissingPunchEscalatedV1 (RN-025, D59; BLK-F1-017 part 17d-3b) has no consumer yet: the worker marks its messages processed, and the reconciliation
        // of Notifications recovers what they did not deliver. 07 §5.2 gives it to Notifications, whose part 21g removes this line.
        services.AddIntegrationEventWithoutConsumer<MissingPunchEscalatedV1>();
        return services.AddJornadaApplication(typeof(AttendanceModule).Assembly);
    }

    /// <summary>
    /// Registers what only the worker runs of the module (after <see cref="AddAttendanceModule"/>, <c>AddOutboxDispatcher</c> and the Hangfire client): the
    /// consumer of <c>WorkdayInputsChangedV1</c> that queues the dates to recalculate in <c>att.RecalcQueue</c>, the one of <c>AgreementAcceptedV1</c> that
    /// queues those an acceptance of the agreement of register can tie (BLK-F1-020 part 20h), the job of the tenant that recalculates
    /// them, in the queue <c>recalc</c> (05 §9.2, §11.2; BLK-F1-017 part 17c-2), and the recurring <c>MissingPunchDetectionJob</c> that queues the open
    /// workdays whose deadline passed, every 5 minutes and per tenant, in the queue <c>default</c> (05 §9.2, RN-025 a; part 17d-2), and since part 17d-3b
    /// escalates the missing punches whose deadline passed behind the switch of the platform <c>Attendance:MissingPunchEscalation:Enabled</c>, off by
    /// default (<see cref="MissingPunchEscalationOptions"/>; RN-025, D59). It needs the <c>ITenantDirectory</c> of the Platform module.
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
    /// Maps the module endpoints. There are none yet: the first functional block of the module adds them under its own
    /// <c>MapGroup</c> (05 §3.3). Returns the same builder to allow chaining.
    /// </summary>
    public static IEndpointRouteBuilder MapAttendanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints;
    }
}
