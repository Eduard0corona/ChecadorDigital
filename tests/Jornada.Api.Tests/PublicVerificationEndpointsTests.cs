using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Api.Auth;
using Jornada.Api.RateLimiting;
using Jornada.Infrastructure.Exports;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Platform.Contracts.PublicVerification;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NodaTime;
using Shouldly;

namespace Jornada.Api.Tests;

/// <summary>
/// The public verification of <c>/verify</c> (07 API-PublicVerify, RF-AUT-004; BLK-F1-031 part 31e) on the real host, with the registry of Platform in
/// memory (<see cref="PublicVerificationApiFactory"/>; <c>PublicVerificationEndpointsTests</c> of the integration tests reads it from SQL Server) and the
/// keys of Development of the host, which sign the manifests here: anonymous, <c>Authentic</c> or <c>NoMatch</c> with the same members, as JSON or as a
/// page by <c>Accept</c>, the code normalized, the folio, a <c>manifest.json</c> with its <c>manifest.jws</c>, the quota <c>auth-sensitive</c> of each
/// address with its 429, no cookie, and nothing of the tenant nor any id.
/// </summary>
public sealed class PublicVerificationEndpointsTests(PublicVerificationApiFactory factory) : IClassFixture<PublicVerificationApiFactory>
{
    private const string LookupPath = "/verify/{code}";

    private const string ManifestsPath = "/verify/manifests";

    private const string LegalName = "Empresa X, S.A. de C.V.";

    private const string NoMatchBody = """{"result":"NoMatch","kind":null,"generatedOn":null,"employerName":null,"recordCount":null}""";

    private const string BrowserAccept = "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8";

    /// <summary>21:15 of 3-feb-2027 in the Centre: the 4th in UTC, the 3rd in the zone the answer shows (RF-AUT-004 CA1: "generado el 03-feb-2027").</summary>
    private static readonly Instant GeneratedAt = Instant.FromUtc(2027, 2, 4, 3, 15, 7) + Duration.FromMilliseconds(482);

