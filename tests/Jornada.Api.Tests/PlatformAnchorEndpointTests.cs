using System.Collections.Concurrent;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Http;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// <c>GET /anchors/platform/{date}</c> (07 API-PublicVerify, "Raíz de plataforma diaria (testigo público, solo hashes)"; 05 §5.6; ADR-IMP-013;
/// BLK-F1-031 part 31g-2) on the real host, with the WORM container in memory (<see cref="PlatformAnchorApiFactory"/>; the integration tests read it from
/// Azurite): anonymous and outside <c>/api/v1</c>, the exact bytes of <c>platform.json</c> as <c>application/json</c>, kept for a year by any cache when
/// the request has no cookie; a day without its document is 404 and a date out of form 400, which no cache keeps; no cookie and no quota.
/// </summary>
public sealed class PlatformAnchorEndpointTests(PlatformAnchorApiFactory factory) : IClassFixture<PlatformAnchorApiFactory>
{
    private const string Route = "/anchors/platform/{date}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_written_day_answers_the_exact_bytes_of_its_blob_that_any_cache_may_keep_for_a_year()
    {
        var document = factory.Anchors.Add(PlatformAnchorApiFactory.Written);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/anchors/platform/2027-01-14", Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsByteArrayAsync(Token)).ShouldBe(document, "the canonical bytes whose SHA-256 the next day chains, never re-serialized");
        response.Content.Headers.ContentType.ShouldNotBeNull().ToString().ShouldBe("application/json");
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=31536000, immutable", "a written day never changes (WORM)");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse("a public answer that any cache keeps carries no cookie");
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"], "the security headers of every answer (SEC-044)");
        PlatformDocumentV1.Parse(document).Date.ShouldBe(PlatformAnchorApiFactory.Written);
    }

    [Fact]
    public async Task A_request_with_cookies_gets_the_document_but_no_cache_keeps_it()
    {
        var document = factory.Anchors.Add(PlatformAnchorApiFactory.Written);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/anchors/platform/2027-01-14");
        request.Headers.Add("Cookie", "__Host-jornada=not-a-session");
        request.Headers.Add("X-Tenant-Id", "0199a000-0000-7000-8000-00000000000a");

        using var response = await client.SendAsync(request, Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, "it needs no session nor tenant, and a cookie that is not one changes nothing");
        (await response.Content.ReadAsByteArrayAsync(Token)).ShouldBe(document);
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-store", "the session of the BFF may renew its cookie on any answer");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
    }

