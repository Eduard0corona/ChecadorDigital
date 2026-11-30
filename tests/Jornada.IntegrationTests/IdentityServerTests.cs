extern alias Identity;

using System.Net;
using System.Text.Json;
using Identity::Jornada.Identity;
using Identity::Jornada.Identity.Oidc;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using OpenIddict.Server;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The OpenIddict server of <c>Jornada.Identity</c> (BLK-F0-006 part 1b; 05 §8.1–§8.2, ADR-008): Authorization Code + PKCE (S256) and rotating refresh
/// tokens only, a 15-minute access token with the subject and ONE tenant and no personal data, reuse of a refresh token revoking its family (SEC-026), and
/// tokens issued again only while the account and its membership are active. Real host, real SQL, the identity role only.
/// </summary>
public sealed class IdentityServerTests(SqlServerFixture sql)
{
    private static readonly Guid TenantA = TestDatabase.TenantA.Value;
    private static readonly Guid TenantB = TestDatabase.TenantB.Value;

    [Fact]
    public async Task The_discovery_document_offers_only_the_code_flow_with_pkce_s256_and_refresh_tokens()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        using var browser = server.CreateBrowser();

        var discovery = JsonSerializer.Deserialize<JsonElement>(
            await browser.GetStringAsync("/.well-known/openid-configuration", TestContext.Current.CancellationToken));

