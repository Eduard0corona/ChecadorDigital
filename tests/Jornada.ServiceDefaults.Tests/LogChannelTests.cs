using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventSource;
using OpenTelemetry.Logs;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// SEC-047 / PRV-002, review findings V-PRIV 3 and 5 (round 2): the channels that sit OUTSIDE the redaction pipeline. The event-source logging
/// provider ignores the level rules for categories that nobody pinned, and the scopes of a log call (the framework opens one per request with
/// the concrete <c>RequestPath</c>) are not redacted anywhere, so <c>IncludeScopes=true</c> prints or exports them.
/// </summary>
public sealed partial class LogChannelTests
{
    private const string OtherCategory = "Jornada.Tests.Other";
    private const string ScopedCategory = "Jornada.Tests.Scoped";
    private const string OpenTelemetryIncludeScopes = "Logging:OpenTelemetry:IncludeScopes";

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_EventSourceLoggingProviderIsNotRegisteredOutsideDevelopmentSoItsListenersHearNothing()
    {
        // Evidence for removing it (a category nobody pinned, Default=Warning, a listener that asks for Trace): see the control below.
        var options = new ProbeOptions { Environment = "Production", DefaultProviders = true };
        options.Settings["Logging:LogLevel:Default"] = "Warning";

        var registered = true;
        var result = await SinkProbe.RunAsync(options, app =>
        {
            registered = app.Services.GetServices<ILoggerProvider>().Any(provider => provider is EventSourceLoggerProvider);
            LogOtherCategories(app);
            return Task.CompletedTask;
        });

        registered.ShouldBeFalse("the provider must not be registered in a deployed host");
        result.Sinks[SinkNames.EventSource].ShouldNotContain(Marker.Email);
        result.EventSourceEvents.ShouldBe(0, "a listener that asks for every category at Trace receives nothing from a deployed host");

        // The rest of the providers keep working: the warning reached the console and the exporter (the test is not "everything is off").
        result.Sinks[SinkNames.Console].ShouldContain("warning note");
        result.Sinks[SinkNames.ExportedLogs].ShouldContain("warning note");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_EventSourceControlDevelopmentKeepsTheProviderAndItReceivesWhatTheRulesHideFromTheOthers()
    {
        // The control of the test above: with the provider registered (Development) and the same Default=Warning, the listener receives the Debug
        // entry that no other provider gets. That is the reason the provider is removed in deployed hosts and not merely filtered.
        var options = new ProbeOptions { Environment = "Development", DefaultProviders = true };
        options.Settings["Logging:LogLevel:Default"] = "Warning";

        var result = await SinkProbe.RunAsync(options, app =>
        {
            app.Services.GetServices<ILoggerProvider>().ShouldContain(provider => provider is EventSourceLoggerProvider);
            LogOtherCategories(app);
            return Task.CompletedTask;
        });

        result.Sinks[SinkNames.EventSource].ShouldContain("debug note", customMessage: "the event-source provider ignores the Warning rule");
        result.Sinks[SinkNames.Provider].ShouldNotContain("debug note");
        result.Sinks[SinkNames.Console].ShouldNotContain("debug note");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_AListenerThatAttachesAfterTheHostStartedHearsNothingFromADeployedHostAndNeverAPinnedCategory(string environment)
    {
        // The real case of dotnet-trace or dotnet-monitor: the session starts when the process is already running.
        var builder = TestApp.CreateBuilder(environment, TestApp.KeySettings(TestApp.NewKey(), 7), keepDefaultProviders: true);
        builder.Configuration["Logging:LogLevel:Default"] = "Warning";
        await using var app = await TestApp.StartAsync(builder);
        using var listener = new LoggingEventListener();
        listener.Enable();

        var factory = app.Services.GetRequiredService<ILoggerFactory>();
        var unpinned = factory.CreateLogger(OtherCategory);
        var polly = factory.CreateLogger("Polly");
        var routing = factory.CreateLogger("Microsoft.AspNetCore.Routing.Matching.DfaMatcher");
        ChannelLog.DebugNote(unpinned, "unpinned-category-debug-note");
        ChannelLog.DebugNote(polly, "pinned-polly-debug-note");
        ChannelLog.DebugNote(routing, "pinned-dfa-debug-note");
        ChannelLog.WarningNote(routing, "pinned-dfa-warning-note");

        listener.Text.ShouldNotContain("pinned-polly-debug-note", customMessage: "a pinned category never reaches the listener, in any environment");
        listener.Text.ShouldNotContain("pinned-dfa-debug-note");
        if (environment == "Development")
        {
            // Control, and the reason the provider is removed from deployed hosts instead of filtered: for a category that nobody pinned, the
            // listener gets the Debug entry although the host is configured at Warning (it is not subject to the rule of Default).
            listener.Text.ShouldContain("unpinned-category-debug-note");
            listener.Text.ShouldContain("pinned-dfa-warning-note", customMessage: "control: the pin leaves Warning alone");
        }
        else
        {
            listener.Count.ShouldBe(0, "the event-source provider is not registered in a deployed host");
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ADeployedHostFailsToStartIfTheEventSourceProviderIsRegisteredAgain()
    {
        var builder = TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), 7), keepDefaultProviders: true);
        builder.Logging.AddEventSourceLogger(); // after AddServiceDefaults: it would undo the removal
        var app = builder.Build();
        await using (app)
        {
            var failure = await Should.ThrowAsync<InvalidOperationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

            failure.Message.ShouldContain("event-source");
            failure.Message.ShouldContain("SEC-047");
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ConsoleScopesNeverPrintTheRequestPathOrTheStateOfAScopeOutsideDevelopment(string environment)
    {
        var marker = Marker.New();
        // No OTLP exporter: with one configured, the scope an author opens did not reach the console in the runs of this suite (the scopes of
        // the framework did), which would leave the control of Development without its second assertion. Not diagnosed; irrelevant to the fix.
        var options = new ProbeOptions { Environment = environment, Map = MapScopedEndpoint, Otlp = false };
        options.Settings["Logging:Console:FormatterName"] = "json";
        options.Settings["Logging:Console:FormatterOptions:IncludeScopes"] = "true";
        options.Settings["Logging:Console:IncludeScopes"] = "true";

        var result = await SinkProbe.RunAsync(options, async app =>
        {
            await CallScopedEndpointAsync(app, marker);

            // A scope the author opens outside a request (a background job, a start-up task).
            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(ScopedCategory);
            using (logger.BeginScope($"worker {Marker.Email}"))
            {
                ChannelLog.WarningNote(logger, "outside request");
            }
        });

        var console = result.Sinks[SinkNames.Console];
        console.ShouldContain("inside scope", customMessage: "control: the log written inside the request reached the console");
        console.ShouldContain("outside request", customMessage: "control: the log written outside a request reached the console");
        if (environment == "Development")
        {
            // Control: the console DOES print the scopes when nothing prevents it, so the Production assertion is not vacuous.
            console.ShouldContain(marker.WorkerId.ToString("D"), customMessage: "control: the hosting scope carries the request path");
            console.ShouldContain(Marker.Email, customMessage: "control: the scope the author opened is printed");
        }
        else
        {
            result.ShouldNotContainAny(marker.Forbidden, "scopes must not reach any sink of a deployed host", SinkNames.Provider);
        }
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_OpenTelemetryNeverExportsTheScopesOfALogCall(string environment)
    {
        // M22 of the review: IncludeScopes = true on the OpenTelemetry logger exports every scope as attributes, RequestPath (a route with the id
        // of a worker) included. An operator turns it on with the setting below (the provider binds Logging:OpenTelemetry); the code of the service
        // defaults sets it back to false after the binding. In Development nothing but that line stops it; in a deployed host the decorator does too.
        // The option is off by default, so without the setting this test would pass with that line removed: the control below shows what it stops.
        var marker = Marker.New();
        var options = new ProbeOptions { Environment = environment, AzureMonitor = true, Map = MapScopedEndpoint };
        options.Settings[OpenTelemetryIncludeScopes] = "true";

        var result = await SinkProbe.RunAsync(options, app => CallScopedEndpointAsync(app, marker));

        result.Sinks[SinkNames.ExportedLogs].ShouldContain("inside scope", customMessage: "control: the log reached the exporter");
        result.Sinks[SinkNames.Otlp].ShouldContain("inside scope", customMessage: "control: the log reached the OTLP wire");
        result.Sinks[SinkNames.AzureMonitor].ShouldContain("inside scope", customMessage: "control: the log reached the Azure Monitor wire");
        result.ShouldNotContainAny(
            marker.Forbidden,
            "the exporters get the log, never its scopes",
            SinkNames.Provider,
            SinkNames.Console);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_OpenTelemetryControlWithoutTheServiceDefaultsTheSettingAloneDecidesWhetherTheRequestPathOfTheScopeIsExported(bool includeScopes)
    {
        // The control of the test above: the same setting and the same request on a host with the stock OpenTelemetry logger, the real OTLP exporter and nothing
        // else. Only logs are exported (no spans, which carry url.path and url.full) and ASP.NET Core is at Warning (the access log carries the path), so the id of
        // the worker can reach the wire only inside the hosting scope (RequestPath): with true it does, with false it does not. If a version stops reading
        // Logging:OpenTelemetry, the row "true" fails, and the test above is no longer evidence of anything.
        var marker = Marker.New();
        var options = new ProbeOptions { ServiceDefaults = false, Configure = AddOpenTelemetryLogsOnly, Map = MapScopedEndpoint };
        options.Settings[OpenTelemetryIncludeScopes] = includeScopes ? "true" : "false";
        options.Settings["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning";

        var result = await SinkProbe.RunAsync(options, app => CallScopedEndpointAsync(app, marker));

        var wire = result.Sinks[SinkNames.Otlp];
        wire.ShouldContain("inside scope", customMessage: "control: the log reached the OTLP wire");
        wire.ShouldNotContain("Request starting", customMessage: "control: the access log, which carries the path, is not exported");
        if (includeScopes)
        {
            wire.ShouldContain(marker.WorkerId.ToString("D"), customMessage: "with IncludeScopes = true the hosting scope (RequestPath) is exported as attributes");
            wire.ShouldContain("RequestPath", customMessage: "the id arrives as the attribute of the scope");
        }
        else
        {
            wire.ShouldNotContain(marker.WorkerId.ToString("D"), customMessage: "with IncludeScopes = false nothing else on this wire carries the id");
        }
    }

    /// <summary>The stock OpenTelemetry logger with the real OTLP exporter (its endpoint comes from the settings of the probe), and no spans or metrics.</summary>
    private static void AddOpenTelemetryLogsOnly(WebApplicationBuilder builder) =>
        builder.Services.AddOpenTelemetry().WithLogging(logging => logging.AddOtlpExporter());

    private static void MapScopedEndpoint(WebApplication app)
    {
        app.MapGet("/employees/{id}/scoped", (string id, ILoggerFactory factory) =>
        {
            var logger = factory.CreateLogger(ScopedCategory);
            ChannelLog.WarningNote(logger, "inside scope");

            return "ok";
        });
    }

    private static async Task CallScopedEndpointAsync(WebApplication app, Marker marker)
    {
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        using var response = await client.GetAsync(new Uri($"/employees/{marker.WorkerId}/scoped", UriKind.Relative), TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
    }

    private static void LogOtherCategories(WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(OtherCategory);
        ChannelLog.DebugNote(logger, Marker.Email);
        ChannelLog.WarningNote(logger, "warning note");
    }

    private static partial class ChannelLog
    {
        [LoggerMessage(EventId = 410, Level = LogLevel.Debug, Message = "debug note {Note}")]
        public static partial void DebugNote(ILogger logger, string note);

        [LoggerMessage(EventId = 411, Level = LogLevel.Warning, Message = "warning note {Note}")]
        public static partial void WarningNote(ILogger logger, string note);
    }
}
