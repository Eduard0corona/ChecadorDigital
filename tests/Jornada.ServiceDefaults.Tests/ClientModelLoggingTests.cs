using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// SEC-047 / PRV-002, review finding V3-PRIV 2 (round 4): <c>System.ClientModel</c> (it arrives with <c>Azure.Core</c> and the Azure Monitor distro, and is the base of the SDKs
/// generated for Azure OpenAI and similar services) writes the full URI of every request, path included, at Information, and the content of requests and
/// responses at Debug, as soon as a client built on it receives the <see cref="ILoggerFactory"/> of the host (what the DI integration of those SDKs does). Its categories
/// are under no family of <see cref="FrameworkLoggingPolicy"/> unless <c>System.ClientModel</c> is one: these tests run a real <see cref="ClientPipeline"/> against the host
/// itself and look for the planted personal data in every sink.
/// </summary>
public sealed class ClientModelLoggingTests
{
    private static async Task SendAsync(WebApplication app, Marker marker)
    {
        var factory = app.Services.GetRequiredService<ILoggerFactory>();
        var pipeline = ClientPipeline.Create(new ClientPipelineOptions
        {
            ClientLoggingOptions = new ClientLoggingOptions
            {
                LoggerFactory = factory,
                EnableLogging = true,
                EnableMessageLogging = true,
                EnableMessageContentLogging = true,
            },
        });

        foreach (var suffix in new[] { "punches?email=" + Uri.EscapeDataString(Marker.Email), "missing/" + Uri.EscapeDataString(Marker.Email) })
        {
            using var message = pipeline.CreateMessage();
            message.Request.Method = "GET";
            message.Request.Uri = new Uri(TestApp.BaseAddress(app), $"/employees/{marker.WorkerId}/{suffix}");
            message.Request.Headers.Set("X-Worker-Email", Marker.Email);
            message.Request.Headers.Set("Content-Type", "application/json");
            message.Request.Content = BinaryContent.Create(BinaryData.FromString($$"""{"curp":"{{Marker.Curp}}"}"""));
            await pipeline.SendAsync(message);
            message.Response.ShouldNotBeNull("control: the call reached the host");
        }
    }

