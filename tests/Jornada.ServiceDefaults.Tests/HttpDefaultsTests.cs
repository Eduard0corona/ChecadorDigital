using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Shouldly;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>Outbound HTTP defaults of every host: the standard resilience handler (ADR-001, 05 §16). No service discovery (D53).</summary>
public sealed class HttpDefaultsTests
{
    [Fact]
    public async Task Every_http_client_retries_transient_failures_by_default()
    {
        var builder = TestApp.CreateBuilder();
        builder.Services.AddHttpClient("probe");

        // Keep the standard pipeline (retry, circuit breaker, timeouts) but make the back-off instant for the test.
        builder.Services.ConfigureAll<HttpStandardResilienceOptions>(options => options.Retry.Delay = TimeSpan.FromMilliseconds(1));

        var calls = 0;
        await using var app = await TestApp.StartAsync(builder, application =>
            application.MapGet("/flaky", () => Interlocked.Increment(ref calls) < 3 ? Results.StatusCode(503) : Results.Text("recovered")));
        using var client = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient("probe");
        client.BaseAddress = TestApp.BaseAddress(app);

        using var response = await client.GetAsync(new Uri("/flaky", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("recovered");
        calls.ShouldBe(3, "two 503 answers must have been retried by the default resilience handler");
    }
}
