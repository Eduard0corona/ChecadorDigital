[assembly: AssemblyFixture(typeof(Jornada.IntegrationTests.Support.TelemetryIsolation))]

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The identity host built here (<see cref="IdentityServer"/>) runs the shared defaults: a developer machine may export telemetry settings (Application
/// Insights, an OTLP collector), so they are neutralized once, before any test of the assembly, as in Jornada.Api.Tests.
/// </summary>
public sealed class TelemetryIsolation
{
    public TelemetryIsolation()
    {
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_CONNECTION_STRING", string.Empty);
        Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", string.Empty);
    }
}
