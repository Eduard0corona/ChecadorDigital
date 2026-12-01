extern alias Api;

using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The BFF of the web in Jornada.Api (05 §8.2, 07 §2–§3; BLK-F0-006 part 3b): the sign-in as a confidential OIDC client with Code + PKCE, the session in the
/// cookie <c>__Host-jornada</c> only (30 minutes idle, 12 hours at most), <c>X-CSRF</c> on the requests that change something, the sign-out that revokes
/// the refresh token, the switch of tenant, and the revalidation of the session with Jornada.Identity. Two real hosts, real SQL.
/// </summary>
public sealed class BffTests(SqlServerFixture sql)
{
    private static readonly Guid TenantA = TestDatabase.TenantA.Value;
    private static readonly Guid TenantB = Guid.Parse("0193c1c4-0000-7000-8000-00000000000b");

    [Fact]
    public async Task The_web_signs_in_with_code_and_pkce_and_the_session_lives_only_in_a_strict_host_cookie()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();
        await IdentityServer.SignInAsync(idp, user);

        using var challenge = await web.GetAsync("/api/v1/bff/login?returnUrl=/app", TestContext.Current.CancellationToken);
        challenge.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var authorize = challenge.Headers.Location.ShouldNotBeNull();
        var query = QueryHelpers.ParseQuery(authorize.Query);
        authorize.GetLeftPart(UriPartial.Path).ShouldBe("https://localhost/connect/authorize");
        ((string?)query["client_id"]).ShouldBe(JornadaOidc.BffClientId);
        ((string?)query["response_type"]).ShouldBe("code");
        ((string?)query["code_challenge_method"]).ShouldBe("S256", "05 §8.2: Code + PKCE");
        ((string?)query["scope"]).ShouldNotBeNull().Split(' ').ShouldBe(["openid", "offline_access", "api"], ignoreOrder: true);

        using var callback = await FollowAsync(web, idp, authorize);
        callback.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        callback.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/app");
        var cookie = callback.Headers.GetValues("Set-Cookie").First(static header => header.StartsWith("__Host-jornada", StringComparison.Ordinal)).ToLowerInvariant();
        var attributes = cookie.Split(';').Skip(1).Select(static attribute => attribute.Trim()).ToList();
        attributes.ShouldContain("httponly");
        attributes.ShouldContain("secure");
        attributes.ShouldContain("samesite=strict");
        attributes.ShouldContain("path=/", "a __Host- cookie has exactly Path=/ (a browser refuses it with any other path)");
        attributes.ShouldNotContain(static attribute => attribute.StartsWith("domain=", StringComparison.Ordinal), "a __Host- cookie has no Domain");

        using var session = await web.GetAsync("/api/v1/bff/session", TestContext.Current.CancellationToken);
        session.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await session.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var json = JsonNode.Parse(body)!.AsObject();
        ((string?)json["userId"]).ShouldBe(user.ToString());
        ((string?)json["tenantId"]).ShouldBe(TenantA.ToString());
        json["methods"]!.AsArray().Select(static method => (string?)method).ShouldBe(["pwd", "otp", "mfa"], ignoreOrder: true);
        json["reauthValidUntil"].ShouldNotBeNull();
        body.ShouldNotContain("token", Case.Insensitive, "the SPA never sees a token");

