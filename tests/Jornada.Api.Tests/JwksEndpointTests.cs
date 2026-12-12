using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Api.Verification;
using Jornada.Infrastructure.Exports;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// <c>GET /.well-known/jwks.json</c> (07 API-PublicVerify, SEC-054; BLK-F1-030 part 30b) on the real host: anonymous, outside <c>/api/v1</c>, with no session
/// nor tenant, cacheable, and the canonical JWK Set of <c>jornada-signature/v1</c> whose keys verify what the keys of the host sign. Development (the
/// default of <see cref="ApiFactory"/>) has local keys and no database: an endpoint that needed one would fail here.
/// </summary>
public sealed class JwksEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Path = "/.well-known/jwks.json";

    private static readonly byte[] Manifest = Encoding.UTF8.GetBytes("""{"folio":"0199a000-0000-7000-8000-000000000302","v":1}""");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_054_the_jwks_is_anonymous_cacheable_canonical_and_verifies_what_the_keys_of_the_host_sign()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(Path, Cancellation);
        var body = await response.Content.ReadAsByteArrayAsync(Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType.ShouldNotBeNull().MediaType.ShouldBe("application/jwk-set+json", "RFC 7517 §8.5.1");
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=300");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse("a public answer that any cache keeps carries no cookie");
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"], "the security headers of every answer (SEC-044)");

        var reading = JwksV1.Read(body);
        reading.IsValid.ShouldBeTrue();
        reading.Jwks!.Kids.ShouldBe(["export-signing-v1"], "Development publishes its local export-signing-v1");
        body.ShouldBe(reading.Jwks.Canonicalize(), "the canonical bytes of the set: no whitespace, members in order");
        JsonNode.Parse(body)!["keys"]!.AsArray().ShouldHaveSingleItem()!.AsObject().Select(static member => member.Key)
            .ShouldBe(["alg", "crv", "kid", "kty", "use", "x", "y"], "only the public part of the key, never d");

        // The keys the host publishes are the ones that sign: a manifest.jws by them verifies with the set as served (RF-AUT-003 CA2 with a changed manifest).
        var keys = factory.Services.GetRequiredService<IManifestKeySet>().ShouldBeOfType<LocalManifestKeys>();
        var jws = (await keys.SignAsync(Manifest, Cancellation)).Canonicalize();
        ManifestSignatureV1.Verify(jws, Manifest, reading.Jwks).ShouldBe(new SignatureVerification(null, "export-signing-v1"));
        ManifestSignatureV1.Verify(jws, (byte[])[.. Manifest, (byte)'\n'], reading.Jwks).Break.ShouldBe(SignatureBreak.BadSignature);

        // The same set on every request: the keys of a process do not change.
        using var again = await client.GetAsync(Path, Cancellation);
        (await again.Content.ReadAsByteArrayAsync(Cancellation)).ShouldBe(body);
    }

    [Fact]
    public async Task The_jwks_needs_no_session_nor_tenant_and_a_request_with_cookies_is_never_kept_by_a_shared_cache()
    {
        // The tenant of a request only comes from its token or session (TST-053): there is none here, and the endpoint never asks for one.
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Add("Cookie", "__Host-jornada=not-a-session");
        request.Headers.Add("X-Tenant-Id", "0199a000-0000-7000-8000-00000000000a");

        using var response = await client.SendAsync(request, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        JwksV1.Read(await response.Content.ReadAsByteArrayAsync(Cancellation)).IsValid.ShouldBeTrue();

        // A session of the BFF may renew its cookie on any answer: with cookies in the request, nothing is shared-cacheable.
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-store");
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public async Task Only_GET_reads_the_jwks(string method)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), Path) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };

        using var response = await client.SendAsync(request, Cancellation);

        response.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
        response.Content.Headers.ContentType?.MediaType.ShouldNotBe("application/jwk-set+json");
    }

    [Fact]
    public void The_endpoint_is_anonymous_requires_no_permission_and_is_outside_the_contract_of_api_v1()
    {
        var endpoint = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(static endpoint => endpoint.RoutePattern.RawText == JwksEndpoint.Path);

        endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>().ShouldBeNull();
        endpoint.Metadata.GetMetadata<IHttpMethodMetadata>().ShouldNotBeNull().HttpMethods.ShouldBe(["GET"]);
        File.ReadAllText(System.IO.Path.Combine(RepoRoot.Find(), "openapi", "v1.json")).ShouldNotContain("well-known");
    }

    [Fact]
    public void Outside_Development_the_jwks_is_read_from_the_keys_of_Key_Vault()
    {
        using var production = new ProductionApiFactory();
        using var client = production.CreateClient();

        production.Services.GetRequiredService<IManifestKeySet>().ShouldBeOfType<KeyVaultManifestKeys>().PublishedKids.ShouldBe(["export-signing-v1"]);
        production.Services.GetService<IManifestSigner>().ShouldBeNull("the API publishes the keys and never signs: the worker does");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://kv-jornada-test.vault.azure.net/")]
    [InlineData("https://kv-jornada-test.vault.azure.net/keys/export-signing-v1")]
    public void SEC_054_outside_Development_the_api_refuses_to_start_without_the_key_vault_of_the_signing_keys(string? vault)
    {
        // Local keys only in Development: anywhere else a package would be signed by a key that no verifier can find.
        using var factory = new ProductionApiFactory().WithWebHostBuilder(host => host.UseSetting("Exports:Signing:KeyVaultUri", vault));

        Should.Throw<Exception>(() => factory.CreateClient()).ToString().ShouldContain("Exports:Signing:KeyVaultUri");
    }

    [Theory]
    [InlineData("export-signing-v2", "export-signing-v1")]
    [InlineData("export-signing-v01", "export-signing-v01")]
    [InlineData(null, "export-signing-v1")]
    public void Outside_Development_the_api_refuses_to_start_when_the_active_key_is_not_a_published_kid(string? active, string published)
    {
        using var factory = new ProductionApiFactory().WithWebHostBuilder(host => host
            .UseSetting("Exports:Signing:ActiveKey", active)
            .UseSetting("Exports:Signing:PublishedKeys:0", published));

        Should.Throw<Exception>(() => factory.CreateClient()).ToString().ShouldContain("Exports:Signing:");
    }
}
