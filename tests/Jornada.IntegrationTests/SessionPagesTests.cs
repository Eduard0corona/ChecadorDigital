extern alias Identity;

using System.Net;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Pages;
using Identity::Jornada.Identity.Pages.Account;
using Identity::Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The pages of the session of <c>Jornada.Identity</c> (UX-130; BLK-F0-006 part 2a): sign-in with e-mail and password, the second factor of the
/// authenticator app (SEC-024), the protections of the account (SEC-027: one generic message, lockout after five failures, 429 above 20 attempts per
/// minute and IP), breached passwords (SEC-023) and the choice of tenant (TST-053). Real host, real SQL, the identity role only.
/// </summary>
public sealed class SessionPagesTests(SqlServerFixture sql)
{
    private const string Password = "Correcaminos-del-2026";
    private static readonly Guid TenantA = TestDatabase.TenantA.Value;
    private static readonly Guid TenantB = TestDatabase.TenantB.Value;

    [Fact]
    public async Task UX_130_the_sign_in_page_is_spanish_labelled_ready_for_password_managers_and_never_framed()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        using var browser = server.CreateBrowser();

        using var response = await browser.GetAsync(SessionPaths.Login, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        body.ShouldContain("<html lang=\"es-MX\">");
        body.ShouldContain("<label for=\"Input_Email\">Correo electrónico</label>");
        body.ShouldContain("<label for=\"Input_Password\">Contraseña</label>");
        body.ShouldContain("autocomplete=\"username\"");
        body.ShouldContain("autocomplete=\"current-password\"");
        body.ShouldContain("name=\"__RequestVerificationToken\"", Case.Sensitive, "antiforgery on the form");
        body.ShouldNotContain("captcha", Case.Insensitive, "WCAG 3.3.8: no cognitive test");
        response.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("frame-ancestors 'none'");
        response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"], "the authorization request never leaks in a Referer");
    }

    [Fact]
    public async Task SEC_031_Outside_development_the_pages_and_the_protocol_endpoints_carry_hsts_with_preload()
    {
        await using var server = await IdentityServer.StartAsync(sql, configuration: IdentityServer.OutsideDevelopmentSettings(), environment: "Production");
        using var browser = server.CreateBrowser(new Uri("https://id.jornada.test"));

        using var login = await browser.GetAsync(SessionPaths.Login, TestContext.Current.CancellationToken);
        using var discovery = await browser.GetAsync("/.well-known/openid-configuration", TestContext.Current.CancellationToken);

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        discovery.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (var response in new[] { login, discovery })
        {
            response.Headers.GetValues("Strict-Transport-Security").ShouldBe(["max-age=31536000; includeSubDomains; preload"], response.RequestMessage?.RequestUri?.AbsolutePath);
        }
    }

    [Fact]
    public async Task SEC_031_In_development_there_is_no_hsts_so_the_certificate_of_localhost_is_never_pinned()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        using var browser = server.CreateBrowser(new Uri("https://id.jornada.test"));