        // The endpoints of the person take the cookie too; those of the web session never take a Bearer token.
        using (var me = await web.GetAsync("/api/v1/me/tenants", TestContext.Current.CancellationToken))
        {
            me.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var mobileBrowser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(mobileBrowser, IdentityServer.Mobile(), user);
        using var bearer = api.CreateClient(tokens.AccessToken);
        using var bearerOnWeb = await bearer.GetAsync("/api/v1/bff/session", TestContext.Current.CancellationToken);
        bearerOnWeb.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "the web session is the cookie only");
    }

    [Fact]
    public async Task The_sign_out_needs_x_csrf_revokes_the_refresh_token_and_ends_the_cookie()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();
        await SignInOnTheWebAsync(web, idp, user, "/api/v1/bff/login");
        (await ValidRefreshTokensAsync(identity, user)).ShouldBe(1, "control: the session holds one refresh token");

        using (var forged = await web.PostAsync("/api/v1/bff/logout", content: null, TestContext.Current.CancellationToken))
        {
            forged.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "07 §2: no X-CSRF, 400");
            ((string?)JsonNode.Parse(await forged.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["code"]).ShouldBe("ValidationFailed");
        }

        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.OK, "the refused sign-out closed nothing");

        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bff/logout");
        logout.Headers.Add("X-CSRF", "1");
        using var signedOut = await web.SendAsync(logout, TestContext.Current.CancellationToken);
        signedOut.StatusCode.ShouldBe(HttpStatusCode.OK);
        var endSession = new Uri((string)JsonNode.Parse(await signedOut.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["endSessionUrl"]!);
        endSession.GetLeftPart(UriPartial.Path).ShouldBe("https://localhost/connect/logout");
        var endQuery = QueryHelpers.ParseQuery(endSession.Query);
        ((string?)endQuery["post_logout_redirect_uri"]).ShouldBe(IdentityServer.BffPostLogoutRedirectUri.ToString());
        endQuery.ContainsKey("id_token_hint").ShouldBeFalse("the SPA never sees a token");

        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.Unauthorized, "the cookie is gone");
        (await ValidRefreshTokensAsync(identity, user)).ShouldBe(0, "SEC-026: the sign-out revokes the refresh token");
    }

    [Theory]
    [InlineData("https://evil.test/")]
    [InlineData("//evil.test/")]
    [InlineData("/\\evil.test/")]
    [InlineData("/\t/evil.test/")]
    [InlineData("/\r/evil.test/")]
    [InlineData("/\n/evil.test/")]
    public async Task A_return_url_outside_the_site_is_never_followed(string returnUrl)
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();

        using var callback = await SignInOnTheWebAsync(web, idp, user, "/api/v1/bff/login?returnUrl=" + Uri.EscapeDataString(returnUrl));

        callback.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/");
    }

    [Fact]
    public async Task TST_053_switching_tenant_is_a_new_sign_in_with_its_tenant_hint()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await identity.AddMembershipAsync(user, TenantB);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();
        await SignInOnTheWebAsync(web, idp, user, "/api/v1/bff/login?tenantHint=" + TenantA);
        (await SessionTenantAsync(web)).ShouldBe(TenantA.ToString());

        using (var forged = await web.PostAsync("/api/v1/bff/switch-tenant", Json(new { tenantId = TenantB }), TestContext.Current.CancellationToken))
        {
            forged.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "07 §2: no X-CSRF, 400");
        }

        using (var stranger = await SendWithCsrfAsync(web, "/api/v1/bff/switch-tenant", new { tenantId = Guid.CreateVersion7() }))
        {
            stranger.StatusCode.ShouldBe(HttpStatusCode.NotFound, "a tenant of no membership is not visible");
        }

        using var switched = await SendWithCsrfAsync(web, "/api/v1/bff/switch-tenant", new { tenantId = TenantB, returnUrl = "/tablero" });
        switched.StatusCode.ShouldBe(HttpStatusCode.OK);
        var login = (string)JsonNode.Parse(await switched.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["loginUrl"]!;

        using var callback = await SignInOnTheWebAsync(web, idp, user, login);
        callback.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/tablero");
        (await SessionTenantAsync(web)).ShouldBe(TenantB.ToString(), "one tenant per session: the new sign-in carries the other one");
        (await ValidRefreshTokensAsync(identity, user)).ShouldBe(1, "SEC-026: the switch revoked the refresh token of the session in tenant A");
    }

    [Fact]
    public async Task With_the_cookie_x_csrf_is_required_even_next_to_an_authorization_header_and_the_web_session_takes_the_cookie_alone()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();
        await SignInOnTheWebAsync(web, idp, user, "/api/v1/bff/login");

        using (var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bff/logout"))
        {
            logout.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "cualquier-cosa");
            using var refused = await web.SendAsync(logout, TestContext.Current.CancellationToken);
            refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest, "07 §2: the cookie travels, so X-CSRF is required whatever else comes");
        }

        using (var session = new HttpRequestMessage(HttpMethod.Get, "/api/v1/bff/session"))
        {
            session.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "cualquier-cosa");
            using var mixed = await web.SendAsync(session, TestContext.Current.CancellationToken);
            mixed.StatusCode.ShouldBe(HttpStatusCode.Forbidden, "the web session takes the cookie alone, so the tenant is resolved from the same principal");
        }

        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.OK, "nothing was closed");
    }

    [Fact]
    public async Task When_the_provider_does_not_answer_the_sign_out_still_ends_the_cookie_and_says_the_refresh_was_not_revoked()
    {
        var provider = new ProviderOutage();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => provider.Use(services, identity));
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();
        await SignInOnTheWebAsync(web, idp, user, "/api/v1/bff/login");

        provider.Mode = ProviderOutage.Failure.Timeout;
        using var logout = new HttpRequestMessage(HttpMethod.Post, "/api/v1/bff/logout");
        logout.Headers.Add("X-CSRF", "1");
        using var signedOut = await web.SendAsync(logout, TestContext.Current.CancellationToken);

        signedOut.StatusCode.ShouldBe(HttpStatusCode.OK, "never a 500 that keeps the cookie");
        ((bool)JsonNode.Parse(await signedOut.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["refreshRevoked"]!).ShouldBeFalse();
        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.Unauthorized, "the cookie is gone anyway");
        (await ValidRefreshTokensAsync(identity, user)).ShouldBe(1, "control: the provider did not revoke it, and the answer said so");
    }

    [Theory]
    [InlineData(ProviderOutage.Failure.Timeout)]
    [InlineData(ProviderOutage.Failure.NotJson)]
    [InlineData(ProviderOutage.Failure.Unreachable)]
    public async Task A_session_that_the_provider_cannot_confirm_ends_with_401_never_a_500(ProviderOutage.Failure failure)
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        var provider = new ProviderOutage();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            provider.Use(services, identity);
        });
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();
        await SignInOnTheWebAsync(web, idp, user, "/api/v1/bff/login");

        provider.Mode = failure;
        clock.Advance(TimeSpan.FromMinutes(16));

        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.Unauthorized, "the SPA gets the 401 that sends it to sign in again");
    }

    [Fact]
    public async Task A_fresh_authentication_is_asked_with_max_age_0_and_a_tenant_hint_must_be_a_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var web = api.CreateBrowser();

        using (var fresh = await web.GetAsync("/api/v1/bff/login?reauthenticate=true", TestContext.Current.CancellationToken))
        {
            ((string?)QueryHelpers.ParseQuery(fresh.Headers.Location.ShouldNotBeNull().Query)["max_age"]).ShouldBe("0", "05 §8.3: the BFF asks for max_age=0");
        }

        using var invalid = await web.GetAsync("/api/v1/bff/login?tenantHint=no-es-un-tenant", TestContext.Current.CancellationToken);
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task SEC_026_the_web_session_is_confirmed_with_the_provider_every_15_minutes_and_ends_when_the_membership_is_revoked()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.AddSingleton<TimeProvider>(clock));
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        using var web = api.CreateBrowser();
        using var idp = identity.CreateBrowser();
        await SignInOnTheWebAsync(web, idp, user, "/api/v1/bff/login");

        // Two requests at once once the access token expired: one refresh at the provider, both answered (a reuse would revoke the family).
        clock.Advance(TimeSpan.FromMinutes(16));
        var together = await Task.WhenAll(SessionStatusAsync(web), SessionStatusAsync(web));
        together.ShouldAllBe(static status => status == HttpStatusCode.OK);
        (await ValidRefreshTokensAsync(identity, user)).ShouldBe(1, "one rotation, not two: the family is alive");

        clock.Advance(TimeSpan.FromMinutes(16));
        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.OK, "confirmed again");

        await using (var connection = await identity.Database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE [identity].TenantMembership SET Status = 'Revoked' WHERE UserId = '{user}';");
        }

        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.OK, "until its access token expires");
        clock.Advance(TimeSpan.FromMinutes(16));
        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.Unauthorized, "the provider refuses the refresh: the session ends");
        (await SessionStatusAsync(web)).ShouldBe(HttpStatusCode.Unauthorized, "and the cookie is gone");
    }

    [Fact]
    public async Task The_web_session_ends_after_30_minutes_without_use_and_after_12_hours_however_used()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.AddSingleton<TimeProvider>(clock));
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);

        using (var idle = api.CreateBrowser())
        using (var idp = identity.CreateBrowser())
        {
            await SignInOnTheWebAsync(idle, idp, user, "/api/v1/bff/login");
            clock.Advance(TimeSpan.FromMinutes(29));
            (await SessionStatusAsync(idle)).ShouldBe(HttpStatusCode.OK, "29 minutes: still active, and the use slides it");
            clock.Advance(TimeSpan.FromMinutes(31));
            (await SessionStatusAsync(idle)).ShouldBe(HttpStatusCode.Unauthorized, "05 §8.2: 30 minutes of inactivity");
        }

        using var busy = api.CreateBrowser();
        using var busyIdp = identity.CreateBrowser();
        await SignInOnTheWebAsync(busy, busyIdp, user, "/api/v1/bff/login");
        var elapsed = TimeSpan.Zero;
        while (elapsed + TimeSpan.FromMinutes(25) < TimeSpan.FromHours(12))
        {
            clock.Advance(TimeSpan.FromMinutes(25));
            elapsed += TimeSpan.FromMinutes(25);
            (await SessionStatusAsync(busy)).ShouldBe(HttpStatusCode.OK, "used every 25 minutes: " + elapsed);
        }

        clock.Advance(TimeSpan.FromHours(12) - elapsed);
        (await SessionStatusAsync(busy)).ShouldBe(HttpStatusCode.Unauthorized, "05 §8.2: 12 hours at most");
    }

    // The browser between the two hosts: the challenge of the BFF, the authorization at the identity host (where the person has a session) and the callback.
    private static async Task<HttpResponseMessage> SignInOnTheWebAsync(HttpClient web, HttpClient idp, Guid user, string login)
    {
        await IdentityServer.SignInAsync(idp, user);
        using var challenge = await web.GetAsync(login, TestContext.Current.CancellationToken);
        challenge.StatusCode.ShouldBe(HttpStatusCode.Redirect, await challenge.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return await FollowAsync(web, idp, challenge.Headers.Location.ShouldNotBeNull());
    }

    private static async Task<HttpResponseMessage> FollowAsync(HttpClient web, HttpClient idp, Uri authorize)
    {
        using var code = await idp.GetAsync(authorize.PathAndQuery, TestContext.Current.CancellationToken);
        code.StatusCode.ShouldBe(HttpStatusCode.Redirect, await code.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var callback = code.Headers.Location.ShouldNotBeNull();
        callback.GetLeftPart(UriPartial.Path).ShouldBe(IdentityServer.BffRedirectUri.ToString());
        var response = await web.GetAsync(callback.PathAndQuery, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return response;
    }

    private static async Task<HttpStatusCode> SessionStatusAsync(HttpClient web)
    {
        using var response = await web.GetAsync("/api/v1/bff/session", TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static async Task<string?> SessionTenantAsync(HttpClient web)
    {
        using var response = await web.GetAsync("/api/v1/bff/session", TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["tenantId"];
    }

    private static async Task<HttpResponseMessage> SendWithCsrfAsync(HttpClient web, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Json(body) };
        request.Headers.Add("X-CSRF", "1");
        return await web.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static StringContent Json(object body) =>
        new(System.Text.Json.JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    /// <summary>The backchannel of the BFF to Jornada.Identity, with failures on demand (after the sign-in, which always goes through).</summary>
    public sealed class ProviderOutage
    {
        public enum Failure
        {
            None,
            Timeout,
            NotJson,
            Unreachable,
        }

        public Failure Mode { get; set; }

        internal void Use(IServiceCollection services, IdentityServer identity) =>
            services.Configure<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>(
                Api::Jornada.Api.Auth.BffAuthentication.OidcScheme,
                options => options.BackchannelHttpHandler = new Handler(this, identity.Factory.Server.CreateHandler()));

        private sealed class Handler(ProviderOutage outage, HttpMessageHandler inner) : DelegatingHandler(inner)
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => outage.Mode switch
            {
                Failure.Timeout => throw new TaskCanceledException("The backchannel timed out (test)."),
                Failure.Unreachable => throw new HttpRequestException("The provider is unreachable (test)."),
                Failure.NotJson => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<html>proxy</html>", Encoding.UTF8, "text/html"),
                }),
                _ => base.SendAsync(request, cancellationToken),
            };
        }
    }

    private static async Task<int> ValidRefreshTokensAsync(IdentityServer identity, Guid user)
    {
        await using var connection = await identity.Database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM [identity].OpenIddictTokens WHERE Subject = @user AND Type = 'urn:ietf:params:oauth:token-type:refresh_token' AND Status = 'valid';";
        command.Parameters.AddWithValue("@user", user.ToString());
        return Convert.ToInt32(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }
}
