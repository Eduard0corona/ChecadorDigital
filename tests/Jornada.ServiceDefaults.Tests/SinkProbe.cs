using System.Diagnostics;
using System.Globalization;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Metrics;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>How a <see cref="SinkProbe"/> host is built.</summary>
internal sealed class ProbeOptions
{
    public string Environment { get; init; } = "Production";

    /// <summary>Settings on top of the pseudonymization key and the OTLP endpoint of the probe.</summary>
    public Dictionary<string, string?> Settings { get; } = [];

    /// <summary>Keeps the default providers of <c>WebApplication</c> (console, debug, event source) and listens to the event source.</summary>
    public bool DefaultProviders { get; init; }

    /// <summary>Applies <c>AddServiceDefaults</c> (false builds the unprotected control host).</summary>
    public bool ServiceDefaults { get; init; } = true;

    /// <summary>Points the real OTLP exporter at a loopback endpoint (its wire is a sink). False leaves it unconfigured.</summary>
    public bool Otlp { get; init; } = true;

    /// <summary>Also points the real Azure Monitor exporter at a second loopback endpoint (its wire is one more sink).</summary>
    public bool AzureMonitor { get; init; }

    public Action<WebApplicationBuilder>? Configure { get; init; }

    public Action<WebApplication>? Map { get; init; }
}

/// <summary>Names of the sinks of a <see cref="ProbeResult"/>.</summary>
internal static class SinkNames
{
    public const string Provider = "ILoggerProvider";
    public const string Console = "real console (stdout+stderr)";
    public const string ExportedLogs = "exported logs";
    public const string ExportedSpans = "exported spans";
    public const string ExportedMetrics = "exported metrics";
    public const string Otlp = "OTLP wire";
    public const string AzureMonitor = "Azure Monitor wire";
    public const string EventSource = "event source listener";
}

/// <summary>What every sink of the host received while a scenario ran.</summary>
internal sealed class ProbeResult
{
    /// <summary>Texts by sink: logging provider, real console, exported logs, spans and metrics, OTLP wire (and Azure Monitor wire, event source when asked).</summary>
    public required IReadOnlyDictionary<string, string> Sinks { get; init; }

    /// <summary>Entries the capturing logging provider received (it has categories, the other sinks have not).</summary>
    public required IReadOnlyList<CapturedLog> ProviderLogs { get; init; }

    /// <summary>The spans the in-memory exporter received (after the processors of the pipeline).</summary>
    public IReadOnlyList<Activity> Spans { get; init; } = [];

    /// <summary>The metrics the in-memory exporter received (after the views of the pipeline).</summary>
    public IReadOnlyList<MetricSnapshot> Metrics { get; init; } = [];

    /// <summary>Number of events the event-source listener received, or -1 when it was not listening.</summary>
    public int EventSourceEvents { get; init; } = -1;

    /// <summary>
    /// Fails, naming each sink and the neighbourhood of each match, if any sink (but <paramref name="ignoredSinks"/>) holds any text of
    /// <paramref name="forbidden"/>.
    /// </summary>
    public void ShouldNotContainAny(IEnumerable<string> forbidden, string because = "", params string[] ignoredSinks)
    {
        var found = new List<string>();
        foreach (var (sink, text) in Sinks.Where(pair => !ignoredSinks.Contains(pair.Key)))
        {
            foreach (var secret in forbidden)
            {
                var index = text.IndexOf(secret, StringComparison.OrdinalIgnoreCase);
                if (index >= 0)
                {
                    var from = Math.Max(0, index - 60);
                    var excerpt = text[from..Math.Min(text.Length, index + secret.Length + 40)].ReplaceLineEndings(" ");
                    found.Add($"{sink} holds '{secret}': ...{excerpt}...");
                }
            }
        }

        found.ShouldBeEmpty($"{because}\n{string.Join('\n', found.Take(12))}");
    }

    /// <summary>Categories of the provider entries whose text holds any of <paramref name="forbidden"/>.</summary>
    public IReadOnlyList<string> CategoriesHolding(IEnumerable<string> forbidden) =>
    [
        .. ProviderLogs
            .Where(entry => entry.AllText().Any(text => forbidden.Any(secret => text.Contains(secret, StringComparison.OrdinalIgnoreCase))))
            .Select(entry => entry.Category)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];
}

/// <summary>
/// Runs a scenario on a real host wired like a deployed one and returns what EVERY sink received: an <see cref="ILoggerProvider"/>
/// (the position of any provider), the real console provider (stdout and stderr captured), the in-memory OpenTelemetry exporters
/// (logs, spans, metrics) and the real OTLP exporter pointed at a loopback endpoint. Optionally the real Azure Monitor exporter (loopback
/// too) and the event-source listener.
/// </summary>
internal static class SinkProbe
{
    public static async Task<ProbeResult> RunAsync(ProbeOptions options, Func<WebApplication, Task> scenario)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(scenario);

