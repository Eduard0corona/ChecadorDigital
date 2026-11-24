[assembly: AssemblyFixture(typeof(Jornada.Api.Tests.TelemetryIsolation))]

namespace Jornada.Api.Tests;

/// <summary>
/// A developer machine may export telemetry settings (Application Insights, an OTLP collector): they are neutralized once, before any test of the assembly
/// runs, so no host built here (the Api through <see cref="ApiFactory"/>, and Identity and the Worker, which the smoke tests build directly) ever sends anything
/// out or depends on the machine. The configuration is read while a host is being composed, before any callback could override it, hence the environment.
/// An assembly fixture of xUnit v3, not a static constructor of one test class: classes run in parallel and in no fixed order, so a static constructor would
/// leave the first host built by another class with the exporter of the machine.
/// </summary>
public sealed class TelemetryIsolation
{
    public TelemetryIsolation()
    {
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_CONNECTION_STRING", string.Empty);
        Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", string.Empty);
    }
}