        using var login = await browser.GetAsync(SessionPaths.Login, TestContext.Current.CancellationToken);

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        login.Headers.Contains("Strict-Transport-Security").ShouldBeFalse();
    }

    [Fact]
    public async Task A_right_password_opens_the_session_and_the_browser_goes_back_to_the_authorization_request()
    {
        await using var server = await IdentityServer.StartAsync(sql, IdentityServer.WithoutRequiredMfa);
        var user = await server.CreateUserAsync(email: "ana@example.test", password: Password);
        await server.AddMembershipAsync(user, TenantA);
        using var browser = server.CreateBrowser();
        var client = server.Bff();

        string loginUrl;
        using (var authorize = await browser.GetAsync(IdentityServer.AuthorizeUrl(client), TestContext.Current.CancellationToken))
        {
            loginUrl = authorize.Headers.Location.ShouldNotBeNull().PathAndQuery;
        }

        using var signIn = await IdentityServer.SubmitAsync(browser, loginUrl, Credentials("ana@example.test", Password));
        signIn.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        var back = signIn.Headers.Location.ShouldNotBeNull().OriginalString;
        back.ShouldStartWith("/connect/authorize?", Case.Sensitive);

        using var authorized = await browser.GetAsync(back, TestContext.Current.CancellationToken);
        var callback = QueryHelpers.ParseQuery(authorized.Headers.Location.ShouldNotBeNull().Query);
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"].ToString());
        IdentityServer.Read(tokens.IdentityToken.ShouldNotBeNull()).GetClaim("amr").Value.ShouldBe("pwd");
    }

    [Fact]
    public async Task SEC_027_every_failed_sign_in_gets_the_same_generic_message_and_no_session()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        await server.CreateUserAsync(email: "ana@example.test", password: Password);
        var disabled = await server.CreateUserAsync(UserStatus.Disabled, email: "beto@example.test", password: Password);
        await server.AddMembershipAsync(disabled, TenantA);

        foreach (var (email, password) in new[] { ("ana@example.test", "otra-contraseña-mala"), ("nadie@example.test", Password), ("beto@example.test", Password) })
        {
            using var browser = server.CreateBrowser();
            using var response = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials(email, password));
            response.StatusCode.ShouldBe(HttpStatusCode.OK, email);
            System.Net.WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .ShouldContain(LoginModel.FailedMessage, Case.Sensitive, "one message: it never says whether the account exists (" + email + ")");
            response.Headers.TryGetValues("Set-Cookie", out var cookies);
            (cookies ?? []).ShouldNotContain(cookie => cookie.StartsWith("__Host-jornada-id=", StringComparison.Ordinal), "no session for " + email);
        }
    }

    [Fact]
    public async Task SEC_027_after_five_failures_the_account_is_locked_and_even_the_right_password_is_refused()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "ana@example.test", password: Password);
        using var browser = server.CreateBrowser();

        for (var attempt = 0; attempt < SessionPagesSetup.FailedAttemptsBeforeLockout; attempt++)
        {
            using var failed = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("ana@example.test", "contraseña-equivocada"));
            failed.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var right = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("ana@example.test", Password));
        right.StatusCode.ShouldBe(HttpStatusCode.OK, "locked: the same generic message, no redirect");
        System.Net.WebUtility.HtmlDecode(await right.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginModel.FailedMessage);
        (await server.LockoutEndAsync(user)).ShouldNotBeNull().ShouldBeGreaterThan(TimeProvider.System.GetUtcNow().AddMinutes(4));
    }

    [Fact]
    public async Task SEC_024_an_account_with_a_second_factor_gets_its_session_only_after_the_code_and_the_token_says_mfa()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, TenantA);
        var key = await server.EnableAuthenticatorAsync(user);
        using var browser = server.CreateBrowser();
        var client = server.Bff();
        var returnUrl = IdentityServer.AuthorizeUrl(client);

        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login + "?ReturnUrl=" + Uri.EscapeDataString(returnUrl), Credentials("rh@example.test", Password));
        var secondStep = signIn.Headers.Location.ShouldNotBeNull().OriginalString;
        secondStep.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive);
        using (var pending = await browser.GetAsync(returnUrl, TestContext.Current.CancellationToken))
        {
            pending.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "the password alone opens no session");
        }

        using var verified = await IdentityServer.SubmitAsync(browser, secondStep, new Dictionary<string, string> { ["Input.Code"] = IdentityServer.Totp(key) });
        verified.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        verified.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(returnUrl);

        var callback = await IdentityServer.AuthorizeAsync(browser, client);
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"]);
        IdentityServer.Read(tokens.IdentityToken.ShouldNotBeNull()).Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value)
            .ShouldBe(["pwd", "otp", "mfa"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_code_already_used_is_refused_while_it_is_still_valid()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        var key = await server.EnableAuthenticatorAsync(user);
        var code = IdentityServer.Totp(key);

        foreach (var expected in new[] { HttpStatusCode.Redirect, HttpStatusCode.OK })
        {
            using var browser = server.CreateBrowser();
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
            using var verified = await IdentityServer.SubmitAsync(
                browser, signIn.Headers.Location.ShouldNotBeNull().OriginalString, new Dictionary<string, string> { ["Input.Code"] = code });
            verified.StatusCode.ShouldBe(expected, expected == HttpStatusCode.OK ? "an observed code cannot be replayed" : "control: the first use");
        }
    }

    [Fact]
    public async Task An_older_code_is_still_refused_after_a_newer_one_was_used()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        var key = await server.EnableAuthenticatorAsync(user);
        var older = IdentityServer.Totp(key, stepOffset: -1);
        var newer = IdentityServer.Totp(key);

        foreach (var (code, expected) in new[] { (older, HttpStatusCode.Redirect), (newer, HttpStatusCode.Redirect), (older, HttpStatusCode.OK) })
        {
            using var browser = server.CreateBrowser();
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
            using var verified = await IdentityServer.SubmitAsync(
                browser, signIn.Headers.Location.ShouldNotBeNull().OriginalString, new Dictionary<string, string> { ["Input.Code"] = code });
            verified.StatusCode.ShouldBe(expected, "every code accepted in the window is remembered, not just the last one");
        }
    }

    [Fact]
    public async Task SEC_027_twenty_wrong_codes_in_a_minute_get_429_and_the_account_is_locked()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        var key = await server.EnableAuthenticatorAsync(user);
        using var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
        var secondStep = signIn.Headers.Location.ShouldNotBeNull().OriginalString;
        var wrong = IdentityServer.Totp(key, stepOffset: 100);

        for (var attempt = 0; attempt < SessionPagesSetup.AttemptsPerIpAndMinute; attempt++)
        {
            using var failed = await IdentityServer.SubmitAsync(browser, secondStep, new Dictionary<string, string> { ["Input.Code"] = wrong });
            failed.StatusCode.ShouldBe(HttpStatusCode.OK, "attempt " + attempt);
        }

        using var next = await IdentityServer.SubmitAsync(browser, secondStep, new Dictionary<string, string> { ["Input.Code"] = IdentityServer.Totp(key) });
        next.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "SEC-027 CA: 20 failed codes in a minute, the next attempt gets 429");
        (await server.LockoutEndAsync(user)).ShouldNotBeNull().ShouldBeGreaterThan(TimeProvider.System.GetUtcNow(), "and the account is locked for a while");
    }

    [Fact]
    public async Task SEC_027_twenty_sign_in_attempts_in_a_minute_from_one_ip_get_429_whatever_the_spelling_of_the_path_and_not_for_other_ips()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        using var browser = server.CreateBrowser();
        browser.DefaultRequestHeaders.Add(IdentityServer.ClientIpHeader, "203.0.113.10");
        string[] spellings = [SessionPaths.Login, SessionPaths.Login + "/", SessionPaths.Login.ToLowerInvariant()];

        for (var attempt = 0; attempt < SessionPagesSetup.AttemptsPerIpAndMinute; attempt++)
        {
            using var failed = await IdentityServer.SubmitAsync(browser, spellings[attempt % spellings.Length], Credentials("nadie" + attempt + "@example.test", Password));
            failed.StatusCode.ShouldBe(HttpStatusCode.OK, spellings[attempt % spellings.Length]);
        }

        foreach (var spelling in spellings)
        {
            using var next = await IdentityServer.SubmitAsync(browser, spelling, Credentials("otra@example.test", Password));
            next.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "whatever the account (credential stuffing, 08 F14) and whatever the spelling: " + spelling);
        }

        using var otherIp = server.CreateBrowser();
        otherIp.DefaultRequestHeaders.Add(IdentityServer.ClientIpHeader, "203.0.113.20");
        using var fromElsewhere = await IdentityServer.SubmitAsync(otherIp, SessionPaths.Login, Credentials("otra@example.test", Password));
        fromElsewhere.StatusCode.ShouldBe(HttpStatusCode.OK, "the limit is per IP, not global");
    }

    [Fact]
    public async Task SEC_027_behind_the_gateway_the_limit_per_ip_counts_the_client_the_gateway_appended_and_the_protocol_sees_the_public_https_name()
    {
        // ADR-IMP-001, SEC-020: the settings App Service gives the host in staging (infra/modules/appservice.bicep), the front end and snet-agw in front.
        await using var server = await IdentityServer.StartAsync(sql, configuration: new Dictionary<string, string?>
        {
            ["ClientAddress:FrontEnd"] = "AppService",
            ["ClientAddress:GatewayNetworks:0"] = "10.40.0.0/24",
        });

        // Every request reaches the container from the internal address of App Service; the client wrote an address of the office, the gateway appended
        // the real one and the front end the address of the gateway.
        HttpClient ThroughGateway(string client, Uri origin)
        {
            var browser = server.CreateBrowser(origin);
            browser.DefaultRequestHeaders.Add(IdentityServer.ClientIpHeader, "169.254.129.3");
            browser.DefaultRequestHeaders.Add("X-Forwarded-For", "201.150.10.45, " + client + ", 10.40.0.5");
            browser.DefaultRequestHeaders.Add("X-Original-Host", "id.jornada.test");
            return browser;
        }

        var publicOrigin = new Uri("https://id.jornada.test");
        using var first = ThroughGateway("198.51.100.7", publicOrigin);
        for (var attempt = 0; attempt < SessionPagesSetup.AttemptsPerIpAndMinute; attempt++)
        {
            using var failed = await IdentityServer.SubmitAsync(first, SessionPaths.Login, Credentials("nadie" + attempt + "@example.test", Password));
            failed.StatusCode.ShouldBe(HttpStatusCode.OK, "attempt " + attempt);
        }

        using var next = await IdentityServer.SubmitAsync(first, SessionPaths.Login, Credentials("otra@example.test", Password));
        next.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "the client the gateway appended spent its 20 attempts");

        using var second = ThroughGateway("198.51.100.8", publicOrigin);
        using var otherClient = await IdentityServer.SubmitAsync(second, SessionPaths.Login, Credentials("otra@example.test", Password));
        otherClient.StatusCode.ShouldBe(HttpStatusCode.OK, "another client behind the same gateway and the same front end has its own count, not theirs");

        // App Service hands the request to the container in plain HTTP: OpenIddict refuses HTTP, so the document answers only because the request is HTTPS
        // by then, and its issuer (Development has none configured) is the public name the gateway sent.
        using var container = ThroughGateway("198.51.100.8", new Uri("http://app-jornada-identity-staging.azurewebsites.net"));
        using var discovery = await container.GetAsync("/.well-known/openid-configuration", TestContext.Current.CancellationToken);
        discovery.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var document = System.Text.Json.JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        document.RootElement.GetProperty("issuer").GetString().ShouldBe("https://id.jornada.test/");
    }

    [Fact]
    public async Task SEC_027_every_failed_sign_in_costs_one_password_verification_so_timing_never_tells_an_account_exists()
    {
        var hasher = new CountingPasswordHasher();
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<IPasswordHasher<JornadaUser>>(hasher));
        await server.CreateUserAsync(email: "ana@example.test", password: Password);
        await server.CreateUserAsync(email: "invitada@example.test");
        using var browser = server.CreateBrowser();

        async Task<int> VerificationsOfAsync(string email, string password)
        {
            var before = hasher.Verifications;
            using var response = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials(email, password));
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return hasher.Verifications - before;
        }

        (await VerificationsOfAsync("nadie@example.test", Password)).ShouldBe(1, "an unknown account");
        (await VerificationsOfAsync("invitada@example.test", Password)).ShouldBe(1, "an invited account without a password yet (Identity refuses it before hashing)");
        for (var attempt = 0; attempt < SessionPagesSetup.FailedAttemptsBeforeLockout; attempt++)
        {
            (await VerificationsOfAsync("ana@example.test", "contraseña-equivocada")).ShouldBe(1, "a wrong password, attempt " + attempt);
        }

        (await VerificationsOfAsync("ana@example.test", "contraseña-equivocada")).ShouldBe(1, "a locked account (Identity refuses it before hashing)");
        (await VerificationsOfAsync("ana@example.test", Password)).ShouldBe(1, "a locked account with the right password");
    }

    [Fact]
    public async Task The_page_never_sends_the_browser_outside_the_identity_provider()
    {
        await using var server = await IdentityServer.StartAsync(sql, IdentityServer.WithoutRequiredMfa);
        await server.CreateUserAsync(email: "ana@example.test", password: Password);
        using var browser = server.CreateBrowser();

        using var response = await IdentityServer.SubmitAsync(
            browser, SessionPaths.Login + "?ReturnUrl=" + Uri.EscapeDataString("https://evil.test/robar"), Credentials("ana@example.test", Password));

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/", "no open redirect");
    }

    [Fact]
    [Trait("TST", "TST-053")]
    public async Task TST_053_the_chosen_tenant_goes_back_as_a_tenant_hint_and_only_an_active_membership_can_be_chosen()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "auditora@example.test", password: Password);
        await server.AddMembershipAsync(user, TenantA);
        await server.AddMembershipAsync(user, TenantB);
        var suspended = Guid.NewGuid();
        await server.AddMembershipAsync(user, suspended, MembershipStatus.Suspended);
        using var browser = server.CreateBrowser();
        var client = server.Bff();
        await IdentityServer.SignInAsync(browser, user);

        string selection;
        using (var authorize = await browser.GetAsync(IdentityServer.AuthorizeUrl(client), TestContext.Current.CancellationToken))
        {
            selection = authorize.Headers.Location.ShouldNotBeNull().OriginalString;
        }

        var (status, body, _) = await IdentityServer.GetPageAsync(browser, selection);
        status.ShouldBe(HttpStatusCode.OK);
        body.ShouldContain($"value=\"{TenantA}\"");
        body.ShouldContain($"value=\"{TenantB}\"");
        body.ShouldNotContain(suspended.ToString(), Case.Insensitive, "a suspended membership is not offered");

        foreach (var refused in new[] { Guid.NewGuid(), suspended })
        {
            using var foreign = await IdentityServer.SubmitAsync(browser, selection, new Dictionary<string, string> { ["Tenant"] = refused.ToString() });
            foreign.StatusCode.ShouldBe(HttpStatusCode.OK, "a tenant outside the active memberships is not accepted");
        }

        using var chosen = await IdentityServer.SubmitAsync(browser, selection, new Dictionary<string, string> { ["Tenant"] = TenantB.ToString() });
        var back = chosen.Headers.Location.ShouldNotBeNull().OriginalString;
        back.ShouldContain(JornadaOidc.TenantHintParameter + "=" + TenantB);
        using var authorized = await browser.GetAsync(back, TestContext.Current.CancellationToken);
        var code = QueryHelpers.ParseQuery(authorized.Headers.Location.ShouldNotBeNull().Query)["code"].ToString();
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, code);
        IdentityServer.Read(tokens.AccessToken.ShouldNotBeNull()).GetClaim(JornadaOidc.TenantIdClaim).Value.ShouldBe(TenantB.ToString());

        (await IdentityServer.GetPageAsync(browser, SessionPaths.SelectTenant + "?ReturnUrl=" + Uri.EscapeDataString("/otra-pagina"))).Status
            .ShouldBe(HttpStatusCode.BadRequest, "the selection only goes back to the authorization endpoint");
    }

    [Fact]
    public async Task The_choice_of_tenant_shows_the_commercial_name_of_each_tenant_and_the_start_of_the_id_of_one_without_a_row()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        await TestDatabase.AddTenantAsync(server.Database.ConnectionString, TenantA, "Comercializadora del Norte");
        var user = await server.CreateUserAsync();
        await server.AddMembershipAsync(user, TenantA);
        await server.AddMembershipAsync(user, TenantB);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user);

        string selection;
        using (var authorize = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken))
        {
            selection = authorize.Headers.Location.ShouldNotBeNull().OriginalString;
        }

        // Jornada.Identity reads the name through plat.TenantName with the permissions of jornada_identity_role (05 §4.4); a tenant of the tests without a
        // row in plat.Tenant keeps the placeholder.
        var (status, body, _) = await IdentityServer.GetPageAsync(browser, selection);
        status.ShouldBe(HttpStatusCode.OK);
        body.ShouldContain($"<label for=\"tenant-{TenantA}\">Comercializadora del Norte</label>");
        body.ShouldContain($"<label for=\"tenant-{TenantB}\">Empresa 0199B000</label>");
    }

    [Fact]
    public async Task SEC_023_a_breached_or_too_common_password_is_refused_with_a_generic_message()
    {
        var breachedFile = Path.Combine(Path.GetTempPath(), "breached-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllLinesAsync(breachedFile, [Sha1("Correcaminos-del-2025") + ":17"], TestContext.Current.CancellationToken);
        try
        {
            await using var server = await IdentityServer.StartAsync(sql, configuration: new Dictionary<string, string?> { [LocalBreachedPasswords.PathKey] = breachedFile });
            await using var scope = server.Factory.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();

            foreach (var password in new[] { "contraseña1", "Mexico123", "Correcaminos-del-2025" })
            {
                var result = await users.CreateAsync(new JornadaUser { UserName = "u" + Guid.NewGuid().ToString("N"), DisplayName = "Persona" }, password);
                result.Errors.Select(static error => error.Code).ShouldBe([BreachedPasswordValidator.ErrorCode], password);
                result.Errors.Single().Description.ShouldNotContain(password, Case.Insensitive, "the message is generic");
            }

            (await users.CreateAsync(new JornadaUser { UserName = "u" + Guid.NewGuid().ToString("N"), DisplayName = "Persona" }, Password)).Succeeded
                .ShouldBeTrue("control: a long uncommon password");
        }
        finally
        {
            File.Delete(breachedFile);
        }
    }

    [Fact]
    public async Task One_account_per_email_while_accounts_without_email_can_be_many()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var first = await server.CreateUserAsync(email: "ana@example.test", password: Password);
        await server.CreateUserAsync();
        await server.CreateUserAsync();
        await using var scope = server.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();

        var duplicate = await users.CreateAsync(new JornadaUser { UserName = "u" + Guid.NewGuid().ToString("N"), Email = "ANA@example.test", DisplayName = "Otra" });
        duplicate.Errors.Select(static error => error.Code).ShouldBe(["DuplicateEmail"], "the sign-in looks the account up by its e-mail");

        await using var connection = await server.Database.OpenAsync();
        (await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO [identity].[User] (Id, DisplayName, Status, Email, NormalizedEmail, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
            VALUES (NEWID(), N'Otra', 'Active', N'ana@example.test', N'ANA@EXAMPLE.TEST', 0, 0, 0, 1, 0);
            """))).Number.ShouldBe(2601, "the unique index backs the validator (" + first + ")");
    }

    // Counts the password verifications; hashing itself is Identity's.
    private sealed class CountingPasswordHasher : IPasswordHasher<JornadaUser>
    {
        private readonly PasswordHasher<JornadaUser> _inner = new();
        private int _verifications;

        public int Verifications => Volatile.Read(ref _verifications);

        public string HashPassword(JornadaUser user, string password) => _inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(JornadaUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verifications);
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    [Fact]
    public async Task A_wrong_path_of_the_breached_password_list_stops_the_host_at_start_instead_of_failing_requests()
    {
        var missing = Path.Combine(Path.GetTempPath(), "no-existe-" + Guid.NewGuid().ToString("N") + ".txt");
        await using var server = await IdentityServer.StartAsync(sql, configuration: new Dictionary<string, string?> { [LocalBreachedPasswords.PathKey] = missing });

        var failure = Should.Throw<Exception>(() => server.CreateBrowser());

        failure.ToString().ShouldContain(missing, Case.Sensitive, "the deployment fails, not the first password change");
    }

    private static Dictionary<string, string> Credentials(string email, string password) =>
        new() { ["Input.Email"] = email, ["Input.Password"] = password };

#pragma warning disable CA5350 // The format of the breached-password sets.
    private static string Sha1(string value) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
#pragma warning restore CA5350
}
