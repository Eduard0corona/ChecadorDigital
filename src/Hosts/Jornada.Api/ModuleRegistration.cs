using System.Reflection;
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

namespace Jornada.Api;

/// <summary>One module of the monolith as the host sees it: its public entry points and the assembly that holds it.</summary>
/// <param name="Name">Module name (the <c>X</c> of <c>Jornada.Modules.X</c>).</param>
/// <param name="Assembly">Assembly of the module (<c>Jornada.Modules.X</c>).</param>
/// <param name="Add">The module's <c>Add{X}Module</c>.</param>
/// <param name="Map">The module's <c>Map{X}Endpoints</c>.</param>
internal sealed record ModuleEntry(
    string Name,
    Assembly Assembly,
    Func<IServiceCollection, IServiceCollection> Add,
    Func<IEndpointRouteBuilder, IEndpointRouteBuilder> Map);

/// <summary>
/// Registers and maps the ten modules of the monolith (05 §3.2) from one list. A module is added to <see cref="Modules"/> when it
/// exists, never by scanning assemblies at run time: the list is the contract between the host and its modules, and a test checks it.
/// </summary>
internal static class ModuleRegistration
{
    /// <summary>The modules in the order of 05 §3.2. Registration and mapping follow this order.</summary>
    internal static IReadOnlyList<ModuleEntry> Modules { get; } =
    [
        new("Platform", typeof(PlatformModule).Assembly, PlatformModule.AddPlatformModule, PlatformModule.MapPlatformEndpoints),
        new("Organization", typeof(OrganizationModule).Assembly, OrganizationModule.AddOrganizationModule, OrganizationModule.MapOrganizationEndpoints),
        new("Compliance", typeof(ComplianceModule).Assembly, ComplianceModule.AddComplianceModule, ComplianceModule.MapComplianceEndpoints),
        new("Scheduling", typeof(SchedulingModule).Assembly, SchedulingModule.AddSchedulingModule, SchedulingModule.MapSchedulingEndpoints),
        new("TimeTracking", typeof(TimeTrackingModule).Assembly, TimeTrackingModule.AddTimeTrackingModule, TimeTrackingModule.MapTimeTrackingEndpoints),
        new("Attendance", typeof(AttendanceModule).Assembly, AttendanceModule.AddAttendanceModule, AttendanceModule.MapAttendanceEndpoints),
        new("Requests", typeof(RequestsModule).Assembly, RequestsModule.AddRequestsModule, RequestsModule.MapRequestsEndpoints),
        new("Reporting", typeof(ReportingModule).Assembly, ReportingModule.AddReportingModule, ReportingModule.MapReportingEndpoints),
        new("Notifications", typeof(NotificationsModule).Assembly, NotificationsModule.AddNotificationsModule, NotificationsModule.MapNotificationsEndpoints),
        new("Integrity", typeof(IntegrityModule).Assembly, IntegrityModule.AddIntegrityModule, IntegrityModule.MapIntegrityEndpoints),
    ];

    /// <summary>Calls <c>Add{X}Module</c> for every module (each one registers its own handlers and validators).</summary>
    internal static IServiceCollection AddJornadaModules(this IServiceCollection services)
    {
        foreach (var module in Modules)
        {
            module.Add(services);
        }

        return services;
    }

    /// <summary>Calls <c>Map{X}Endpoints</c> for every module (none exposes endpoints yet).</summary>
    internal static IEndpointRouteBuilder MapJornadaModules(this IEndpointRouteBuilder endpoints)
    {
        foreach (var module in Modules)
        {
            module.Map(endpoints);
        }

        return endpoints;
    }
}
