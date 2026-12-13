using System.Diagnostics;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// TST-076, exception part (SEC-047, PRV-002, review finding 6.0): the message of an exception embeds the data that failed (an
/// e-mail that did not parse, a CURP that broke a rule). It must reach NO sink of the pipeline that <c>AddServiceDefaults</c>
/// builds, while the type of the exception, the types of its inner exceptions and its call stack must survive as diagnostics.
/// Three paths carry an exception to the logs and each is exercised through the real pipeline: a service that logs the exception
/// it caught (<c>LogError(ex)</c>), a health check that throws, and an exception the framework itself logs (unhandled exception
/// of a request, with and without an exception handler).
/// </summary>
/// <remarks>
/// What these tests do NOT cover (declared honestly):
/// <list type="bullet">
/// <item>Text that an author copies out of an exception into a parameter or into the message of a log call
/// (<c>LogError("failed: " + ex.Message)</c>) is unclassified text, not an exception, and the pipeline cannot know it.</item>
/// <item>A process that crashes prints its unhandled exception to stderr from the runtime, outside the logging system.</item>
/// <item>The exporters are exercised on the wire for OTLP and Azure Monitor (real exporters, loopback endpoint). A THIRD exporter
/// that a later block adds is covered only by construction: the log processor runs before every exporter.</item>
/// <item>The Azure Monitor wire test cannot see what the Application Insights service does with the data afterwards, and it covers
/// the service path only: the exporter did not send the framework's in-request exception logs in the local runs (cause not diagnosed).</item>
/// <item>A provider a later block adds is covered by the logger factory decorator; replacing the factory after the defaults makes
/// a deployed host refuse to start (guard), which is tested, but a provider that bypasses <c>ILoggerFactory</c> altogether is not.</item>
/// </list>
/// </remarks>
public sealed partial class ExceptionRedactionTests
{
    private const string Email = "worker.test@example.com";
    private const string Curp = "TEST800101HDFABC09";
    private const string ConnectionStringSecret = "Password=do-not-leak";
    private const string DataSecret = "data-value-marker";
    private const int KeyId = 7;

    /// <summary>Text that must appear in no sink. Fake data only.</summary>
    private static readonly string[] Forbidden = [Email, "worker.test", Curp, "do-not-leak", DataSecret, "is not valid", "Cannot register"];

    public static TheoryData<string> Paths => ["service", "health-check", "framework", "framework-with-handler"];