        Strings(discovery, "grant_types_supported").ShouldBe(["authorization_code", "refresh_token"], ignoreOrder: true, "no implicit, no password (10 §BLK-F0-006)");
        Strings(discovery, "response_types_supported").ShouldBe(["code"]);
        Strings(discovery, "code_challenge_methods_supported").ShouldBe(["S256"], "plain is not accepted");
        Strings(discovery, "scopes_supported").ShouldBe(["openid", "offline_access", "api"], ignoreOrder: true);
        discovery.GetProperty("token_endpoint").GetString().ShouldBe("https://localhost/connect/token");
    }

    [Fact]
    public async Task A_session_and_its_code_with_the_verifier_get_a_15_minute_access_token_with_the_subject_and_one_tenant_and_no_personal_data()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();

        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, server.Bff(), user);

        tokens.TokenType.ShouldBe("Bearer");
        tokens.ExpiresIn.ShouldNotBeNull().ShouldBeInRange(895, 900, "05 §8.2, SEC-026: 15 minutes (counted from the answer)");
        tokens.RefreshToken.ShouldNotBeNullOrEmpty("offline_access");
        var access = IdentityServer.Read(tokens.AccessToken.ShouldNotBeNull());
        access.Subject.ShouldBe(user.ToString());
        access.Claims.Where(static claim => claim.Type == JornadaOidc.TenantIdClaim).Select(static claim => claim.Value).ShouldBe([TenantA.ToString()]);
        access.Audiences.ShouldBe([JornadaOidc.ApiAudience]);
        (access.ValidTo - access.IssuedAt).ShouldBe(TimeSpan.FromMinutes(15));
        access.Claims.Select(static claim => claim.Type).ShouldNotContain(type => type == "email" || type == "name" || type == "phone_number" || type == "role",
            "no personal data and no roles in the token (05 §8.5)");
        access.Claims.Select(static claim => claim.Type).ShouldNotContain("jornada_stamp", "the stamp of the account never leaves the server");

        var identity = IdentityServer.Read(tokens.IdentityToken.ShouldNotBeNull());
        identity.Subject.ShouldBe(user.ToString());
        identity.GetClaim("tenant_id").Value.ShouldBe(TenantA.ToString());
        identity.TryGetClaim("auth_time", out _).ShouldBeTrue("05 §8.3: the reauthentication reads auth_time");
        identity.Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value).ShouldBe(["pwd", "otp", "mfa"], ignoreOrder: true);
        identity.GetClaim("nonce").Value.ShouldBe("nonce-123");
        identity.Claims.Select(static claim => claim.Type).ShouldNotContain("jornada_stamp");

        // 05 §8.3, RFC 9470: the API asks for a recent authentication from the access token itself (Bearer clients have no identity token to show).
        access.GetClaim("auth_time").Value.ShouldBe(identity.GetClaim("auth_time").Value);
        access.Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value)
            .ShouldBe([.. identity.Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value)], ignoreOrder: true);
        access.Claims.Where(static claim => claim.Type == "amr").ShouldNotBeEmpty();
    }

    [Fact]
    public async Task An_authorization_request_without_pkce_or_with_plain_pkce_is_refused()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);

        (await IdentityServer.RefusedAuthorizationAsync(browser, IdentityServer.AuthorizeUrl(server.Bff() with { CodeVerifier = string.Empty })))
            .ShouldContain("error:invalid_request");
        (await IdentityServer.RefusedAuthorizationAsync(
            browser, IdentityServer.AuthorizeUrl(server.Bff(), new Dictionary<string, string?> { ["code_challenge_method"] = "plain" })))
            .ShouldContain("error:invalid_request");

        var control = await IdentityServer.AuthorizeAsync(browser, server.Bff());
        control.ShouldContainKey("code", "control: the same session with S256 gets a code");
    }

    [Fact]
    public async Task A_code_is_not_exchanged_without_its_verifier_nor_twice()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);
        var client = server.Bff();

        var callback = await IdentityServer.AuthorizeAsync(browser, client);
        var wrongVerifier = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"], verifier: new string('x', 43));
        wrongVerifier.Error.ShouldBe("invalid_grant");

        var another = await IdentityServer.AuthorizeAsync(browser, client);
        (await IdentityServer.ExchangeCodeAsync(browser, client, another["code"])).Error.ShouldBeNull();
        (await IdentityServer.ExchangeCodeAsync(browser, client, another["code"])).Error.ShouldBe("invalid_grant", "an authorization code is good for one use");
    }

    [Fact]
    public async Task The_bff_must_authenticate_with_its_secret()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);
        var callback = await IdentityServer.AuthorizeAsync(browser, server.Bff());

        var response = await IdentityServer.ExchangeCodeAsync(browser, server.Bff() with { Secret = "not-the-secret" }, callback["code"]);

        response.Error.ShouldBe("invalid_client");
        response.AccessToken.ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_session_the_authorization_endpoint_sends_the_person_to_sign_in_and_prompt_none_gets_login_required()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        using var browser = server.CreateBrowser();

        using var response = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var location = response.Headers.Location.ShouldNotBeNull();
        location.AbsolutePath.ShouldBe(SessionPaths.Login);
        Uri.UnescapeDataString(location.Query).ShouldContain("ReturnUrl=/connect/authorize?");

        var silent = await IdentityServer.AuthorizeAsync(browser, server.Bff(), new Dictionary<string, string?> { ["prompt"] = "none" });
        silent["error"].ShouldBe("login_required");
    }

    [Fact]
    public async Task Prompt_login_and_max_age_ask_for_a_fresh_sign_in_and_come_back_without_them()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);

        foreach (var fresh in new[] { new Dictionary<string, string?> { ["prompt"] = "login" }, new Dictionary<string, string?> { ["max_age"] = "0" } })
        {
            using var response = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff(), fresh), TestContext.Current.CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            var location = response.Headers.Location.ShouldNotBeNull();
            location.AbsolutePath.ShouldBe(SessionPaths.Login, "even with a session");
            var returnUrl = Uri.UnescapeDataString(location.Query);
            returnUrl.ShouldNotContain("prompt=login");
            returnUrl.ShouldNotContain("max_age");
            returnUrl.ShouldContain("code_challenge=", Case.Sensitive, "the rest of the request is kept");
        }
    }

    [Fact]
    public async Task The_periodic_check_of_the_security_stamp_keeps_the_time_and_methods_of_the_sign_in()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<TimeProvider>(clock));
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        var signedInAt = clock.GetUtcNow().ToUnixTimeSeconds();
        await IdentityServer.SignInAsync(browser, user);

        clock.Advance(IdentityServerSetup.SecurityStampValidationInterval + TimeSpan.FromMinutes(1));
        var client = server.Bff();
        var callback = await IdentityServer.AuthorizeAsync(browser, client);
        callback.ShouldContainKey("code", "the session is still alive: the stamp did not change");
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"]);

        var identity = IdentityServer.Read(tokens.IdentityToken.ShouldNotBeNull());
        long.Parse(identity.GetClaim("auth_time").Value, System.Globalization.CultureInfo.InvariantCulture)
            .ShouldBe(signedInAt, "the time of the sign-in, not the time the stamp was checked");
        identity.Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value).ShouldBe(["pwd", "otp", "mfa"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_changed_security_stamp_closes_the_session_within_the_check_interval()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<TimeProvider>(clock));
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);

        await server.UpdateSecurityStampAsync(user);
        clock.Advance(IdentityServerSetup.SecurityStampValidationInterval + TimeSpan.FromMinutes(1));

        using var response = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken);
        response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "a new password or second factor closes the other sessions");
    }

    [Fact]
    [Trait("TST", "TST-053")]
    public async Task TST_053_a_member_of_two_tenants_chooses_one_and_each_token_carries_only_the_tenant_it_asked_for()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        await server.AddMembershipAsync(user, TenantB);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);

        using (var response = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            var location = response.Headers.Location.ShouldNotBeNull();
            location.OriginalString.ShouldStartWith(SessionPaths.SelectTenant + "?ReturnUrl=", Case.Sensitive, "several memberships and no hint: the person chooses");
        }

        foreach (var tenant in new[] { TenantB, TenantA })
        {
            var client = server.Bff();
            var callback = await IdentityServer.AuthorizeAsync(browser, client, new Dictionary<string, string?> { [JornadaOidc.TenantHintParameter] = tenant.ToString() });
            var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"]);
            var access = IdentityServer.Read(tokens.AccessToken.ShouldNotBeNull());
            access.Claims.Where(static claim => claim.Type == JornadaOidc.TenantIdClaim).Select(static claim => claim.Value)
                .ShouldBe([tenant.ToString()], "changing tenant takes a new token with only that tenant (05 §8.1)");

            var refreshed = IdentityServer.Read((await IdentityServer.RefreshAsync(browser, client, tokens.RefreshToken!)).AccessToken.ShouldNotBeNull());
            refreshed.GetClaim(JornadaOidc.TenantIdClaim).Value.ShouldBe(tenant.ToString(), "a refresh keeps the tenant of the token");
        }
    }

    [Fact]
    public async Task A_tenant_hint_outside_the_active_memberships_is_refused_instead_of_replaced()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        await server.AddMembershipAsync(user, TenantB, MembershipStatus.Suspended);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);

        foreach (var hint in new[] { TenantB.ToString(), Guid.NewGuid().ToString(), "not-a-tenant" })
        {
            var callback = await IdentityServer.AuthorizeAsync(browser, server.Bff(), new Dictionary<string, string?> { [JornadaOidc.TenantHintParameter] = hint });
            callback.ShouldNotContainKey("code", hint);
            callback["error"].ShouldBe("access_denied", hint);
        }

        var control = await IdentityServer.AuthorizeAsync(browser, server.Bff());
        control.ShouldContainKey("code", "control: without a hint, the only active membership");
    }

    [Fact]
    public async Task A_person_without_an_active_membership_or_with_a_disabled_account_gets_no_code()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var withoutMembership = await server.CreateUserAsync();
        await server.AddMembershipAsync(withoutMembership, TenantA, MembershipStatus.Revoked);
        var disabled = await server.CreateUserAsync(UserStatus.Disabled);
        await server.AddMembershipAsync(disabled, TenantA);

        foreach (var user in new[] { withoutMembership, disabled })
        {
            using var browser = server.CreateBrowser();
            await IdentityServer.SignInAsync(browser, user);
            var callback = await IdentityServer.AuthorizeAsync(browser, server.Bff());
            callback.ShouldNotContainKey("code");
            callback["error"].ShouldBe("access_denied");
        }
    }

    [Fact]
    public async Task SEC_026_a_refresh_token_rotates_and_its_reuse_revokes_the_whole_family_and_raises_the_alert_without_touching_other_sessions()
    {
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddLogging(logging => logging.AddFakeLogging()));
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        var client = server.Bff();
        var first = await IdentityServer.SignInAndGetTokensAsync(browser, client, user);
        using var otherDevice = server.CreateBrowser();
        var otherSession = await IdentityServer.SignInAndGetTokensAsync(otherDevice, server.Bff(), user);

        var second = await IdentityServer.RefreshAsync(browser, client, first.RefreshToken!);
        second.Error.ShouldBeNull(second.ErrorDescription);
        second.RefreshToken.ShouldNotBe(first.RefreshToken, "rotation: every refresh issues a new refresh token");

        var replay = await IdentityServer.RefreshAsync(browser, client, first.RefreshToken!);
        replay.Error.ShouldBe("invalid_grant", "a redeemed refresh token is refused");
        replay.AccessToken.ShouldBeNull();

        var afterReplay = await IdentityServer.RefreshAsync(browser, client, second.RefreshToken!);
        afterReplay.Error.ShouldBe("invalid_grant", "SEC-026: the reuse revoked the whole family, the newest refresh token included");

        var alert = server.Factory.Services.GetFakeLogCollector().GetSnapshot().Where(static record => record.Id.Id == 4201).ShouldHaveSingleItem();
        alert.Level.ShouldBe(LogLevel.Critical);
        alert.Message.ShouldNotContain(user.ToString(), Case.Insensitive, "the alert does not identify the person");

        var other = await IdentityServer.RefreshAsync(otherDevice, server.Bff(), otherSession.RefreshToken!);
        other.Error.ShouldBeNull("the family of another sign-in is not revoked");
    }

    [Fact]
    public async Task SEC_026_a_new_password_or_second_factor_stops_every_refresh_token_issued_before()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        var client = server.Bff();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, client, user);
        var rotated = await IdentityServer.RefreshAsync(browser, client, tokens.RefreshToken!);
        rotated.Error.ShouldBeNull("control: the family works while the stamp is the one of the sign-in");

        await server.UpdateSecurityStampAsync(user);

        (await IdentityServer.RefreshAsync(browser, client, rotated.RefreshToken!)).Error
            .ShouldBe("invalid_grant", "a stolen refresh token stops when the person changes the password or the second factor");
    }

    [Fact]
    public async Task A_refresh_token_stops_working_once_the_membership_is_revoked_or_the_account_disabled()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var revoked = await server.CreateUserAsync();
        await server.AddMembershipAsync(revoked, TenantA);
        var disabled = await server.CreateUserAsync();
        await server.AddMembershipAsync(disabled, TenantA);
        using var browser = server.CreateBrowser();
        var revokedTokens = await IdentityServer.SignInAndGetTokensAsync(browser, server.Bff(), revoked);
        using var otherBrowser = server.CreateBrowser();
        var disabledTokens = await IdentityServer.SignInAndGetTokensAsync(otherBrowser, server.Bff(), disabled);

        await server.SetMembershipStatusAsync(revoked, TenantA, MembershipStatus.Revoked);
        await server.SetUserStatusAsync(disabled, UserStatus.Disabled);

        (await IdentityServer.RefreshAsync(browser, server.Bff(), revokedTokens.RefreshToken!)).Error.ShouldBe("invalid_grant");
        (await IdentityServer.RefreshAsync(otherBrowser, server.Bff(), disabledTokens.RefreshToken!)).Error.ShouldBe("invalid_grant");
    }

    [Fact]
    public async Task The_mobile_app_is_a_public_client_with_pkce_and_refresh_tokens()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();

        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user);
        IdentityServer.Read(tokens.AccessToken!).GetClaim(JornadaOidc.TenantIdClaim).Value.ShouldBe(TenantA.ToString());
        (await IdentityServer.RefreshAsync(browser, IdentityServer.Mobile(), tokens.RefreshToken!)).Error.ShouldBeNull();

        (await IdentityServer.RefusedAuthorizationAsync(browser, IdentityServer.AuthorizeUrl(IdentityServer.Mobile() with { RedirectUri = IdentityServer.BffRedirectUri })))
            .ShouldContain("error:invalid_request", Case.Sensitive, "a redirect URI of another client is never followed");
    }

    [Fact]
    public async Task The_end_session_endpoint_closes_the_session_after_a_confirmation_and_returns_to_the_registered_uri_only()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);
        var request = "/connect/logout?client_id=jornada-bff&post_logout_redirect_uri=" + Uri.EscapeDataString(IdentityServer.BffPostLogoutRedirectUri.ToString());

        // A link (GET without id_token_hint) asks first: the Lax session cookie travels with a cross-site navigation.
        string confirmation;
        using (var link = await browser.GetAsync(request, TestContext.Current.CancellationToken))
        {
            link.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            confirmation = link.Headers.Location.ShouldNotBeNull().OriginalString;
            confirmation.ShouldStartWith(SessionPaths.Logout + "?", Case.Sensitive);
        }

        (await IdentityServer.AuthorizeAsync(browser, server.Bff())).ShouldContainKey("code", "the link alone closes nothing");

        var (status, page, _) = await IdentityServer.GetPageAsync(browser, confirmation);
        status.ShouldBe(HttpStatusCode.OK);
        var fields = HiddenFields(page);
        fields["post_logout_redirect_uri"].ShouldBe(IdentityServer.BffPostLogoutRedirectUri.ToString());

        using (var foreign = await PostFormAsync(browser, "/connect/logout", new Dictionary<string, string>(fields) { ["post_logout_redirect_uri"] = "https://evil.test/" }))
        {
            foreign.Headers.Location?.Host.ShouldNotBe("evil.test", "an unregistered post-logout URI is never followed");
        }

        using (var confirmed = await PostFormAsync(browser, "/connect/logout", fields))
        {
            confirmed.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            confirmed.Headers.Location.ShouldNotBeNull().GetLeftPart(UriPartial.Path).ShouldBe(IdentityServer.BffPostLogoutRedirectUri.ToString());
        }

        using var after = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken);
        after.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "the session is closed");
    }

    [Fact]
    public async Task A_link_with_an_id_token_hint_closes_the_session_without_asking_only_when_the_hint_names_its_account()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var person = await server.CreateUserAsync();
        var other = await server.CreateUserAsync();
        await server.AddMembershipAsync(person, TenantA);
        await server.AddMembershipAsync(other, TenantA);
        using var otherBrowser = server.CreateBrowser();
        var foreignHint = (await IdentityServer.SignInAndGetTokensAsync(otherBrowser, server.Bff(), other)).IdentityToken.ShouldNotBeNull();
        using var browser = server.CreateBrowser();
        var ownHint = (await IdentityServer.SignInAndGetTokensAsync(browser, server.Bff(), person)).IdentityToken.ShouldNotBeNull();

        // OpenIddict accepts any id_token it issued: the one of another account, planted in a link, proves nothing about who holds this browser.
        using (var planted = await browser.GetAsync(LogoutUrl(foreignHint), TestContext.Current.CancellationToken))
        {
            planted.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            planted.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.Logout + "?", Case.Sensitive, "the person confirms first");
        }

        (await IdentityServer.AuthorizeAsync(browser, server.Bff())).ShouldContainKey("code", "the planted link closes nothing");

        using (var own = await browser.GetAsync(LogoutUrl(ownHint), TestContext.Current.CancellationToken))
        {
            own.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            own.Headers.Location.ShouldNotBeNull().GetLeftPart(UriPartial.Path).ShouldBe(IdentityServer.BffPostLogoutRedirectUri.ToString(), "the client that signed this account in");
        }

        using (var after = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken))
        {
            after.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "the session is closed");
        }

        // Without a session (it ended before the one of the client) there is nothing to close: straight back to the client.
        using var again = await browser.GetAsync(LogoutUrl(foreignHint), TestContext.Current.CancellationToken);
        again.Headers.Location.ShouldNotBeNull().GetLeftPart(UriPartial.Path).ShouldBe(IdentityServer.BffPostLogoutRedirectUri.ToString());
        (await IdentityServer.AuthorizeAsync(otherBrowser, server.Bff())).ShouldContainKey("code", "the session of the other account, in its own browser, is untouched");
    }

    private static string LogoutUrl(string idTokenHint) => QueryHelpers.AddQueryString("/connect/logout", new Dictionary<string, string?>
    {
        ["client_id"] = JornadaOidc.BffClientId,
        ["post_logout_redirect_uri"] = IdentityServer.BffPostLogoutRedirectUri.ToString(),
        ["id_token_hint"] = idTokenHint,
    });

    private static Dictionary<string, string> HiddenFields(string page) =>
        System.Text.RegularExpressions.Regex.Matches(page, "<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\" />")
            .ToDictionary(static match => match.Groups[1].Value, static match => System.Net.WebUtility.HtmlDecode(match.Groups[2].Value));

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient browser, string url, IDictionary<string, string> fields)
    {
        using var content = new FormUrlEncodedContent(fields);
        return await browser.PostAsync(url, content, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_pruning_keeps_a_redeemed_refresh_token_while_it_could_be_replayed_and_removes_it_after()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<TimeProvider>(clock));
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        var client = server.Bff();
        var first = await IdentityServer.SignInAndGetTokensAsync(browser, client, user);
        (await IdentityServer.RefreshAsync(browser, client, first.RefreshToken!)).Error.ShouldBeNull();
        var pruning = server.Factory.Services.GetServices<IHostedService>().OfType<OidcTokenPruning>().Single();

        // Its hourly timer runs on the same clock: stopped, so the only prunes are the calls of the test (two prunes at once deadlock each other in SQL).
        await pruning.StopAsync(TestContext.Current.CancellationToken);
        var refreshTokenLifetime = server.Factory.Services.GetRequiredService<IOptions<OpenIddictServerOptions>>().Value.RefreshTokenLifetime.ShouldNotBeNull();
        OidcTokenPruning.MinimumAge.ShouldBeGreaterThanOrEqualTo(refreshTokenLifetime, "a redeemed refresh token stays as long as it could be replayed");

        // Just before the window ends.
        clock.Advance(OidcTokenPruning.MinimumAge - TimeSpan.FromHours(1));
        (await pruning.PruneOnceAsync(TestContext.Current.CancellationToken)).Tokens.ShouldBe(0, "the redeemed refresh token is not old enough yet");
        (await IdentityServer.RefreshAsync(browser, client, first.RefreshToken!)).Error.ShouldBe("invalid_grant", "the redeemed token is still known");
        (await CountAsync(server, "[identity].OpenIddictTokens WHERE Status = N'revoked'")).ShouldBeGreaterThan(0, "so its reuse revoked the family");

        // Past the window.
        clock.Advance(TimeSpan.FromDays(1));
        (await pruning.PruneOnceAsync(TestContext.Current.CancellationToken)).Tokens.ShouldBeGreaterThan(0);
        (await CountAsync(server, "[identity].OpenIddictTokens")).ShouldBe(0, "the redeemed and revoked tokens are old enough");
        (await CountAsync(server, "[identity].OpenIddictAuthorizations")).ShouldBe(0, "and so is their revoked authorization");
    }

    private static async Task<int> CountAsync(IdentityServer server, string from)
    {
        await using var connection = await server.Database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM " + from + ";";
        return (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static List<string> Strings(JsonElement document, string property) =>
        [.. document.GetProperty(property).EnumerateArray().Select(static value => value.GetString()!)];
}