    [Theory]
    [InlineData("Production", false)]
    [InlineData("Production", true)]
    [InlineData("Staging", true)]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_AClientBuiltOnClientModelThatReceivesTheLoggerFactoryOfTheHostNeverLogsThePathTheQueryOrTheContentOfACall(string environment, bool tryToRaiseTheCategory)
    {
        var marker = Marker.New();
        var options = new ProbeOptions
        {
            Environment = environment,
            AzureMonitor = true,
            Map = app => app.MapGet("/employees/{id}/punches", (string id) => "ok"),
        };
        options.Settings["Logging:LogLevel:Default"] = "Trace";
        if (tryToRaiseTheCategory)
        {
            options.Settings["Logging:LogLevel:System.ClientModel"] = "Trace";
            options.Settings["Logging:LogLevel:System.ClientModel.Primitives.MessageLoggingPolicy"] = "Trace";
            options.Settings["Logging:LogLevel:System.ClientModel.*"] = "Trace";
            options.Settings["Logging:LogLevel:*MessageLoggingPolicy"] = "Trace";
            options.Settings["Logging:LogLevel:SYSTEM.CLIENTMODEL.INTERNAL"] = "Trace";
            options.Settings["Logging:Console:LogLevel:System.ClientModel"] = "Trace";
            options.Settings["Logging:OpenTelemetry:LogLevel:System.ClientModel"] = "Trace";
        }

        var result = await SinkProbe.RunAsync(options, app => SendAsync(app, marker));

        result.ProviderLogs.ShouldContain(entry => entry.Category == "Microsoft.Hosting.Lifetime", "control: the host logged its start-up");
        result.Spans.ShouldContain(span => span.Kind == System.Diagnostics.ActivityKind.Client && span.Source.Name == "System.Net.Http", "control: the calls went through the HttpClient of the transport, so they were real");
        result.CategoriesHolding(marker.Forbidden).ShouldBeEmpty("a category of System.ClientModel copies data of the call");
        result.ShouldNotContainAny(marker.Forbidden, $"{environment}: the calls of a client built on System.ClientModel");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_TheErrorResponseThatPassesTheCeilingOfTheFamilyWritesTheHeadersOfTheResponseWithTheirValuesRedacted(string environment)
    {
        // 'Error response [{requestId}] {status} {reasonPhrase} ({seconds}s)\n{headers}' is written at Warning, which the ceiling of the family lets through to every sink
        // (LogTemplateSweepTests reads it). System.ClientModel writes the value only of the headers in ClientLoggingOptions.AllowedHeaderNames and REDACTED for the rest, so
        // data of a person in a header of an error response (a Location with the id of a worker, a header of the service with an e-mail) reaches no sink.
        var marker = Marker.New();
        var options = new ProbeOptions
        {
            Environment = environment,
            AzureMonitor = true,
            Map = app => app.MapGet("/fails", (HttpResponse response) =>
            {
                response.Headers["X-Worker-Email"] = Marker.Email;
                response.Headers.Location = $"/employees/{marker.WorkerId}";
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }),
        };

        var result = await SinkProbe.RunAsync(options, async app =>
        {
            var pipeline = ClientPipeline.Create(new ClientPipelineOptions
            {
                ClientLoggingOptions = new ClientLoggingOptions
                {
                    LoggerFactory = app.Services.GetRequiredService<ILoggerFactory>(),
                    EnableLogging = true,
                    EnableMessageLogging = true,
                    EnableMessageContentLogging = true,
                },
                RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
            });
            using var message = pipeline.CreateMessage();
            message.Request.Method = "GET";
            message.Request.Uri = new Uri(TestApp.BaseAddress(app), "/fails");
            await pipeline.SendAsync(message);
            message.Response.ShouldNotBeNull().Status.ShouldBe(500, "control: the host answered with an error");
        });

        // In Development the family is not enforced (only the pins are), so the Information lines of the same response are there too: the Warning one is among them.
        var errorResponses = result.ProviderLogs.Where(entry =>
            entry.Category.StartsWith("System.ClientModel", StringComparison.Ordinal) && entry.FormattedMessage?.StartsWith("Error response [", StringComparison.Ordinal) == true).ToList();
        errorResponses.ShouldNotBeEmpty("control: the error response passed the ceiling of the family (Warning) and reached the sinks");
        errorResponses.ShouldContain(
            entry => entry.FormattedMessage!.Contains("REDACTED", StringComparison.Ordinal),
            "control: the library wrote the headers of the response, with the values of the ones it does not allow redacted");
        result.Sinks[SinkNames.Otlp].ShouldContain("Error response", customMessage: "control: the error response reached the OTLP wire");
        result.ShouldNotContainAny(marker.Forbidden, $"{environment}: the headers of an error response that a client built on System.ClientModel received");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ControlAClientBuiltOnClientModelLogsThePathTheQueryAndTheContentWhenNothingCapsItsCategories()
    {
        // The control that makes the test above mean something: the same client against a host WITHOUT the service defaults, at the same level, does put the
        // path (at Information, the default level) and the content (Debug) in the logs of the categories of System.ClientModel. If a new version stops
        // doing it, this fails and the family is no longer evidenced.
        var marker = Marker.New();
        var options = new ProbeOptions { ServiceDefaults = false, Map = app => app.MapGet("/employees/{id}/punches", (string id) => "ok") };
        options.Settings["Logging:LogLevel:Default"] = "Information";

        var informationOnly = await SinkProbe.RunAsync(options, app => SendAsync(app, marker));
        informationOnly.CategoriesHolding([marker.WorkerId.ToString("D")]).ShouldContain(
            category => category.StartsWith("System.ClientModel", StringComparison.Ordinal),
            "System.ClientModel logs the path of the request at Information");

        options.Settings["Logging:LogLevel:Default"] = "Trace";
        var trace = await SinkProbe.RunAsync(options, app => SendAsync(app, marker));
        trace.CategoriesHolding([Marker.Curp, Marker.Email]).ShouldContain(
            category => category.StartsWith("System.ClientModel", StringComparison.Ordinal),
            "System.ClientModel logs the content of the request and of the response at Debug");
        trace.Sinks[SinkNames.Console].ShouldContain(marker.WorkerId.ToString("D"), Case.Insensitive, "the real console shows the path of the call");
    }
}
