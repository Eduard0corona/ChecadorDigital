extern alias Api;

using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OpenIddict.Validation;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The API with the access tokens of Jornada.Identity (BLK-F0-006 part 3a; 05 §8.1–§8.3; TST-053): local validation with the keys of the provider, the
/// one tenant of each request taken from the token only, and the session of the person. A real identity host issues the tokens; real SQL.
/// </summary>
public sealed class ApiSessionTests(SqlServerFixture sql)
{
    private static readonly Guid TenantA = TestDatabase.TenantA.Value;
    private static readonly Guid TenantB = Guid.Parse("0193c1c4-0000-7000-8000-00000000000b");
    private static readonly Guid TenantC = Guid.Parse("0193c1c4-0000-7000-8000-00000000000c");

    [Fact]
    public async Task A_bearer_token_of_the_provider_opens_the_session_of_its_person_in_its_one_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user);

        using var client = api.CreateClient(tokens.AccessToken);
        using var response = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var session = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
        ((string?)session["userId"]).ShouldBe(user.ToString());
        ((string?)session["tenantId"]).ShouldBe(TenantA.ToString());
        session["methods"]!.AsArray().Select(static method => (string?)method).ShouldBe(["pwd", "otp", "mfa"], ignoreOrder: true);
        var authenticatedAt = DateTimeOffset.Parse((string)session["authenticatedAt"]!, System.Globalization.CultureInfo.InvariantCulture);
        var authTime = IdentityServer.Read(tokens.AccessToken!).GetClaim("auth_time").Value;
        authenticatedAt.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture).ShouldBe(authTime, "the time of the token, not of the request");
        ((string)session["authenticatedAt"]!).ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$", "07 §1: RFC 3339 UTC with milliseconds");
        DateTimeOffset.Parse((string)session["reauthValidUntil"]!, System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBe(authenticatedAt.AddMinutes(10), "05 §8.3: recent for 10 minutes");
        session["roles"]!.AsArray().ShouldBeEmpty();
        session["permissions"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_valid_access_token_for_this_api_the_answer_is_401_Unauthenticated()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user);
        using var otherBrowser = identity.CreateBrowser();
        var withoutApi = await IdentityServer.SignInAndGetTokensAsync(
            otherBrowser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["scope"] = "openid offline_access" });
        var parts = tokens.AccessToken!.Split('.');
        var tampered = parts[0] + "." + parts[1] + "." + (parts[2][0] == 'A' ? 'B' : 'A') + parts[2][1..];

        foreach (var (name, token) in new[]
        {
            ("no token", (string?)null),
            ("a token that is not one", "no-es-un-token"),
            ("a signature that is not the provider's", tampered),
            ("the identity token, not issued for this API", tokens.IdentityToken),
            ("an access token without the audience of this API (no api scope)", withoutApi.AccessToken),
            ("the refresh token", tokens.RefreshToken),
        })
        {
            using var client = api.CreateClient(token);
            using var response = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, name);
            var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
            ((string?)problem["code"]).ShouldBe("Unauthenticated", name);
        }
    }

    [Fact]
    public async Task An_expired_access_token_is_refused()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Configure<OpenIddictValidationOptions>(options => options.TimeProvider = clock));
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user);
        using var client = api.CreateClient(tokens.AccessToken);

        using (var fresh = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken))
        {
            fresh.StatusCode.ShouldBe(HttpStatusCode.OK, "control");
        }

        clock.Advance(TimeSpan.FromMinutes(16));
        using var expired = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
        expired.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "05 §8.2: access tokens live 15 minutes");
    }

    [Fact]
    public async Task TST_053_the_tenant_of_a_request_comes_from_the_token_only()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await identity.AddMembershipAsync(user, TenantB);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(
            browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { [JornadaOidc.TenantHintParameter] = TenantA.ToString() });
        using var client = api.CreateClient(tokens.AccessToken);

        // The route, a header, the query and the body name the other tenant of the person: none of them chooses it.
        using (var probe = await client.SendAsync(ProbeNaming(TenantB), TestContext.Current.CancellationToken))
        {
            (await probe.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe(TenantA.ToString());
        }

        // Without a token they choose nothing either: no tenant at all.
        using (var anonymous = api.CreateClient())
        using (var none = await anonymous.SendAsync(ProbeNaming(TenantB), TestContext.Current.CancellationToken))
        {
            (await none.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("none", "no token, no tenant");
        }

        using var session = await client.GetAsync("/api/v1/me/session", TestContext.Current.CancellationToken);
        ((string?)JsonNode.Parse(await session.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["tenantId"]).ShouldBe(TenantA.ToString());
    }

    // A request that names a tenant everywhere a client could: in the route, the query, a header and the body.
    private static HttpRequestMessage ProbeNaming(Guid tenant)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiServer.TenantProbePath}/tenants/{tenant}?tenantId={tenant}&tenant_id={tenant}")
        {
            Content = new StringContent($$"""{"tenantId":"{{tenant}}","tenant_id":"{{tenant}}"}""", System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Tenant-Id", tenant.ToString());
        request.Headers.Add("tenant_id", tenant.ToString());
        return request;
    }

    [Fact]
    public async Task The_tenants_of_the_person_are_its_active_memberships_and_the_current_one_is_marked()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        var other = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await identity.AddMembershipAsync(user, TenantB);
        await identity.AddMembershipAsync(user, TenantC, MembershipStatus.Suspended);
        await identity.AddMembershipAsync(other, TenantC);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(
            browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { [JornadaOidc.TenantHintParameter] = TenantB.ToString() });
        using var client = api.CreateClient(tokens.AccessToken);

        using var response = await client.GetAsync("/api/v1/me/tenants", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!.AsObject();
        page["items"]!.AsArray().Select(static item => ((string?)item!["tenantId"], (bool)item["current"]!))
            .ShouldBe([(TenantA.ToString(), false), (TenantB.ToString(), true)], "active memberships only, in a stable order, the one of the token marked");
        page["nextCursor"].ShouldBeNull("07 §1.5: the list envelope");
    }
}
