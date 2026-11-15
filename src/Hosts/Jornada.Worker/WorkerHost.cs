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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jornada.Worker;

/// <summary>
/// Composition root of the worker host (BLK-F0-003): the shared services and the ten modules. It lives in a method, not in the
/// top-level statements of <c>Program</c>, so a test can build it and check the container without starting a process.
/// Background processing (outbox dispatcher, Hangfire server, jobs) arrives with BLK-F0-005 and the module blocks.
/// SUPUESTO: no HTTP health endpoint. The standard Aspire worker template has none (Aspire watches the process), and the probes of
/// 05 §16 are for the Api and Identity hosts. When a job host needs readiness (Hangfire), BLK-F0-005 decides how to expose it.
/// </summary>
public static class WorkerHost
{
    /// <summary>Creates the host builder with the shared defaults, time, the application layer and every module registered.</summary>
    /// <param name="args">Command-line arguments (the environment can be given as <c>--environment</c>).</param>
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        builder.AddServiceDefaults();
        builder.Services.AddJornadaTime();

        // Modules register their own handlers and validators (each AddXModule scans its assembly), so no assembly is listed here.
        builder.Services.AddJornadaApplication();
        builder.Services
            .AddPlatformModule()
            .AddOrganizationModule()
            .AddComplianceModule()
            .AddSchedulingModule()
            .AddTimeTrackingModule()
            .AddAttendanceModule()
            .AddRequestsModule()
            .AddReportingModule()
            .AddNotificationsModule()
            .AddIntegrityModule();

        return builder;
    }
}
