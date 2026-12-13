using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Jornada.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>Everything the sinks of the real telemetry pipeline received, captured in memory.</summary>
internal sealed class TelemetryCapture
{
    /// <summary>What an <see cref="ILoggerProvider"/> receives (same position as the console provider).</summary>
    public CapturingLoggerProvider Provider { get; } = new();

    /// <summary>What the OpenTelemetry log exporter reads, at batch export time.</summary>
    public ConcurrentQueue<CapturedLog> ExportedLogs { get; } = new();

    /// <summary>Records the exporter could not read when the batch was exported (see <see cref="CapturingLogExporter"/>).</summary>
    public ConcurrentQueue<string> ExportFailures { get; } = new();

    /// <summary>Metrics as the OpenTelemetry exporters receive them (after views).</summary>
    public List<MetricSnapshot> Metrics { get; } = [];

    /// <summary>
    /// Spans as the OpenTelemetry exporters receive them (after processors). Concurrent: a span of the host can end, and be exported, while a test
    /// reads this (see <see cref="CapturingActivityExporter"/>).
    /// </summary>
    public ConcurrentQueue<Activity> Activities { get; } = new();

    /// <summary>Entries of both log sinks.</summary>
    public IEnumerable<CapturedLog> AllLogs => Provider.Entries.Concat(ExportedLogs);

    /// <summary>
    /// Forces every OpenTelemetry provider to hand over what it holds to the in-memory exporters, and fails if the log exporter
    /// could not read a record.
    /// </summary>
    public void Flush(IServiceProvider services)
    {
        const int timeoutMilliseconds = 10_000;
        services.GetRequiredService<LoggerProvider>().ForceFlush(timeoutMilliseconds).ShouldBeTrue("logs must flush");
        services.GetRequiredService<MeterProvider>().ForceFlush(timeoutMilliseconds).ShouldBeTrue("metrics must flush");
        services.GetRequiredService<TracerProvider>().ForceFlush(timeoutMilliseconds).ShouldBeTrue("traces must flush");
        ExportFailures.ShouldBeEmpty("the log exporter must be able to read every attribute after the logging call returned");
    }
}

/// <summary>Builds minimal real hosts (Kestrel on an ephemeral loopback port) wired with <c>AddServiceDefaults</c>.</summary>
internal static class TestApp
{
    /// <summary>Generates a fresh random 256-bit key at run time: no key is ever written in the repository.</summary>
    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>Settings that provide a pseudonymization key, as production configuration (Key Vault) would.</summary>
    public static Dictionary<string, string?> KeySettings(string key, int keyId) => new()
    {
        [$"{PseudonymizationOptions.SectionName}:Key"] = key,
        [$"{PseudonymizationOptions.SectionName}:KeyId"] = keyId.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>
    /// Creates a web host builder with <c>AddServiceDefaults</c> applied. Environment-provided settings that would change the
    /// wiring (Application Insights, OTLP) are neutralized so the tests do not depend on the machine. The only logging providers
    /// are the capturing one (when given), the real console one (when asked) and the OpenTelemetry one that <c>AddServiceDefaults</c> adds,
    /// unless <paramref name="keepDefaultProviders"/> keeps the ones that <see cref="WebApplication.CreateBuilder(WebApplicationOptions)"/> registers.
    /// </summary>
    public static WebApplicationBuilder CreateBuilder(
        string environment = "Development",
        IReadOnlyDictionary<string, string?>? settings = null,
        TelemetryCapture? capture = null,
        bool addServiceDefaults = true,
        bool console = false,
        bool keepDefaultProviders = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environment,
            ApplicationName = "Jornada.ServiceDefaults.Tests",
        });

        builder.WebHost.UseUrls("http://127.0.0.1:0");

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APPLICATIONINSIGHTS_CONNECTION_STRING"] = string.Empty,
            [ServiceDefaultsExtensions.ApplicationInsightsAuthenticationKey] = string.Empty,
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = string.Empty,
        });
        if (settings is not null)
        {
            builder.Configuration.AddInMemoryCollection(settings);
        }

        if (!keepDefaultProviders)
        {
            // Default: only the providers a test asks for. keepDefaultProviders leaves the ones WebApplication registers (console,
            // debug, event source), which the tests about those very providers need.
            builder.Logging.ClearProviders();
        }

        if (console)
        {
            // The real console provider: it writes to Console.Out as it was when the host was built (see ConsoleCapture).
            builder.Logging.AddConsole();
        }

        if (capture is not null)
        {
            builder.Logging.AddProvider(capture.Provider);
        }

        if (addServiceDefaults)
        {
            builder.AddServiceDefaults();
        }

        if (capture is not null && addServiceDefaults)
        {
            AttachSinks(builder, capture);
        }

        return builder;
    }

    /// <summary>Registers in-memory sinks after the service defaults, in the position real exporters (OTLP, Azure Monitor) take.</summary>
    private static void AttachSinks(WebApplicationBuilder builder, TelemetryCapture capture)
    {
        builder.Services.AddOpenTelemetry()
            .WithLogging(logging => logging.AddProcessor(new BatchLogRecordExportProcessor(new CapturingLogExporter(capture.ExportedLogs, capture.ExportFailures))))
            .WithMetrics(metrics => metrics.AddInMemoryExporter(capture.Metrics))
            .WithTracing(tracing => tracing.AddProcessor(new SimpleActivityExportProcessor(new CapturingActivityExporter(capture.Activities))));
    }

    /// <summary>Base address Kestrel actually bound to, once the app has started.</summary>
    public static Uri BaseAddress(WebApplication app)
    {
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        return new Uri(addresses.First());
    }

    /// <summary>Starts an app and returns it ready for requests.</summary>
    public static async Task<WebApplication> StartAsync(WebApplicationBuilder builder, Action<WebApplication>? map = null)
    {
        var app = builder.Build();
        app.MapDefaultEndpoints();
        map?.Invoke(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }
}