    private static int _addresses;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_AUT_004_CA1_a_valid_code_answers_Authentic_with_the_date_of_generation_and_the_employer()
    {
        var entry = factory.Records.Add(Entry() with { RecordCount = 1240 });

        using var response = await GetAsync("/verify/" + entry.Code);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync(Token)).ShouldBe(
            """{"result":"Authentic","kind":"AuthorityExport","generatedOn":"2027-02-03","employerName":"Empresa X, S.A. de C.V.","recordCount":1240}""");
        response.Headers.CacheControl!.ToString().ShouldBe("no-store", "a verification is never kept by a cache, which would answer around the quota");
        response.Headers.Vary.ShouldContain("Accept", "the same path answers the page");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        factory.Records.Reads(entry.Code).ShouldBe(1);
    }

    [Fact]
    public async Task RF_AUT_004_CA1_a_browser_gets_the_page_Autentico_generado_el_03_feb_2027_por_the_employer_written_by_the_server()
    {
        var entry = factory.Records.Add(Entry() with { RecordCount = 1240 });

        using var response = await GetAsync("/verify/" + entry.Code, BrowserAccept);
        var page = await response.Content.ReadAsStringAsync(Token);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.ToString().ShouldBe("text/html; charset=utf-8");
        page.ShouldContain("<p>Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V.</p>");
        page.ShouldContain("<p>Número de registros: 1,240</p>");
        page.ShouldNotContain(PublicVerificationApiFactory.WebAppMarker, Case.Sensitive, "the page of the server, not the web app");
        page.ShouldNotContain("<script", Case.Insensitive);
        page.ShouldNotContain(entry.Code);
        response.Headers.CacheControl!.ToString().ShouldBe("no-store");
        response.Headers.Vary.ShouldContain("Accept");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("script-src 'self'", Case.Sensitive, "the CSP of the host, unchanged");
        factory.Records.Reads(entry.Code).ShouldBe(1);
    }

    [Fact]
    public async Task A_code_that_does_not_exist_and_a_revoked_or_expired_record_answer_NoMatch_with_the_same_status_headers_and_members()
    {
        var revoked = factory.Records.Add(Entry() with { RevokedAt = PublicVerificationApiFactory.Now - Duration.FromDays(1) });
        var expired = factory.Records.Add(Entry() with { ExpiresAt = PublicVerificationApiFactory.Now });
        var authentic = factory.Records.Add(Entry());
        var missing = NewCode();
        string? firstPage = null;

        foreach (var code in new[] { missing, revoked.Code, expired.Code })
        {
            using var response = await GetAsync("/verify/" + code);

            response.StatusCode.ShouldBe(HttpStatusCode.OK, code);
            response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
            (await response.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatchBody, code);
            response.Headers.CacheControl!.ToString().ShouldBe("no-store");
            response.Headers.Contains("Set-Cookie").ShouldBeFalse();

            // One read each, found or not: the time of the answer does not tell a record that exists from one that does not.
            factory.Records.Reads(code).ShouldBe(1, code);

            // The page is the same too.
            using var page = await GetAsync("/verify/" + code, BrowserAccept);
            var html = await page.Content.ReadAsStringAsync(Token);
            html.ShouldContain("<p>No coincide</p>");
            (firstPage ??= html).ShouldBe(html, code);
        }

        // The same members as an authentic answer, only null.
        using var found = await GetAsync("/verify/" + authentic.Code);
        Members(await found.Content.ReadAsStringAsync(Token)).ShouldBe(Members(NoMatchBody));
        Members(NoMatchBody).ShouldBe(["result", "kind", "generatedOn", "employerName", "recordCount"]);
    }

    [Theory]
    [InlineData("V7Q2-K9M4-XP3U")]
    [InlineData("V7Q2-K9M4-XP3")]
    [InlineData("V7Q2-K9M4-XP3DD")]
    [InlineData("V7Q2_K9M4_XP3D")]
    [InlineData("V7Q2-K9M4-XP3D' OR 1=1 --")]
    [InlineData("ıiii-0000-0000")]
    [InlineData("0199a000-0000-7000-8000-00000000030")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000000")]
    public async Task A_text_that_is_neither_a_code_nor_a_folio_answers_NoMatch_without_a_read(string typed)
    {
        var before = factory.Records.AllReads;

        using var response = await GetAsync("/verify/" + Uri.EscapeDataString(typed));
        using var page = await GetAsync("/verify/" + Uri.EscapeDataString(typed), BrowserAccept);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatchBody);
        (await page.Content.ReadAsStringAsync(Token)).ShouldContain("<p>No coincide</p>");
        factory.Records.AllReads.ShouldBe(before);
    }

    [Theory]
    [InlineData("a1b0-c1d0-e1f0")]
    [InlineData("A1B0 C1D0 E1F0")]
    [InlineData("  a1b0c1d0e1f0  ")]
    [InlineData("AIB0-CLD0-EiFo")]
    [InlineData("alb0 - cld0 - e1fO")]
    [InlineData("A1B-0C1D0E-1F0")]
    public async Task What_a_person_types_is_normalized_to_the_printed_code_before_the_lookup(string typed)
    {
        // Lower case, spaces, hyphens anywhere, and the aliases of Crockford (I and L are 1, O is 0).
        factory.Records.AddIfMissing(Entry() with { Code = "A1B0-C1D0-E1F0" });
        var before = factory.Records.Reads("A1B0-C1D0-E1F0");

        using var response = await GetAsync("/verify/" + Uri.EscapeDataString(typed));

        Result(await response.Content.ReadAsStringAsync(Token)).ShouldBe("Authentic", typed);
        factory.Records.Reads("A1B0-C1D0-E1F0").ShouldBe(before + 1);
    }

    [Fact]
    public async Task A_folio_is_looked_up_as_a_folio_and_the_answer_names_no_id()
    {
        var entry = factory.Records.Add(Entry());

        using var response = await GetAsync("/verify/" + entry.Folio.ToString().ToUpperInvariant());
        var body = await response.Content.ReadAsStringAsync(Token);

        Result(body).ShouldBe("Authentic");
        factory.Records.Reads(entry.Folio.ToString()).ShouldBe(1);
        factory.Records.Reads(entry.Code).ShouldBe(0, "a folio is never taken for a code");
        body.ShouldNotContain(entry.Folio.ToString(), Case.Insensitive);
        body.ShouldNotContain(entry.Code);

        // A folio without a record.
        using var unknown = await GetAsync("/verify/" + Guid.CreateVersion7());
        (await unknown.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatchBody);
    }

    [Fact]
    public async Task An_employer_who_is_a_persona_fisica_shows_Patron_registrado()
    {
        var entry = factory.Records.Add(Entry() with { EmployerLegalName = null });

        using var response = await GetAsync("/verify/" + entry.Code);
        using var page = await GetAsync("/verify/" + entry.Code, BrowserAccept);

        ((string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!["employerName"]).ShouldBe("Patrón registrado");
        (await page.Content.ReadAsStringAsync(Token)).ShouldContain("generado el 03-feb-2027 por Patrón registrado</p>");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("*/*")]
    [InlineData("application/json")]
    [InlineData("application/json, application/problem+json")]
    [InlineData("application/*")]
    [InlineData("text/html;q=0.5, application/json")]
    public async Task The_client_of_the_web_curl_and_fetch_get_the_JSON(string? accept)
    {
        var entry = factory.Records.Add(Entry());

        using var response = await GetAsync("/verify/" + entry.Code, accept);

        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json", accept);
        Result(await response.Content.ReadAsStringAsync(Token)).ShouldBe("Authentic");
    }

    [Theory]
    [InlineData(BrowserAccept)]
    [InlineData("text/html")]
    [InlineData("application/json;q=0.5, text/html")]
    [InlineData("application/json;q=0")]
    [InlineData("application/xml")]
    [InlineData("image/png")]
    public async Task Whatever_does_not_prefer_JSON_gets_the_page_never_a_406(string accept)
    {
        var entry = factory.Records.Add(Entry());

        using var response = await GetAsync("/verify/" + entry.Code, accept);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, accept);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/html", accept);
        (await response.Content.ReadAsStringAsync(Token)).ShouldContain("<p>Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V.</p>");
    }

    [Fact]
    public async Task A_manifest_registered_and_in_force_with_its_signature_by_a_published_key_is_Authentic()
    {
        var (entry, manifest, signature) = await SignedAsync();

        using var response = await PostAsync(Upload(manifest, signature));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync(Token)).ShouldBe(
            """{"result":"Authentic","kind":"AuthorityExport","generatedOn":"2027-02-03","employerName":"Empresa X, S.A. de C.V.","recordCount":9}""");
        response.Headers.CacheControl!.ToString().ShouldBe("no-store");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        factory.Records.Reads(Convert.ToHexStringLower(entry.ManifestSha256.Span)).ShouldBe(1, "the SHA-256 the server computed of the bytes it received");
    }

    // The part of RF-AUT-004 CA2 the server can check (the manifest and its signature); the files of the package are compared by jornada-verify and by
    // the page of part 31f, so this test does not carry the name of the criterion.
    [Fact]
    public async Task An_altered_manifest_a_signature_of_another_manifest_and_one_that_is_not_a_signature_are_NoMatch_without_telling_which()
    {
        var (entry, manifest, signature) = await SignedAsync();
        var signer = (IManifestSigner)factory.Services.GetRequiredService<IManifestKeySet>();
        var other = (await signer.SignAsync("{\"v\":1,\"other\":true}"u8.ToArray(), Token)).Canonicalize();
        var altered = manifest.ToArray();
        altered[^2] ^= 0x01;
        var corrupt = signature.ToArray();
        corrupt[^3] = corrupt[^3] == (byte)'A' ? (byte)'B' : (byte)'A';

        foreach (var (upload, reason) in new[]
                 {
                     (Upload(altered, signature), "a byte of the manifest changed: another SHA-256, and the signature no longer verifies"),
                     (Upload(manifest, other), "the manifest is registered, the signature is of another manifest"),
                     (Upload(manifest, corrupt), "the manifest is registered, the signature was altered"),
                     (Upload(manifest, "not a signature"u8.ToArray()), "the manifest is registered, the jws is not a signature"),
                 })
        {
            using var response = await PostAsync(upload);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, reason);
            (await response.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatchBody, reason);
        }

        // Each one read the registry: the answer takes as long whichever check failed.
        factory.Records.Reads(Convert.ToHexStringLower(entry.ManifestSha256.Span)).ShouldBe(3);
        factory.Records.Reads(Convert.ToHexStringLower(SHA256.HashData(altered))).ShouldBe(1);
    }

    [Fact]
    public async Task A_signed_manifest_that_the_registry_does_not_have_or_no_longer_vouches_for_is_NoMatch()
    {
        var signer = (IManifestSigner)factory.Services.GetRequiredService<IManifestKeySet>();
        var unregistered = "{\"v\":1,\"unregistered\":true}"u8.ToArray();
        var signature = (await signer.SignAsync(unregistered, Token)).Canonicalize();
        var (_, revokedManifest, revokedSignature) = await SignedAsync(static entry => entry with { RevokedAt = PublicVerificationApiFactory.Now });
        var (_, expiredManifest, expiredSignature) = await SignedAsync(static entry => entry with { ExpiresAt = PublicVerificationApiFactory.Now });

        foreach (var upload in new[] { Upload(unregistered, signature), Upload(revokedManifest, revokedSignature), Upload(expiredManifest, expiredSignature) })
        {
            using var response = await PostAsync(upload);
            (await response.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatchBody);
        }

        factory.Records.Reads(Convert.ToHexStringLower(SHA256.HashData(unregistered))).ShouldBe(1);
    }

    [Fact]
    public async Task An_upload_without_both_files_in_base64_or_with_a_signature_over_a_kilobyte_is_NoMatch_without_a_read()
    {
        var (_, manifest, signature) = await SignedAsync();
        var before = factory.Records.AllReads;

        foreach (var upload in new object[]
                 {
                     new { manifestJson = Convert.ToBase64String(manifest) },
                     new { manifestJws = Convert.ToBase64String(signature) },
                     new { manifestJson = (string?)null, manifestJws = (string?)null },
                     new { manifestJson = "", manifestJws = Convert.ToBase64String(signature) },
                     new { manifestJson = Convert.ToBase64String(manifest), manifestJws = Encoding.ASCII.GetString(signature) },
                     new { manifestJson = Encoding.UTF8.GetString(manifest), manifestJws = Convert.ToBase64String(signature) },
                     new { manifestJson = Convert.ToBase64String(manifest), manifestJws = Convert.ToBase64String(new byte[1025]) },
                     new { manifestSha256 = Convert.ToHexStringLower(SHA256.HashData(manifest)) },
                 })
        {
            using var response = await PostAsync(upload);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await response.Content.ReadAsStringAsync(Token)).ShouldBe(NoMatchBody);
        }

        factory.Records.AllReads.ShouldBe(before, "a hash alone verifies nothing: 07 asks for the manifest and its signature");
    }

    [Fact]
    public async Task A_body_that_is_not_JSON_is_a_400_or_a_415_one_over_256_KB_a_413_and_none_reads_anything()
    {
        var before = factory.Records.AllReads;

        using var malformed = await SendAsync(new StringContent("{", Encoding.UTF8, "application/json"));
        malformed.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // A page of another site can only send it as a simple request, whose body is not JSON.
        using var simple = await SendAsync(new StringContent("""{"manifestJson":"e30=","manifestJws":"e30="}""", Encoding.UTF8, "text/plain"));
        simple.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);

        // 07 §1.1: a JSON body is at most 256 KB.
        var huge = JsonContent.Create(new { manifestJson = Convert.ToBase64String(new byte[200 * 1024]), manifestJws = "e30=" });
        await huge.LoadIntoBufferAsync(Token);
        huge.Headers.ContentLength.ShouldNotBeNull().ShouldBeGreaterThan(256 * 1024);
        using var tooLarge = await SendAsync(huge);
        tooLarge.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        tooLarge.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        ((string?)JsonNode.Parse(await tooLarge.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("PayloadTooLarge");

        factory.Records.AllReads.ShouldBe(before);
    }

    [Fact]
    public async Task A_manifest_that_fills_the_body_up_to_256_KB_is_read()
    {
        // The largest manifest that fits: 07 §1.1 bounds the body, not the manifest.
        var manifest = Encoding.ASCII.GetBytes("{\"v\":1,\"pad\":\"" + new string('a', 190 * 1024) + "\"}");
        var signer = (IManifestSigner)factory.Services.GetRequiredService<IManifestKeySet>();
        var signature = (await signer.SignAsync(manifest, Token)).Canonicalize();
        factory.Records.Add(Entry() with { ManifestSha256 = SHA256.HashData(manifest) });

        using var response = await PostAsync(Upload(manifest, signature));

        Result(await response.Content.ReadAsStringAsync(Token)).ShouldBe("Authentic");
    }

    [Fact]
    public async Task Past_ten_requests_an_address_gets_429_RateLimited_with_Retry_After_and_another_address_does_not()
    {
        var address = NewAddress();
        var entry = factory.Records.Add(Entry());
        var nothing = Upload("{}"u8.ToArray(), "e30="u8.ToArray());

        // The lookups by code, the pages and the checks of manifests share the bucket of the address: 10 in all (07 §1.7).
        for (var request = 0; request < 4; request++)
        {
            (await GetAsync("/verify/" + NewCode(), address: address)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await PostAsync(nothing, address)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await GetAsync("/verify/" + NewCode(), BrowserAccept, address)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync("/verify/" + NewCode(), BrowserAccept, address)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var rejected = await GetAsync("/verify/" + entry.Code, address: address);
        rejected.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        rejected.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = JsonNode.Parse(await rejected.Content.ReadAsStringAsync(Token))!;
        ((string?)problem["code"]).ShouldBe("RateLimited");
        ((int?)problem["status"]).ShouldBe(429);
        var seconds = int.Parse(rejected.Headers.GetValues("Retry-After").Single(), CultureInfo.InvariantCulture);
        seconds.ShouldBeInRange(1, 90, "one request back every 90 seconds");
        rejected.Headers.GetValues(RateLimitResponse.PolicyHeader).Single().ShouldBe("\"auth-sensitive\";q=10;w=900");
        rejected.Headers.GetValues(RateLimitResponse.LimitHeader).Single().ShouldBe($"\"auth-sensitive\";r=0;t={seconds}");
        rejected.Headers.Contains("Set-Cookie").ShouldBeFalse();
        factory.Records.Reads(entry.Code).ShouldBe(0, "a request over the quota reads nothing");

        (await PostAsync(nothing, address)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        (await GetAsync("/verify/" + entry.Code, BrowserAccept, address)).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);

        // Another address has its own bucket.
        (await GetAsync("/verify/" + entry.Code)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_addresses_of_one_IPv6_subscriber_share_a_bucket()
    {
        var prefix = "2001:db8:" + RandomNumberGenerator.GetInt32(0x10000).ToString("x", CultureInfo.InvariantCulture) + ":"
            + RandomNumberGenerator.GetInt32(0x10000).ToString("x", CultureInfo.InvariantCulture) + ":";
        for (var request = 0; request < 10; request++)
        {
            (await GetAsync("/verify/" + NewCode(), address: prefix + ":" + (request + 1).ToString("x", CultureInfo.InvariantCulture))).StatusCode
                .ShouldBe(HttpStatusCode.OK);
        }

        (await GetAsync("/verify/" + NewCode(), address: prefix + "ffff:1:2:3")).StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public void The_limit_by_default_is_that_of_07_a_bucket_of_ten_that_gets_one_back_every_90_seconds_without_a_queue()
    {
        var limits = new AuthSensitiveLimits();
        (limits.Requests, limits.WindowMinutes).ShouldBe((10, 15));
        limits.IsValid.ShouldBeTrue();

        var bucket = limits.ToTokenBucket();
        bucket.TokenLimit.ShouldBe(10);
        bucket.TokensPerPeriod.ShouldBe(1);
        bucket.ReplenishmentPeriod.ShouldBe(TimeSpan.FromSeconds(90));
        bucket.QueueLimit.ShouldBe(0);
        bucket.AutoReplenishment.ShouldBeTrue();

        new AuthSensitiveLimits { Requests = 0 }.IsValid.ShouldBeFalse();
        new AuthSensitiveLimits { Requests = 100_001 }.IsValid.ShouldBeFalse();
        new AuthSensitiveLimits { WindowMinutes = 0 }.IsValid.ShouldBeFalse();
        new AuthSensitiveLimits { WindowMinutes = 1_441 }.IsValid.ShouldBeFalse();
        factory.Services.GetRequiredService<IOptions<AuthSensitiveLimits>>().Value.Requests.ShouldBe(10, "the host reads its configuration");
    }

    [Fact]
    public void A_wrong_limit_stops_the_host()
    {
        using var wrong = new WrongLimitsApiFactory();
        Should.Throw<OptionsValidationException>(() => wrong.CreateClient()).Message.ShouldContain("RateLimiting:AuthSensitive");
    }

    [Theory]
    [InlineData("201.150.10.45", "201.150.10.45")]
    [InlineData("::ffff:201.150.10.45", "201.150.10.45")]
    [InlineData("2001:db8:1:2:3:4:5:6", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2:ffff:ffff:ffff:ffff", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    [InlineData("fe80::1%3", "fe80::/64")]
    [InlineData(null, "unknown")]
    public void The_partition_is_the_IPv4_address_or_the_64_of_an_IPv6_address(string? address, string partition) =>
        AuthSensitivePolicy.PartitionOf(address is null ? null : IPAddress.Parse(address)).ShouldBe(partition);

    [Fact]
    public async Task Anonymous_without_a_cookie_nor_a_session_and_nothing_of_the_tenant_or_an_id_in_the_answer_nor_in_the_logs()
    {
        var (entry, manifest, signature) = await SignedAsync();
        var tenant = Guid.CreateVersion7();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/verify/" + entry.Code);
        request.Headers.Add(PublicVerificationApiFactory.AddressHeader, NewAddress());
        request.Headers.Add("Cookie", BffAuthentication.CookieName + "=not-a-session");
        request.Headers.Add("X-Tenant-Id", tenant.ToString());

        using var response = await client.SendAsync(request, Token);
        var body = await response.Content.ReadAsStringAsync(Token);
        using var posted = await PostAsync(Upload(manifest, signature));
        var checkedBody = await posted.Content.ReadAsStringAsync(Token);

        // A cookie that is no session changes nothing: the operation needs none, and nothing here sets one.
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();
        Result(body).ShouldBe("Authentic");
        Result(checkedBody).ShouldBe("Authentic");
        string[] hidden = [tenant.ToString(), entry.Folio.ToString(), entry.Code, Convert.ToHexString(entry.ManifestSha256.Span)];
        foreach (var value in hidden)
        {
            body.ShouldNotContain(value, Case.Insensitive);
            checkedBody.ShouldNotContain(value, Case.Insensitive);
        }

        // SEC-047: nothing logs the code, the folio, the hash, the manifest or the name.
        foreach (var log in factory.Logs.Entries)
        {
            foreach (var value in hidden.Skip(1).Append(LegalName).Append(Convert.ToBase64String(manifest)[..32]))
            {
                log.Message.ShouldNotContain(value, Case.Insensitive, log.Category);
            }
        }
    }

    [Fact]
    public async Task With_the_cookie_of_the_web_the_POST_needs_X_CSRF_as_every_unsafe_method_and_without_a_cookie_it_does_not()
    {
        var (_, manifest, signature) = await SignedAsync();
        var before = factory.Records.AllReads;

        // 07 §2, SEC-044: the cookie travels, so a page of another site could send it; the header is what it cannot set.
        using var withoutHeader = await SendAsync(JsonContent.Create(Upload(manifest, signature)), cookie: true);
        withoutHeader.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        factory.Records.AllReads.ShouldBe(before);

        using var withHeader = await SendAsync(JsonContent.Create(Upload(manifest, signature)), cookie: true, csrf: true);
        Result(await withHeader.Content.ReadAsStringAsync(Token)).ShouldBe("Authentic");
        using var withoutCookie = await PostAsync(Upload(manifest, signature));
        Result(await withoutCookie.Content.ReadAsStringAsync(Token)).ShouldBe("Authentic");
    }

    [Fact]
    public void The_operations_are_anonymous_with_the_quota_auth_sensitive_and_their_paths_are_outside_api_v1()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(static endpoint => endpoint.RoutePattern.RawText?.StartsWith("/verify/", StringComparison.Ordinal) == true)
            .ToDictionary(static endpoint => endpoint.RoutePattern.RawText!, StringComparer.Ordinal);

        endpoints.Keys.ShouldBe([LookupPath, ManifestsPath], ignoreOrder: true);
        foreach (var (path, method) in new[] { (LookupPath, "GET"), (ManifestsPath, "POST") })
        {
            var endpoint = endpoints[path];
            endpoint.Metadata.GetMetadata<IAllowAnonymous>().ShouldNotBeNull(path);
            endpoint.Metadata.GetMetadata<RequiredPermissionMetadata>().ShouldBeNull(path);
            endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>().ShouldNotBeNull(path).PolicyName.ShouldBe("auth-sensitive");
            endpoint.Metadata.GetMetadata<IHttpMethodMetadata>().ShouldNotBeNull(path).HttpMethods.ShouldBe([method]);
        }

        endpoints[LookupPath].Metadata.GetMetadata<HtmlPageMetadata>().ShouldNotBeNull();
        endpoints[ManifestsPath].Metadata.GetMetadata<IRequestSizeLimitMetadata>().ShouldNotBeNull().MaxRequestBodySize.ShouldBe((long?)(256 * 1024));
    }

    [Fact]
    public async Task The_contract_declares_both_operations_anonymous_with_RF_AUT_004_and_their_429_and_an_answer_without_ids()
    {
        var document = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(RepoRoot.Find(), "openapi", "v1.json"), Token))!;
        var get = document["paths"]![LookupPath]!["get"]!;
        var post = document["paths"]![ManifestsPath]!["post"]!;

        foreach (var (operation, id) in new[] { (get, "PublicVerify_Get"), (post, "PublicVerify_CheckManifest") })
        {
            ((string?)operation["operationId"]).ShouldBe(id);
            operation["tags"]!.AsArray().Select(static tag => (string?)tag).ShouldBe(["API-PublicVerify"]);
            operation["x-rf"]!.AsArray().Select(static rf => (string?)rf).ShouldBe(["RF-AUT-004"]);
            operation["x-sec"]!.AsArray().Select(static sec => (string?)sec).ShouldContain("SEC-009");
            operation["x-roles"]!.AsArray().ShouldBeEmpty("anonymous");
            operation["security"].ShouldBeNull(id + ": no credential");
            ((string?)operation["x-rate-limit-policy"]).ShouldBe("auth-sensitive");
            operation["responses"]!["429"]!["headers"]!["Retry-After"].ShouldNotBeNull();
            ((string?)operation["responses"]!["200"]!["headers"]!["Cache-Control"]!["schema"]!["const"]).ShouldBe("no-store");
            ((string?)operation["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]).ShouldBe("#/components/schemas/PublicVerificationView");
        }

        // GET: HTML or JSON by Accept (07); the parameter is the code of 07, which also takes a folio (RF-AUT-004).
        ((string?)get["responses"]!["200"]!["content"]!["text/html"]!["schema"]!["type"]).ShouldBe("string");
        get["parameters"]!.AsArray().Select(static parameter => (string?)parameter!["name"]).ShouldBe(["code"]);

        // POST: manifest.json and manifest.jws (07), its 413 and its 415.
        ((string?)post["requestBody"]!["content"]!["application/json"]!["schema"]!["$ref"]).ShouldBe("#/components/schemas/PublicManifestUpload");
        post["responses"]!["413"].ShouldNotBeNull();
        post["responses"]!["415"].ShouldNotBeNull();

        document["components"]!["schemas"]!["PublicVerificationView"]!["properties"]!.AsObject().Select(static property => property.Key)
            .ShouldBe(["result", "kind", "generatedOn", "employerName", "recordCount"]);
        document["components"]!["schemas"]!["PublicManifestUpload"]!["properties"]!.AsObject().Select(static property => property.Key)
            .ShouldBe(["manifestJson", "manifestJws"]);
    }

    private static PublicVerificationEntry Entry() =>
        new(NewCode(), Guid.CreateVersion7(), PublicVerificationKind.AuthorityExport, SHA256.HashData(Guid.NewGuid().ToByteArray()), LegalName, 9, GeneratedAt, null, null);

    private static string NewCode()
    {
        const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        var symbols = RandomNumberGenerator.GetString(Alphabet, 12);
        return string.Join('-', symbols[..4], symbols[4..8], symbols[8..]);
    }

    // A fresh address for each request that does not name one, never repeated in the run: each test spends its own quota.
    private static string NewAddress()
    {
        var next = Interlocked.Increment(ref _addresses);
        return string.Create(CultureInfo.InvariantCulture, $"10.{(next >> 16) & 255}.{(next >> 8) & 255}.{next & 255}");
    }

    private static string[] Members(string json) => [.. JsonNode.Parse(json)!.AsObject().Select(static member => member.Key)];

    private static string? Result(string json) => (string?)JsonNode.Parse(json)!["result"];

    private static object Upload(byte[] manifest, byte[] signature) =>
        new { manifestJson = Convert.ToBase64String(manifest), manifestJws = Convert.ToBase64String(signature) };

    // A manifest signed with the keys the host publishes, and its record in the registry; the manifest is any bytes, as the server only hashes it.
    private async Task<(PublicVerificationEntry Entry, byte[] Manifest, byte[] Signature)> SignedAsync(
        Func<PublicVerificationEntry, PublicVerificationEntry>? change = null)
    {
        var manifest = Encoding.UTF8.GetBytes($$"""{"v":1,"kind":"AuthorityExport","folio":"{{Guid.CreateVersion7()}}"}""");
        var signer = (IManifestSigner)factory.Services.GetRequiredService<IManifestKeySet>();
        var signature = (await signer.SignAsync(manifest, Token)).Canonicalize();
        var entry = factory.Records.Add((change ?? (static entry => entry))(Entry() with { ManifestSha256 = SHA256.HashData(manifest) }));
        return (entry, manifest, signature);
    }

    private async Task<HttpResponseMessage> GetAsync(string path, string? accept = null, string? address = null)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(PublicVerificationApiFactory.AddressHeader, address ?? NewAddress());
        if (accept is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept", accept);
        }

        return await client.SendAsync(request, Token);
    }

    private Task<HttpResponseMessage> PostAsync(object body, string? address = null) => SendAsync(JsonContent.Create(body), address);

    private async Task<HttpResponseMessage> SendAsync(HttpContent content, string? address = null, bool cookie = false, bool csrf = false)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, ManifestsPath) { Content = content };
        request.Headers.Add(PublicVerificationApiFactory.AddressHeader, address ?? NewAddress());
        if (cookie)
        {
            request.Headers.Add("Cookie", BffAuthentication.CookieName + "=not-a-session");
        }

        if (csrf)
        {
            request.Headers.Add(CsrfProtection.HeaderName, "1");
        }

        return await client.SendAsync(request, Token);
    }

    private sealed class WrongLimitsApiFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(AuthSensitiveLimits.Section + ":Requests", "0");
        }
    }
}

/// <summary>
/// The real host in Development with the public registry of verification in memory (<see cref="Records"/>), a fixed clock, a page of the web app (which
/// <c>/verify</c> never answers), and the address of the client taken from <see cref="AddressHeader"/>, as the front end would resolve it, so each test
/// spends the quota of its own address. The keys of the manifests are those of Development, in the memory of the host.
/// </summary>
public sealed class PublicVerificationApiFactory : ApiFactory
{
    /// <summary>The header with the address of the client of a request of the tests.</summary>
    public const string AddressHeader = "X-Test-Client-Address";

    /// <summary>What the page of the web app says.</summary>
    public const string WebAppMarker = "aplicacion-web-de-prueba";

    /// <summary>The instant of the requests: the registry vouches for its documents at this moment.</summary>
    public static readonly Instant Now = Instant.FromUtc(2027, 2, 10, 17, 0);

    internal InMemoryPublicVerificationRecords Records { get; } = new();

    protected override void PrepareWebRoot(string webRoot) =>
        File.WriteAllText(Path.Combine(webRoot, "index.html"), $"<!doctype html><html lang=\"es-MX\"><body><div id=\"root\">{WebAppMarker}</div></body></html>");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPublicVerificationRecords>();
            services.AddSingleton<IPublicVerificationRecords>(Records);
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(new FixedClock(Now));
            services.AddTransient<IStartupFilter, ClientAddressFilter>();
        });
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }

    // Before the pipeline of the host: the connection comes from the address the test names.
    private sealed class ClientAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(static (context, nextMiddleware) =>
            {
                if (IPAddress.TryParse(context.Request.Headers[AddressHeader].ToString(), out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }
}

/// <summary>The public registry in memory, with the reads it served by their key (the code, the folio or the SHA-256 in lower-case hexadecimal).</summary>
internal sealed class InMemoryPublicVerificationRecords : IPublicVerificationRecords
{
    private readonly ConcurrentDictionary<string, PublicVerificationEntry> _byCode = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _reads = new(StringComparer.Ordinal);

    /// <summary>Every read served.</summary>
    public int AllReads => _reads.Values.Sum();

    public PublicVerificationEntry Add(PublicVerificationEntry entry)
    {
        _byCode[entry.Code] = entry;
        return entry;
    }

    public void AddIfMissing(PublicVerificationEntry entry) => _byCode.TryAdd(entry.Code, entry);

    /// <summary>The reads of a key.</summary>
    public int Reads(string key) => _reads.TryGetValue(key, out var reads) ? reads : 0;

    public Task<PublicVerificationEntry?> FindByCodeAsync(string code, CancellationToken cancellationToken)
    {
        PublicVerifications.IsCode(code).ShouldBeTrue("the endpoint looks up the printed form of a code only");
        Read(code);
        return Task.FromResult(_byCode.GetValueOrDefault(code));
    }

    public Task<PublicVerificationEntry?> FindByFolioAsync(Guid folio, CancellationToken cancellationToken)
    {
        Read(folio.ToString());
        return Task.FromResult(_byCode.Values.SingleOrDefault(entry => entry.Folio == folio));
    }

    public Task<PublicVerificationEntry?> FindByManifestAsync(ReadOnlyMemory<byte> manifestSha256, CancellationToken cancellationToken)
    {
        manifestSha256.Length.ShouldBe(32, "the endpoint looks up a SHA-256 only");
        var hex = Convert.ToHexStringLower(manifestSha256.Span);
        Read(hex);
        return Task.FromResult(_byCode.Values.SingleOrDefault(entry => Convert.ToHexStringLower(entry.ManifestSha256.Span) == hex));
    }

    private void Read(string key) => _reads.AddOrUpdate(key, 1, static (_, reads) => reads + 1);
}
