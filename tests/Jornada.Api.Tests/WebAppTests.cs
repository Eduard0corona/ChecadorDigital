using System.Net;
using Jornada.Api.Web;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The web app served by the host from its web root (05 §15.1: same origin as the API and the BFF), and the security headers of every answer of the
/// host (SEC-044, 05 §15.2): a strict CSP without <c>unsafe-inline</c>, never framed, no MIME sniffing and no Referer. The web root holds a stand-in
/// of the build of apps/web.
/// </summary>
public sealed class WebAppTests(WebAppApiFactory factory) : IClassFixture<WebAppApiFactory>
{
    [Theory]
    [InlineData("/")]
    [InlineData("/tablero")]
    [InlineData("/trabajadores/0199a000-0000-7000-8000-00000000000a/jornadas")]
    public async Task A_route_of_the_app_opened_directly_answers_its_page_revalidated_every_time(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("text/html");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(WebAppApiFactory.Marker);
        response.Headers.GetValues("Cache-Control").ShouldBe([WebAppHosting.RevalidateCache]);
    }

    [Fact]
    public async Task The_assets_of_the_build_are_cached_for_good_because_their_names_carry_their_hash()
    {
        using var client = factory.CreateClient();

        using var asset = await client.GetAsync("/assets/index-3f9a1c.js", TestContext.Current.CancellationToken);

        asset.StatusCode.ShouldBe(HttpStatusCode.OK);
        string.Join(", ", asset.Headers.GetValues("Cache-Control")).ShouldBe(WebAppHosting.ImmutableCache);
    }

    [Fact]
    public async Task A_file_that_is_not_in_the_build_is_a_404_and_not_the_page_of_the_app()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/assets/index-000000.js", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain(WebAppApiFactory.Marker);
    }

    [Theory]
    [InlineData("/api/v1/nothing-here")]
    [InlineData("/api/v1/me/nothing")]
    [InlineData("/api/v2/anything")]
    public async Task A_path_of_the_API_that_does_not_exist_is_never_the_page_of_the_app(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
    }

    [Theory]
    [InlineData("POST", "/alive", HttpStatusCode.MethodNotAllowed)]
    [InlineData("POST", "/health", HttpStatusCode.MethodNotAllowed)]
    [InlineData("GET", "/openapi/nothing", HttpStatusCode.NotFound)]
    public async Task The_probes_and_the_document_are_never_the_page_of_the_app(string method, string path, HttpStatusCode expected)
    {
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(expected, "a 200 with the page would be a false probe of availability (05 §16)");
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain(WebAppApiFactory.Marker);
    }

    [Fact]
    public async Task SEC_044_every_answer_carries_a_strict_content_security_policy_and_is_never_framed()
    {
        using var client = factory.CreateClient();
        using var page = await client.GetAsync("/tablero", TestContext.Current.CancellationToken);
        using var asset = await client.GetAsync("/assets/index-3f9a1c.js", TestContext.Current.CancellationToken);
        using var unauthenticated = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
        using var missing = await client.GetAsync("/api/v1/nothing-here", TestContext.Current.CancellationToken);
        using var probe = await client.GetAsync("/alive", TestContext.Current.CancellationToken);

        unauthenticated.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        foreach (var response in new[] { page, asset, unauthenticated, missing, probe })
        {
            var csp = response.Headers.GetValues("Content-Security-Policy").ShouldHaveSingleItem();
            csp.ShouldBe(WebAppHosting.ContentSecurityPolicy);
            csp.ShouldNotContain("unsafe-inline");
            csp.ShouldNotContain("unsafe-eval");
            csp.ShouldContain("frame-ancestors 'none'");
            csp.ShouldContain("script-src 'self'");
            csp.ShouldContain("worker-src 'self';");
            csp.ShouldNotContain("blob:");
            response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
            response.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
            response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        }
    }
}

/// <summary>The errors of the host carry the same headers: the exception handler clears the answer, and they are written when it starts.</summary>
public sealed class SecurityHeadersOnErrorsTests(TestEndpointsApiFactory factory) : IClassFixture<TestEndpointsApiFactory>
{
    [Fact]
    public async Task SEC_044_an_answer_of_500_carries_the_content_security_policy_too()
    {
        using var client = factory.CreateClient();

        using var thrown = await client.GetAsync($"{TestEndpoints.Prefix}/throw", TestContext.Current.CancellationToken);

        thrown.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        thrown.Headers.GetValues("Content-Security-Policy").ShouldBe([WebAppHosting.ContentSecurityPolicy]);
        thrown.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
    }
}

/// <summary>The real host with a stand-in of the build of apps/web in its web root: an index.html and one hashed asset.</summary>
public sealed class WebAppApiFactory : ApiFactory
{
    /// <summary>A text only the stand-in page contains.</summary>
    public const string Marker = "jornada-web-app-test-page";

    protected override void PrepareWebRoot(string webRoot)
    {
        File.WriteAllText(Path.Combine(webRoot, "index.html"), $"<!doctype html><html lang=\"es-MX\"><body><div id=\"root\">{Marker}</div></body></html>");
        Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
        File.WriteAllText(Path.Combine(webRoot, "assets", "index-3f9a1c.js"), "export {};");
    }
}
