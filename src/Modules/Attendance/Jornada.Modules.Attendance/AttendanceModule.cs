using Jornada.Modules.Attendance.Workdays;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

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
    /// Registers the module in the container: the reading of the inputs of the calculation of a workday (BLK-F1-017), and the command and query handlers
    /// and validators of this assembly (none yet).
    /// </summary>
    public static IServiceCollection AddAttendanceModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddScoped<WorkdayInputsReader>();
        return services.AddJornadaApplication(typeof(AttendanceModule).Assembly);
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