        var cancellationToken = TestContext.Current.CancellationToken;
        using var console = new ConsoleCapture();
        using var listener = options.DefaultProviders ? new LoggingEventListener() : null; // BEFORE the host: it is the one that asks
        await using var collector = await LocalCollector.StartAsync(cancellationToken);
        await using var azureCollector = options.AzureMonitor ? await LocalCollector.StartAsync(cancellationToken) : null;

        var settings = TestApp.KeySettings(TestApp.NewKey(), keyId: 7);
        if (options.Otlp)
        {
            settings["OTEL_EXPORTER_OTLP_ENDPOINT"] = collector.Address.ToString();
            settings["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf";
        }
        if (azureCollector is not null)
        {
            var address = azureCollector.Address.ToString();
            settings["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
                $"InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint={address};LiveEndpoint={address}";

        }

        foreach (var (key, value) in options.Settings)
        {
            settings[key] = value;
        }

        var capture = new TelemetryCapture();
        var builder = TestApp.CreateBuilder(
            options.Environment,
            settings,
            capture,
            addServiceDefaults: options.ServiceDefaults,
            console: true,
            keepDefaultProviders: options.DefaultProviders);
        if (azureCollector is not null)
        {
            // The exporter samples 5 traces per second by default (and drops the logs of an unsampled trace): that would hide from the
            // test what the wire carries. Registered after the service defaults, so it wins.
            builder.Services.Configure<AzureMonitorOptions>(azure =>
            {
                azure.TracesPerSecond = 100_000;
                azure.SamplingRatio = 1.0f;
            });
        }

        options.Configure?.Invoke(builder);

        // Statsbeat (the SDK's own usage telemetry) would call the internet: switched off for the run, then restored.
        const string statsbeat = "APPLICATIONINSIGHTS_STATSBEAT_DISABLED_ALL";
        var previousStatsbeat = Environment.GetEnvironmentVariable(statsbeat);
        Environment.SetEnvironmentVariable(statsbeat, "true");

        var app = options.ServiceDefaults
            ? await TestApp.StartAsync(builder, options.Map)
            : await StartWithoutDefaultsAsync(builder, options.Map);
        try
        {
            listener?.Enable();
            await scenario(app);

            // The server can log a moment AFTER the client got its answer, and the exporters work on their own threads.
            await Task.Delay(300, cancellationToken);
            if (options.ServiceDefaults)
            {
                capture.Flush(app.Services);
            }
        }
        finally
        {
            await app.DisposeAsync(); // drains the console provider and the exporters
            Environment.SetEnvironmentVariable(statsbeat, previousStatsbeat);
        }

        var sinks = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SinkNames.Provider] = string.Join('\n', capture.Provider.Entries.SelectMany(entry => entry.AllText())),
            [SinkNames.Console] = console.Text,
            [SinkNames.ExportedLogs] = string.Join('\n', capture.ExportedLogs.SelectMany(entry => entry.AllText())),
            [SinkNames.ExportedSpans] = string.Join('\n', capture.Activities.Select(SpanDump.Of)),
            [SinkNames.ExportedMetrics] = MetricsText(capture),
            [SinkNames.Otlp] = collector.Wire,
        };
        if (azureCollector is not null)
        {
            sinks[SinkNames.AzureMonitor] = azureCollector.Wire;
        }

        if (listener is not null)
        {
            sinks[SinkNames.EventSource] = listener.Text;
        }

        return new ProbeResult
        {
            Sinks = sinks,
            ProviderLogs = capture.Provider.Entries,
            Spans = [.. capture.Activities],
            Metrics = [.. capture.Metrics],
            EventSourceEvents = listener?.Count ?? -1,
        };
    }

    private static async Task<WebApplication> StartWithoutDefaultsAsync(WebApplicationBuilder builder, Action<WebApplication>? map)
    {
        var app = builder.Build();
        map?.Invoke(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private static string MetricsText(TelemetryCapture capture)
    {
        var parts = new List<string>();
        foreach (var metric in capture.Metrics)
        {
            parts.Add(metric.Name);
            foreach (var point in metric.MetricPoints)
            {
                foreach (var tag in point.Tags)
                {
                    parts.Add(tag.Key);
                    parts.Add(Convert.ToString(tag.Value, CultureInfo.InvariantCulture) ?? string.Empty);
                }
            }
        }

        return string.Join('\n', parts);
    }
}