    [Theory]
    [MemberData(nameof(Paths))]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ExceptionMessageNeverReachesAnySinkOfTheDeployedPipeline(string path)
    {
        var capture = new TelemetryCapture();
        await using (var app = await RunPathAsync(path, TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture), capture))
        {
            capture.Flush(app.Services);

            // Both sinks: what an ILoggerProvider receives (the console provider is one) and what the exporters read.
            AssertClean("ILoggerProvider", [.. capture.Provider.Entries]);
            AssertClean("OpenTelemetry exporter", [.. capture.ExportedLogs]);
            AssertNoSecretInSpans(capture, path);
        }
    }

    [Theory]
    [MemberData(nameof(Paths))]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_InDevelopmentTheExportersStillNeverReceiveTheExceptionMessage(string path)
    {
        // Development keeps the whole exception on the console for the developer (next test), but the exporters (an OTLP
        // dashboard over OTLP, and anything a developer wires up) get the same redaction as in production.
        var capture = new TelemetryCapture();
        await using (var app = await RunPathAsync(path, TestApp.CreateBuilder("Development", capture: capture), capture))
        {
            capture.Flush(app.Services);

            AssertClean("OpenTelemetry exporter", [.. capture.ExportedLogs]);
            AssertNoSecretInSpans(capture, path);
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_InDevelopmentTheProviderStillGetsTheWholeExceptionSoTheDeveloperCanDebug()
    {
        // Characterization of the documented decision, and the control that proves the other tests are not vacuous: the same
        // exception does carry the message when nothing redacts it.
        var capture = new TelemetryCapture();
        await using var app = await RunPathAsync("service", TestApp.CreateBuilder("Development", capture: capture), capture);
        capture.Flush(app.Services);

        capture.Provider.Entries.SelectMany(entry => entry.AllText()).ShouldContain(text => text.Contains(Email, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Paths))]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_RealConsoleProviderNeverPrintsTheExceptionMessageOutsideDevelopment(string path)
    {
        using var console = new ConsoleCapture();
        var capture = new TelemetryCapture();
        var app = await RunPathAsync(path, TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture, console: true), capture);
        capture.Flush(app.Services);
        await app.DisposeAsync(); // drains the console provider queue

        var text = console.Text;
        text.ShouldContain("System.InvalidOperationException", customMessage: "the console must still say what failed (the type)");
        text.ShouldContain("System.FormatException", customMessage: "... and the inner exception type");
        text.ShouldContain(nameof(ThrowOuter), customMessage: "... and where (the call stack)");
        foreach (var secret in Forbidden)
        {
            text.ShouldNotContain(secret, Case.Insensitive, $"the console leaked '{secret}'");
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_InDevelopmentTheRealConsolePrintsTheWholeExceptionAsTheDeveloperNeeds()
    {
        using var console = new ConsoleCapture();
        var capture = new TelemetryCapture();
        var app = await RunPathAsync("service", TestApp.CreateBuilder("Development", capture: capture, console: true), capture);
        capture.Flush(app.Services);
        await app.DisposeAsync();

        console.Text.ShouldContain(Email, customMessage: "control: without redaction the real console does print the message");
    }

    [Theory]
    [InlineData("service")]
    [InlineData("framework")]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_OtlpWireFormatDoesNotCarryTheExceptionMessage(string path)
    {
        // The REAL OTLP exporter (the one any collector uses), pointed at a local endpoint: what it puts
        // on the wire is what leaves the process. It reads LogRecord.Exception and sends exception.message and the full text.
        await using var collector = await LocalCollector.StartAsync(TestContext.Current.CancellationToken);
        var settings = TestApp.KeySettings(TestApp.NewKey(), KeyId);
        settings["OTEL_EXPORTER_OTLP_ENDPOINT"] = collector.Address.ToString();
        settings["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf";
        var capture = new TelemetryCapture();
        await using (var app = await RunPathAsync(path, TestApp.CreateBuilder("Production", settings, capture), capture))
        {
            capture.Flush(app.Services);
        }

        AssertWireIsClean("OTLP", collector.Wire);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_AzureMonitorWireFormatDoesNotCarryTheExceptionMessage()
    {
        // Only the service path ("LogError(ex)") is exercised on this wire. In every local run the Azure Monitor exporter did not
        // send at all the exception logs that the FRAMEWORK writes while a request is in flight (the unhandled exception of Kestrel
        // or of the exception handler middleware), although the same pipeline delivered them to the in-memory exporter and to OTLP;
        // the cause was not diagnosed. Nothing can leak through a record that is not sent, but "not sent" is an observation about
        // this version of the exporter and is not asserted here: see the remarks of the class.
        const string path = "service";
        // The REAL Azure Monitor exporter (Application Insights ingestion), pointed at a local endpoint through the connection string.
        // It sends an ExceptionData item per logged exception, and its message and stack are what an operator reads in the portal.
        await using var collector = await LocalCollector.StartAsync(TestContext.Current.CancellationToken);
        var address = collector.Address.ToString();
        var settings = TestApp.KeySettings(TestApp.NewKey(), KeyId);
        settings["APPLICATIONINSIGHTS_CONNECTION_STRING"] =
            $"InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint={address};LiveEndpoint={address}";
        var capture = new TelemetryCapture();

        // Statsbeat (the SDK's own usage telemetry) would call the internet: switched off for the test, then restored.
        const string statsbeat = "APPLICATIONINSIGHTS_STATSBEAT_DISABLED_ALL";
        var previous = Environment.GetEnvironmentVariable(statsbeat);
        Environment.SetEnvironmentVariable(statsbeat, "true");
        try
        {
            await using var app = await RunPathAsync(path, TestApp.CreateBuilder("Production", settings, capture), capture);
            capture.Flush(app.Services);
        }
        finally
        {
            Environment.SetEnvironmentVariable(statsbeat, previous);
        }

        collector.Wire.ShouldContain("ExceptionData", customMessage: "control: the Azure Monitor exporter must have sent the exception item");

        // LIMITATION (declared, not hidden): the Azure Monitor exporter builds the call stack of an exception from the frames the
        // exception object captured itself (System.Diagnostics.StackTrace), not from the text of its StackTrace property. A redacted
        // copy has no frames of its own, so Application Insights receives the type chain ("System.InvalidOperationException:
        // [message redacted]", then the inner one) with an empty parsed stack. The stack text does reach OTLP and the console.
        AssertWireIsClean("Azure Monitor", collector.Wire, expectCallStack: false);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_HealthCheckDescriptionDataAndExceptionMessageNeverReachTheLogsEvenAtDebugLevel()
    {
        // The framework logs "Health check {name} with status {status} completed after {ms}ms with message '{description}'" at
        // Debug level, and for a check that throws the description is the MESSAGE of the exception: personal data in the text of a
        // log message, which no exception redaction reaches. Debug is exactly what someone enables to troubleshoot a deployed host.
        var settings = TestApp.KeySettings(TestApp.NewKey(), KeyId);
        settings["Logging:LogLevel:Default"] = "Debug";
        var capture = new TelemetryCapture();
        var builder = TestApp.CreateBuilder("Production", settings, capture);
        builder.Services.AddHealthChecks()
            .AddCheck<ThrowingHealthCheck>("throws")
            .AddCheck(
                "returns-text",
                () => HealthCheckResult.Unhealthy(
                    $"Cannot reach {Email}",
                    new InvalidOperationException($"CURP {Curp}"),
                    new Dictionary<string, object> { ["owner"] = DataSecret }));
        await using var app = await TestApp.StartAsync(builder);
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };

        using var response = await client.GetAsync("/health", TestContext.Current.CancellationToken);
        capture.Flush(app.Services);

        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.ServiceUnavailable);
        foreach (var (sink, entries) in new[] { ("ILoggerProvider", capture.Provider.Entries), ("OpenTelemetry exporter", [.. capture.ExportedLogs]) })
        {
            // Control: the framework entries that carry the description do exist at this level, so the assertion is not vacuous.
            entries.ShouldContain(entry => entry.FormattedMessage.Contains("completed after", StringComparison.Ordinal), $"{sink}: the framework end-of-check log");
            foreach (var text in entries.SelectMany(entry => entry.AllText()))
            {
                foreach (var secret in Forbidden)
                {
                    text.ShouldNotContain(secret, Case.Insensitive, $"{sink} leaked '{secret}' through a health check");
                }
            }
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_OutsideDevelopmentTheLoggerFactoryIsTheRedactingOneAndInDevelopmentItIsNot()
    {
        await using var deployed = await TestApp.StartAsync(TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId)));
        await using var development = await TestApp.StartAsync(TestApp.CreateBuilder("Development"));

        deployed.Services.GetRequiredService<ILoggerFactory>().GetType().Name.ShouldBe("ExceptionRedactingLoggerFactory");
        development.Services.GetRequiredService<ILoggerFactory>().GetType().Name.ShouldNotBe("ExceptionRedactingLoggerFactory");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ADeployedHostFailsToStartIfALaterRegistrationReplacesTheRedactingLoggerFactory()
    {
        // A second EnableRedaction after AddServiceDefaults registers another factory that wins (last registration). Without the
        // start-up guard the host would run and print every exception with its message; with it, it refuses to start.
        var builder = TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId));
        builder.Logging.EnableRedaction();
        var app = builder.Build();
        await using (app)
        {
            var failure = await Should.ThrowAsync<InvalidOperationException>(() => app.StartAsync(TestContext.Current.CancellationToken));

            failure.Message.ShouldContain("ILoggerFactory");
            failure.Message.ShouldContain("SEC-047");
        }
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ExceptionsLoggedWithoutAnyExceptionObjectAreUntouched()
    {
        // The redaction acts on the exception and nothing else: ordinary log entries keep their text.
        var capture = new TelemetryCapture();
        await using var app = await TestApp.StartAsync(TestApp.CreateBuilder("Production", TestApp.KeySettings(TestApp.NewKey(), KeyId), capture));
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Jornada.Tests.Plain");

        PlainLog.Note(logger, "an ordinary message");
        capture.Flush(app.Services);

        capture.Provider.Entries.Single(entry => entry.Category == "Jornada.Tests.Plain").FormattedMessage.ShouldContain("an ordinary message");
        capture.Provider.Entries.Single(entry => entry.Category == "Jornada.Tests.Plain").ExceptionText.ShouldBeNull();
        capture.ExportedLogs.Single(entry => entry.Category == "Jornada.Tests.Plain").ExceptionText.ShouldBeNull();
    }

    /// <summary>Spans of a failed request must not carry the exception message either (status description, events, tags).</summary>
    private static void AssertNoSecretInSpans(TelemetryCapture capture, string path)
    {
        if (IsRequestToBoom(path))
        {
            // Control: the span of the failed request is in the capture (RunPathAsync waited for it), so the loop below reads it and a
            // leak in its status description, events or tags cannot pass because the span ended after the read. The probe of the
            // health-check path is not traced (TelemetrySchemaTests.Probe_endpoints_are_not_traced): there is no request span to wait for.
            capture.Activities.ShouldContain(
                activity => activity.Kind == ActivityKind.Server && activity.Source.Name == "Microsoft.AspNetCore" && activity.Status == ActivityStatusCode.Error,
                $"control: the server span of the failed /boom request must have been captured with status Error ({path})");
        }

        foreach (var activity in capture.Activities)
        {
            var text = SpanDump.Of(activity);
            foreach (var secret in Forbidden)
            {
                text.ShouldNotContain(secret, Case.Insensitive, $"span '{SpanDump.NameOf(activity)}' leaked '{secret}'");
            }
        }
    }

    /// <summary>What a real exporter sent: the diagnostics survive (type, inner type, call stack) and no secret does.</summary>
    private static void AssertWireIsClean(string exporter, string wire, bool expectCallStack = true)
    {
        wire.ShouldContain("System.InvalidOperationException", customMessage: $"control: the {exporter} exporter must have sent the exception type");
        wire.ShouldContain("System.FormatException", customMessage: "control: ... the inner exception type");
        if (expectCallStack)
        {
            wire.ShouldContain(nameof(ThrowOuter), customMessage: "control: ... and the call stack");
        }

        foreach (var secret in Forbidden)
        {
            wire.ShouldNotContain(secret, Case.Insensitive, $"the {exporter} exporter sent '{secret}'");
        }
    }

    private static void AssertClean(string sink, IReadOnlyCollection<CapturedLog> entries)
    {
        entries.Where(entry => entry.ExceptionText is not null).ShouldNotBeEmpty($"{sink} must have received the exception log (control)");
        foreach (var text in entries.SelectMany(entry => entry.AllText()))
        {
            foreach (var secret in Forbidden)
            {
                text.ShouldNotContain(secret, Case.Insensitive, $"{sink} leaked '{secret}'");
            }
        }

        // The diagnostics that are NOT personal data are kept: the type of the exception, the type of the inner one and the stack.
        var exceptionTexts = entries.Select(entry => entry.ExceptionText).Where(text => text is not null).ToList();
        exceptionTexts.ShouldContain(text => text!.Contains("System.InvalidOperationException", StringComparison.Ordinal), $"{sink} lost the exception type");
        exceptionTexts.ShouldContain(text => text!.Contains("System.FormatException", StringComparison.Ordinal), $"{sink} lost the inner exception type");
        exceptionTexts.ShouldContain(text => text!.Contains(nameof(ThrowOuter), StringComparison.Ordinal), $"{sink} lost the call stack");
    }

    /// <summary>Starts a host, makes one of the paths that log an exception happen and returns the running host.</summary>
    private static async Task<WebApplication> RunPathAsync(string path, WebApplicationBuilder builder, TelemetryCapture capture)
    {
        builder.Services.AddSingleton<RegistrationService>();
        if (path == "health-check")
        {
            builder.Services.AddHealthChecks().AddCheck<ThrowingHealthCheck>("registry");
        }

        var app = await TestApp.StartAsync(builder, application =>
        {
            if (path == "framework-with-handler")
            {
                application.UseExceptionHandler(handler => handler.Run(context =>
                {
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                    return Task.CompletedTask;
                }));
            }

            application.MapGet("/boom", () =>
            {
                ThrowOuter();
                return "unreachable";
            });
        });

        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
        switch (path)
        {
            case "service":
                app.Services.GetRequiredService<RegistrationService>().Register();
                break;
            case "health-check":
                (await client.GetAsync("/health", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(System.Net.HttpStatusCode.ServiceUnavailable);
                break;
            default:
                (await client.GetAsync("/boom", TestContext.Current.CancellationToken)).StatusCode.ShouldBe(System.Net.HttpStatusCode.InternalServerError);
                break;
        }

        // The server may log the failure a moment AFTER the client received the 500: wait (bounded) until it has, so that a flush
        // that follows cannot miss it.
        var deadline = Stopwatch.StartNew();
        while (capture.Provider.Entries.All(entry => entry.ExceptionText is null) && deadline.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        // The server span of the request also ends (and is exported) AFTER the client received the 500: wait (bounded) until it is in
        // the capture, so that the span assertions read it instead of a capture that does not hold it yet. A timeout is not hidden:
        // the control of AssertNoSecretInSpans then fails.
        if (IsRequestToBoom(path))
        {
            var spanDeadline = Stopwatch.StartNew();
            while (!capture.Activities.Any(activity => activity.Kind == ActivityKind.Server) && spanDeadline.Elapsed < TimeSpan.FromSeconds(10))
            {
                capture.Flush(app.Services);
                await Task.Delay(25, TestContext.Current.CancellationToken);
            }
        }

        return app;
    }

    /// <summary>The paths that fail inside a traced HTTP request (the /health probe is not traced).</summary>
    private static bool IsRequestToBoom(string path) => path is "framework" or "framework-with-handler";

    /// <summary>Throws an exception whose message and inner exception message embed personal data, with real stack frames.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowOuter()
    {
        try
        {
            ThrowInner();
        }
        catch (FormatException inner)
        {
            throw new InvalidOperationException($"Cannot register {Email} with CURP {Curp}", inner) { Data = { ["employee"] = DataSecret } };
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInner() => throw new FormatException($"The value '{Curp}' is not valid ({ConnectionStringSecret})");

    /// <summary>A service that catches a failure and logs the exception, the way application code does with <c>LogError(ex)</c>.</summary>
    private sealed partial class RegistrationService(ILogger<RegistrationService> logger)
    {
        public void Register()
        {
            try
            {
                ThrowOuter();
            }
            catch (InvalidOperationException exception)
            {
                RegistrationFailed(logger, exception);
            }
        }

        [LoggerMessage(EventId = 300, Level = LogLevel.Error, Message = "Registration failed")]
        private static partial void RegistrationFailed(ILogger logger, Exception exception);
    }

    private sealed class ThrowingHealthCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            ThrowOuter();
            return Task.FromResult(HealthCheckResult.Healthy());
        }
    }

    private static partial class PlainLog
    {
        [LoggerMessage(EventId = 301, Level = LogLevel.Information, Message = "Plain note: {Note}")]
        public static partial void Note(ILogger logger, string note);
    }
}
