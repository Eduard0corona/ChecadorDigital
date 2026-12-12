using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// SEC-047 / PRV-002, review finding V-PRIV 0 (round 2): the resilience handler that <c>AddServiceDefaults</c> puts on EVERY HttpClient logs
/// (category <c>Polly</c>) the message of the exception it handled in the TEXT of 'Resilience event occurred ... Result: ...' and of 'Execution
/// attempt ... Result: ...'. The redaction of exceptions does not see it, because it is not an exception any more but a parameter. The category
/// is pinned to <c>None</c>; retries stay visible through metrics and spans.
/// </summary>
public sealed class ResilienceLoggingTests
{
    [Theory]
    [InlineData("Production", false)]
    [InlineData("Production", true)]
    [InlineData("Development", true)]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ResilienceTelemetryNeverCopiesTheExceptionMessageIntoAnySink(string environment, bool tryToRaiseThePinnedCategories)
    {
        var marker = Marker.New();
        var calls = 0;
        var options = new ProbeOptions
        {
            Environment = environment,
            AzureMonitor = true,
            Configure = builder => AddFailingClient(builder, MessageOf(marker), () => Interlocked.Increment(ref calls)),
        };
        if (tryToRaiseThePinnedCategories)
        {
            // The wildcard forms are for the deployed environments: Development/Test have no logger-factory ceiling (see SEC_047_InDevelopmentOnlyThePins...).
            FrameworkLoggingTests.RaiseEveryPin(options.Settings, wildcards: environment != "Development");
        }

        var result = await SinkProbe.RunAsync(options, app => CallFailingUpstreamAsync(app));

        calls.ShouldBeGreaterThan(1, "control: the resilience handler retried, so it had the exception to talk about");
        result.ShouldNotContainAny(marker.Forbidden, $"{environment}, pins {(tryToRaiseThePinnedCategories ? "attacked" : "left alone")}");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task SEC_047_ResilienceControlTheMessageIsLoggedWhenNothingPinsThePollyCategory()
    {
        // Same call on a host WITHOUT the pins, with the same default resilience handler: the logs of category 'Polly' do hold the message.
        // If a library upgrade changes the category, this fails and the pin protects nothing: re-read the sweep.
        var marker = Marker.New();
        var calls = 0;
        var options = new ProbeOptions
        {
            ServiceDefaults = false,
            Configure = builder =>
            {
                builder.Services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());
                AddFailingClient(builder, MessageOf(marker), () => Interlocked.Increment(ref calls));
            },
        };
        options.Settings["Logging:LogLevel:Default"] = "Trace";

        var result = await SinkProbe.RunAsync(options, app => CallFailingUpstreamAsync(app));

        calls.ShouldBeGreaterThan(1);
        result.CategoriesHolding(marker.Forbidden).ShouldContain("Polly");
    }

    private static string MessageOf(Marker marker) =>
        $"Upstream rejected {Marker.Email} / {Marker.Curp} for {marker.WorkerId} at {Marker.Coordinates}";

    private static void AddFailingClient(WebApplicationBuilder builder, string message, Action onCall)
    {
        builder.Services.AddHttpClient("upstream").ConfigurePrimaryHttpMessageHandler(() => new ThrowingHandler(message, onCall));

        // Keep the standard pipeline (retry, circuit breaker, timeouts) but make the back-off instant for the test.
        builder.Services.ConfigureAll<HttpStandardResilienceOptions>(options =>
        {
            options.Retry.Delay = TimeSpan.FromMilliseconds(1);
            options.Retry.MaxRetryAttempts = 2;
            options.Retry.UseJitter = false;
        });
    }

    private static async Task CallFailingUpstreamAsync(WebApplication app)
    {
        using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");

        await Should.ThrowAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://upstream.test/punches"), TestContext.Current.CancellationToken));
    }

    /// <summary>The bottom of the HttpClient pipeline: it never reaches a network, it fails with a message that embeds personal data.</summary>
    private sealed class ThrowingHandler(string message, Action onCall) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onCall();
            throw new HttpRequestException(message);
        }
    }
}