    [Fact]
    public async Task A_day_without_its_document_is_404_NotFound_and_no_cache_keeps_it()
    {
        factory.Anchors.Add(PlatformAnchorApiFactory.Written);
        factory.Anchors.Add(PlatformAnchorApiFactory.Today);
        using var client = factory.CreateClient();

        foreach (var (date, read, because) in new[]
        {
            ("2027-01-15", true, "over, but not written yet (the job runs at 00:40 UTC of the next day)"),
            ("2026-12-01", true, "before the first day of the platform"),
            ("2027-01-16", false, "today: not over, so never read, even with a blob there"),
            ("2027-02-01", false, "a day to come"),
        })
        {
            var reads = factory.Anchors.Reads;
            using var response = await client.GetAsync($"/anchors/platform/{date}", Token);

            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, because);
            response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/problem+json", because);
            ((string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("NotFound", because);
            response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-store", because + ": the document may appear later");
            response.Headers.Contains("Set-Cookie").ShouldBeFalse(because);
            factory.Anchors.Reads.ShouldBe(reads + (read ? 1 : 0), because);
        }
    }

    [Fact]
    public async Task A_date_out_of_its_form_is_400_ValidationFailed_without_a_read_and_no_cache_keeps_it()
    {
        using var client = factory.CreateClient();
        var reads = factory.Anchors.Reads;

        foreach (var date in new[] { "2027-1-14", "20270114", "2027-02-30", "1899-12-31", "9999-01-01", "hoy", "2027-01-14T00:00:00Z" })
        {
            using var response = await client.GetAsync($"/anchors/platform/{Uri.EscapeDataString(date)}", Token);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, date);
            ((string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("ValidationFailed", date);
            response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-store", date);
        }

        factory.Anchors.Reads.ShouldBe(reads);
    }

    [Fact]
    public async Task Without_the_worm_container_every_day_is_404()
    {
        // Development without Anchors:ContainerUri, as the host ships: no reader is registered. ApiFactory keeps the real clock, so the day is past
        // for any run: a day that is not over answers 404 before the reader is looked at, and would not reach the branch this test is about.
        await using var plain = new ApiFactory();
        plain.Services.GetService<IPlatformAnchorReader>().ShouldBeNull();
        using var client = plain.CreateClient();

        using var response = await client.GetAsync("/anchors/platform/2020-01-14", Token);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-store");
    }

    [Fact]
    public void The_operation_is_anonymous_outside_api_v1_without_a_quota_and_only_answers_GET()
    {
        var endpoint = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(static endpoint => endpoint.RoutePattern.RawText?.StartsWith("/anchors/", StringComparison.Ordinal) == true)
            .ShouldHaveSingleItem("31g-3 adds the proof of a tenant only when the owner approves its route (ADR-IMP-013, point 10)");

        endpoint.RoutePattern.RawText.ShouldBe(Route);
        endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>().ShouldBeNull();
        endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldBeNull("SUPUESTO: no quota of its own, as the JWKS (question 18 of the note)");
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>().ShouldNotBeNull().HttpMethods.ShouldBe(["GET"]);
        endpoint.Metadata.GetMetadata<ContractExtensions>().ShouldNotBeNull().Sec.ShouldBe(["SEC-007", "SEC-009"]);
    }

    [Fact]
    public async Task The_contract_declares_the_operation_anonymous_with_the_shape_of_the_document_and_its_400_and_404()
    {
        var document = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(RepoRoot.Find(), "openapi", "v1.json"), Token))!;
        var get = document["paths"]![Route]!["get"]!;

        ((string?)get["operationId"]).ShouldBe("PublicVerify_GetPlatformAnchor");
        get["tags"]!.AsArray().Select(static tag => (string?)tag).ShouldBe(["API-PublicVerify"]);
        get["x-rf"]!.AsArray().ShouldBeEmpty("07 traces it to 05 §5.6, not to a requirement");
        get["x-sec"]!.AsArray().Select(static sec => (string?)sec).ShouldBe(["SEC-007", "SEC-009"]);
        get["x-roles"]!.AsArray().ShouldBeEmpty("anonymous");
        get["security"].ShouldBeNull("no credential");
        get["x-rate-limit-policy"].ShouldBeNull();
        get["parameters"]!.AsArray().Select(static parameter => (string?)parameter!["name"]).ShouldBe(["date"]);
        ((string?)get["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]).ShouldBe("#/components/schemas/PlatformRootDocument");
        get["responses"]!["400"]!["content"]!["application/problem+json"].ShouldNotBeNull();
        get["responses"]!["404"]!["content"]!["application/problem+json"].ShouldNotBeNull();

        // The seven keys of ADR-IMP-013, point 6: hashes and the day, nothing of a tenant.
        var schema = document["components"]!["schemas"]!["PlatformRootDocument"]!;
        schema["properties"]!.AsObject().Select(static property => property.Key)
            .ShouldBe(["v", "date", "basis", "prevPlatformSha256", "root", "generatedAt", "generator"], ignoreOrder: true);
        schema["required"]!.AsArray().Count.ShouldBe(7);
    }
}

/// <summary>
/// The real host in Development with the published side of the WORM container in memory (<see cref="MemoryPlatformAnchors"/>) and its clock at noon UTC of
/// the 16th of January of 2027: the 14th is written, the 15th not yet, the 16th is not over.
/// </summary>
public sealed class PlatformAnchorApiFactory : ApiFactory
{
    /// <summary>The day the tests write.</summary>
    public static readonly DateOnly Written = new(2027, 1, 14);

    /// <summary>Today, by the clock of the host.</summary>
    public static readonly DateOnly Today = new(2027, 1, 16);

    internal MemoryPlatformAnchors Anchors { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPlatformAnchorReader>();
            services.AddSingleton<IPlatformAnchorReader>(Anchors);
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(new FixedClock(Instant.FromUtc(2027, 1, 16, 12, 0)));
        });
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}

/// <summary>The <c>platform.json</c> of each day in memory, with how many times the endpoint read one.</summary>
internal sealed class MemoryPlatformAnchors : IPlatformAnchorReader
{
    private readonly ConcurrentDictionary<DateOnly, byte[]> _documents = new();
    private int _reads;

    public int Reads => Volatile.Read(ref _reads);

    /// <summary>Writes the document of <paramref name="day"/>, chained to the genesis, with one leaf; returns its bytes.</summary>
    public byte[] Add(DateOnly day)
    {
        var leaf = PlatformLeafV1.Of(Guid.Parse("0199a000-0000-7000-8000-00000000000a"), "{}"u8);
        var bytes = PlatformDocumentV1.Create(day, PlatformAnchorV1.Genesis(), [leaf], new DateTimeOffset(day.AddDays(1).ToDateTime(new TimeOnly(0, 40)), TimeSpan.Zero), "Jornada.Worker/1.0.0")
            .Canonicalize();
        return _documents.GetOrAdd(day, bytes);
    }

    public Task<AnchorBlob?> ReadDocumentAsync(DateOnly day, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        return Task.FromResult(_documents.TryGetValue(day, out var bytes) ? new AnchorBlob(bytes, "\"0x1\"", null) : null);
    }
}
