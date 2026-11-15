using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jornada.Api.Tests;

/// <summary>
/// The real <c>Jornada.Api</c> host (its own <c>Program</c>, all ten modules) running in memory. Nothing is replaced: what these
/// tests exercise is what ships. Development is the default environment, which gives the host its ephemeral pseudonymization key;
/// no key is ever written in the repository (a Production host gets a random one generated here, in memory).
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _environment;
    private readonly bool _withTestEndpoints;
    private readonly string? _pseudonymizationKey;

    static ApiFactory()
    {
        // A developer machine may export telemetry settings (Application Insights, an OTLP collector): neutralize them so the tests
        // never send anything out and never depend on the machine. The configuration is read while the host is being composed, which
        // is before any ConfigureAppConfiguration callback could override it, hence the environment.
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_CONNECTION_STRING", string.Empty);
        Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", string.Empty);
    }

    /// <summary>The real host as it is in Development, without any test endpoint.</summary>
    public ApiFactory()
        : this("Development", withTestEndpoints: false, pseudonymizationKey: null)
    {
    }

    /// <param name="environment">Hosting environment of the host.</param>
    /// <param name="withTestEndpoints">Whether <see cref="TestEndpoints"/> are mapped behind the real pipeline.</param>
    /// <param name="pseudonymizationKey">Base 64 key for <c>Telemetry:Pseudonymization:Key</c>, or <c>null</c> to leave it unset.</param>
    protected ApiFactory(string environment, bool withTestEndpoints, string? pseudonymizationKey)
    {
        _environment = environment;
        _withTestEndpoints = withTestEndpoints;
        _pseudonymizationKey = pseudonymizationKey;
    }

    /// <summary>Everything the logging pipeline of the host handed to a provider.</summary>
    internal CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(_environment);
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        if (_pseudonymizationKey is not null)
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Telemetry:Pseudonymization:Key"] = _pseudonymizationKey,
                ["Telemetry:Pseudonymization:KeyId"] = "1",
            }));
        }

        if (_withTestEndpoints)
        {
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestEndpoints.StartupFilter>());
        }
    }
}

/// <summary>The real host in Development plus <see cref="TestEndpoints"/>, mapped through the host's own pipeline so every middleware applies.</summary>
public sealed class TestEndpointsApiFactory : ApiFactory
{
    public TestEndpointsApiFactory()
        : base("Development", withTestEndpoints: true, pseudonymizationKey: null)
    {
    }
}

/// <summary>The real host as in Production (not Development) with a configured key, plus <see cref="TestEndpoints"/>.</summary>
public sealed class ProductionApiFactory : ApiFactory
{
    public ProductionApiFactory()
        : base("Production", withTestEndpoints: true, pseudonymizationKey: Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
    {
    }
}

/// <summary>The real host as in Production with NO pseudonymization key: it must refuse to start.</summary>
public sealed class ProductionWithoutKeyApiFactory : ApiFactory
{
    public ProductionWithoutKeyApiFactory()
        : base("Production", withTestEndpoints: false, pseudonymizationKey: null)
    {
    }
}
