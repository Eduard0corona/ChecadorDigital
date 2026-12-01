using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// SEC-031 in the host of the API: HSTS with preload on every HTTPS answer outside Development (the cookie of the BFF and, later, the SPA are served from
/// here), errors included; never in Development, where it would pin the development certificate of localhost in the browser.
/// </summary>
public sealed class TransportSecurityTests(ProductionApiFactory production, ApiFactory development)
    : IClassFixture<ProductionApiFactory>, IClassFixture<ApiFactory>
{
    private static readonly Uri PublicOrigin = new("https://api.jornada.test");

    [Fact]
    public async Task SEC_031_Outside_development_every_https_answer_carries_hsts_with_preload_errors_included()
    {
        using var client = production.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = PublicOrigin });

        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);
        using var unauthenticated = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
        using var missing = await client.GetAsync("/api/v1/no-such-route", TestContext.Current.CancellationToken);

        // The exception handler clears the answer (headers included) before it writes the 500.
        using var thrown = await client.GetAsync($"{TestEndpoints.Prefix}/throw", TestContext.Current.CancellationToken);

        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
        unauthenticated.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        thrown.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        foreach (var response in new[] { alive, unauthenticated, missing, thrown })
        {
            response.Headers.GetValues("Strict-Transport-Security").ShouldBe(["max-age=31536000; includeSubDomains; preload"], response.RequestMessage?.RequestUri?.AbsolutePath);
        }
    }

    [Fact]
    public async Task SEC_031_In_development_there_is_no_hsts_so_the_certificate_of_localhost_is_never_pinned()
    {
        using var client = development.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = PublicOrigin });

        using var alive = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        alive.StatusCode.ShouldBe(HttpStatusCode.OK);
        alive.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
    }
}
