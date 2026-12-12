extern alias Identity;

using System.Net;
using System.Text.RegularExpressions;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Pages.Account;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The mandatory second factor (SEC-024; BLK-F0-006 part 2b): an account without one enrols the authenticator app before it gets any access, a session
/// opened without a factor gets no token, and the recovery codes shown at the enrolment work once each and are stored hashed. Real host, real SQL.
/// </summary>
public sealed partial class MfaEnrollmentTests(SqlServerFixture sql)
{
    private const string Password = "Correcaminos-del-2026";
    private static readonly Guid Tenant = TestDatabase.TenantA.Value;

    [Fact]
    public async Task SEC_024_an_account_without_a_second_factor_is_made_to_enrol_one_before_it_gets_access()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        using var browser = server.CreateBrowser();
        var client = server.Bff();
        var authorize = IdentityServer.AuthorizeUrl(client);

        using var signIn = await IdentityServer.SubmitAsync(
            browser, SessionPaths.Login + "?ReturnUrl=" + Uri.EscapeDataString(authorize), Credentials("rh@example.test", Password));
        var enrolment = signIn.Headers.Location.ShouldNotBeNull().OriginalString;
        enrolment.ShouldStartWith(SessionPaths.EnrollAuthenticator, Case.Sensitive, "SEC-024 CA: the right password leads to the enrolment, not to a session");
        using (var pending = await browser.GetAsync(authorize, TestContext.Current.CancellationToken))
        {
            pending.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "no access before the enrolment");
        }

        var (status, page, _) = await IdentityServer.GetPageAsync(browser, enrolment);
        status.ShouldBe(HttpStatusCode.OK);
        var key = KeyOf(page);
        page.ShouldContain("otpauth://totp/", Case.Sensitive, "the app can open the key");

        using (var wrong = await IdentityServer.SubmitAsync(browser, enrolment, Code(IdentityServer.Totp(key, stepOffset: 100))))
        {
            System.Net.WebUtility.HtmlDecode(await wrong.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnrollAuthenticatorModel.FailedMessage);
        }

        using var enrolled = await IdentityServer.SubmitAsync(browser, enrolment, Code(IdentityServer.Totp(key)));
        var shown = await enrolled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        RecoveryCodesOf(shown).Count.ShouldBe(10, "ten recovery codes, shown once");

        var callback = await IdentityServer.AuthorizeAsync(browser, client);
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"]);
        IdentityServer.Read(tokens.IdentityToken.ShouldNotBeNull()).Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value)
            .ShouldBe(["pwd", "otp", "mfa"], ignoreOrder: true);

        using var nextTime = server.CreateBrowser();
        using var again = await IdentityServer.SubmitAsync(nextTime, SessionPaths.Login, Credentials("rh@example.test", Password));
        again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive, "from now on, the second step");
    }

    [Fact]
    public async Task SEC_024_a_session_opened_without_a_second_factor_gets_no_token_when_one_is_required()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        using var browser = server.CreateBrowser();
        await IdentityServer.SignInAsync(browser, user, methods: "pwd");

        using var response = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken);
        response.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "it signs in again, with the factor");

        var silent = await IdentityServer.AuthorizeAsync(browser, server.Bff(), new Dictionary<string, string?> { ["prompt"] = "none" });
        silent["error"].ShouldBe("interaction_required");
    }

    [Fact]
    public async Task An_account_that_has_a_factor_cannot_replace_it_through_the_enrolment()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        var key = await server.EnableAuthenticatorAsync(user);
        using var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));

        using var enrolment = await browser.GetAsync(SessionPaths.EnrollAuthenticator, TestContext.Current.CancellationToken);

        enrolment.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        enrolment.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive);

        // A post never reaches the key either: whoever knows only the password would take the seed of the second factor.
        var (_, signInPage, token) = await IdentityServer.GetPageAsync(browser, SessionPaths.LoginWith2fa);
        signInPage.ShouldNotContain(key, Case.Insensitive);
        using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Input.Code"] = "000000", ["__RequestVerificationToken"] = token! });
        using var posted = await browser.PostAsync(SessionPaths.EnrollAuthenticator, content, TestContext.Current.CancellationToken);
        posted.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        posted.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive);
        var body = await posted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.ShouldNotContain("otpauth://", Case.Sensitive);
        body.ShouldNotContain(key, Case.Insensitive);
    }

    [Fact]
    public async Task Every_enrolment_shows_a_new_key_so_a_key_seen_before_never_becomes_the_factor()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);

        // Someone with the password looks at the key and leaves.
        using var intruder = server.CreateBrowser();
        using var intruderSignIn = await IdentityServer.SubmitAsync(intruder, SessionPaths.Login, Credentials("rh@example.test", Password));
        var seen = KeyOf((await IdentityServer.GetPageAsync(intruder, intruderSignIn.Headers.Location.ShouldNotBeNull().OriginalString)).Body);

        // The person enrols later.
        using var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
        var enrolment = signIn.Headers.Location.ShouldNotBeNull().OriginalString;
        var key = KeyOf((await IdentityServer.GetPageAsync(browser, enrolment)).Body);
        key.ShouldNotBe(seen, "a new key for every enrolment");
        KeyOf((await IdentityServer.GetPageAsync(browser, enrolment)).Body).ShouldBe(key, "the same key while the pending sign-in lasts (the page can be reloaded)");

        // The intruder's pending sign-in is still within its 15 minutes, but bound to the stamp the new key replaced: it never sees nor enrols the new key.
        using (var reload = await intruder.GetAsync(SessionPaths.EnrollAuthenticator, TestContext.Current.CancellationToken))
        {
            reload.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            reload.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.Login, Case.Sensitive, "the older pending sign-in ended");
            (await reload.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldNotContain(key, Case.Insensitive);
        }

        var (_, intruderPage, intruderToken) = await IdentityServer.GetPageAsync(intruder, SessionPaths.Login);
        intruderPage.ShouldNotContain(key, Case.Insensitive);
        using (var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["Input.Code"] = IdentityServer.Totp(key), ["__RequestVerificationToken"] = intruderToken! }))
        using (var hijack = await intruder.PostAsync(SessionPaths.EnrollAuthenticator, content, TestContext.Current.CancellationToken))
        {
            hijack.StatusCode.ShouldBe(HttpStatusCode.Redirect, "the older pending sign-in cannot enrol the new key either");
            hijack.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.Login, Case.Sensitive);
        }

        using (var withSeenKey = await IdentityServer.SubmitAsync(browser, enrolment, Code(IdentityServer.Totp(seen))))
        {
            System.Net.WebUtility.HtmlDecode(await withSeenKey.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .ShouldContain(EnrollAuthenticatorModel.FailedMessage, Case.Sensitive, "the key seen before is no longer the account's");
        }

        using var enrolled = await IdentityServer.SubmitAsync(browser, enrolment, Code(IdentityServer.Totp(key)));
        RecoveryCodesOf(await enrolled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Count.ShouldBe(10);
    }

    [Fact]
    public async Task The_second_step_pages_never_send_the_browser_outside_the_identity_provider()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        await server.CreateUserAsync(email: "nueva@example.test", password: Password);
        var withFactor = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        var key = await server.EnableAuthenticatorAsync(withFactor);
        var evil = "?ReturnUrl=" + Uri.EscapeDataString("https://evil.test/robar");

        using (var browser = server.CreateBrowser())
        {
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("nueva@example.test", Password));
            signIn.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.EnrollAuthenticator, Case.Sensitive);
            var (_, page, _) = await IdentityServer.GetPageAsync(browser, SessionPaths.EnrollAuthenticator + evil);
            using var enrolled = await IdentityServer.SubmitAsync(browser, SessionPaths.EnrollAuthenticator + evil, Code(IdentityServer.Totp(KeyOf(page))));
            var shown = await enrolled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            RecoveryCodesOf(shown).Count.ShouldBe(10);
            shown.ShouldContain("<a class=\"button\" href=\"/\">", Case.Sensitive, "the link after the recovery codes stays in the identity provider");
            shown.ShouldNotContain("evil.test", Case.Insensitive);
        }

        var recoveryCodes = await NewRecoveryCodesAsync(server, "rh@example.test");
        foreach (var (path, fields) in new[]
        {
            (SessionPaths.LoginWith2fa, Code(IdentityServer.Totp(key, stepOffset: -1))),
            (SessionPaths.LoginWithRecoveryCode, Code(recoveryCodes[0])),
        })
        {
            using var browser = server.CreateBrowser();
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
            using var response = await IdentityServer.SubmitAsync(browser, path + evil, fields);
            response.StatusCode.ShouldBe(HttpStatusCode.Redirect, path);
            response.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe("/", "no open redirect from " + path);
        }
    }

    [Theory]
    [InlineData(typeof(RefuseSavingTheRecoveryCodes))]
    [InlineData(typeof(RefuseTurningTheFactorOn))]
    public async Task When_the_codes_or_the_factor_cannot_be_saved_the_factor_stays_off_and_no_session_opens(Type refusal)
    {
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddScoped(typeof(IUserValidator<JornadaUser>), refusal));
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        using var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
        var enrolment = signIn.Headers.Location.ShouldNotBeNull().OriginalString;
        var (_, page, _) = await IdentityServer.GetPageAsync(browser, enrolment);

        using var failed = await IdentityServer.SubmitAsync(browser, enrolment, Code(IdentityServer.Totp(KeyOf(page))));

        var body = System.Net.WebUtility.HtmlDecode(await failed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        body.ShouldContain(EnrollAuthenticatorModel.NotSavedMessage);
        RecoveryCodesOf(body).ShouldBeEmpty("no page that promises codes without them");
        using (var authorize = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken))
        {
            authorize.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "no session over a factor that is still off");
        }

        await using (var connection = await server.Database.OpenAsync())
        {
            (await ScalarAsync(connection, $"SELECT CONVERT(nvarchar(1), TwoFactorEnabled) FROM [identity].[User] WHERE Id = '{user}';"))
                .ShouldBe("0", "a factor without its recovery codes, or codes without their factor, never reaches the database as an enrolment");
        }

        // The message tells the person to sign in again: that sign-in enrols again (a factor left on would ask for a code instead).
        using var retry = server.CreateBrowser();
        using var again = await IdentityServer.SubmitAsync(retry, SessionPaths.Login, Credentials("rh@example.test", Password));
        again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.EnrollAuthenticator, Case.Sensitive);
    }

    [Fact]
    public async Task An_account_still_enrolling_cannot_sign_in_through_the_second_step_with_its_new_key()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        using var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
        var (_, page, _) = await IdentityServer.GetPageAsync(browser, signIn.Headers.Location.ShouldNotBeNull().OriginalString);

        using var shortcut = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWith2fa, Code(IdentityServer.Totp(KeyOf(page))));

        shortcut.StatusCode.ShouldBe(HttpStatusCode.OK, "the enrolment is finished on its page (factor on, recovery codes, new stamp)");
        using var authorize = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken);
        authorize.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "no session");
    }

    [Fact]
    public async Task A_recovery_code_signs_in_once_and_the_codes_are_stored_hashed()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        var codes = await EnrolAsync(server, "rh@example.test");

        await using (var connection = await server.Database.OpenAsync())
        {
            var stored = await ScalarAsync(connection, "SELECT [Value] FROM [identity].UserToken WHERE [Name] = N'RecoveryCodes';");
            stored.ShouldNotBeNullOrEmpty();
            codes.ShouldAllBe(code => !stored!.Contains(code, StringComparison.OrdinalIgnoreCase), "a recovery code is a second factor: never stored in clear");
        }

        foreach (var (code, expected, because) in new[]
        {
            (codes[0], HttpStatusCode.Redirect, "the first use opens the session"),
            (codes[0], HttpStatusCode.OK, "a recovery code works once"),
            (codes[1], HttpStatusCode.Redirect, "the other codes still work after one was used"),
            (codes[9], HttpStatusCode.Redirect, "and so does the last one"),
        })
        {
            using var browser = server.CreateBrowser();
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
            signIn.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive);
            using var recovered = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithRecoveryCode, Code(code));
            recovered.StatusCode.ShouldBe(expected, because);
        }
    }

    // New recovery codes of an account that already has a factor (as the person would get them on its management page).
    private static async Task<List<string>> NewRecoveryCodesAsync(IdentityServer server, string email)
    {
        await using var scope = server.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Jornada.Infrastructure.Identity.JornadaUser>>();
        var user = (await users.FindByEmailAsync(email)).ShouldNotBeNull();
        return [.. (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10)).ShouldNotBeNull()];
    }

    // Enrols the account through the pages and returns its recovery codes.
    private static async Task<List<string>> EnrolAsync(IdentityServer server, string email)
    {
        using var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials(email, Password));
        var enrolment = signIn.Headers.Location.ShouldNotBeNull().OriginalString;
        var (_, page, _) = await IdentityServer.GetPageAsync(browser, enrolment);
        using var enrolled = await IdentityServer.SubmitAsync(browser, enrolment, Code(IdentityServer.Totp(KeyOf(page))));
        return RecoveryCodesOf(await enrolled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private static string KeyOf(string page) => KeyPattern().Match(page).Groups[1].Value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();

    private static List<string> RecoveryCodesOf(string page) => [.. RecoveryCodePattern().Matches(page).Select(static match => match.Groups[1].Value)];

    private static Dictionary<string, string> Credentials(string email, string password) =>
        new() { ["Input.Email"] = email, ["Input.Password"] = password };

    private static Dictionary<string, string> Code(string code) => new() { ["Input.Code"] = code };

    private static async Task<string?> ScalarAsync(Microsoft.Data.SqlClient.SqlConnection connection, string sqlText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return (string?)await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    // Fails the save that turns the factor on, as a concurrent write to the row of the account would (ConcurrencyFailure).
    private sealed class RefuseTurningTheFactorOn : IUserValidator<JornadaUser>
    {
        public Task<IdentityResult> ValidateAsync(UserManager<JornadaUser> manager, JornadaUser user) =>
            Task.FromResult(user.TwoFactorEnabled ? IdentityResult.Failed(manager.ErrorDescriber.ConcurrencyFailure()) : IdentityResult.Success);
    }

    // Fails the save of new recovery codes (pending in the context of the store, factor still off), the same way.
    private sealed class RefuseSavingTheRecoveryCodes : IUserValidator<JornadaUser>
    {
        public async Task<IdentityResult> ValidateAsync(UserManager<JornadaUser> manager, JornadaUser user) =>
            !user.TwoFactorEnabled && await manager.CountRecoveryCodesAsync(user) > 0
                ? IdentityResult.Failed(manager.ErrorDescriber.ConcurrencyFailure())
                : IdentityResult.Success;
    }

    [GeneratedRegex("<code id=\"key\">([a-z0-9 ]+)</code>")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("<li><code>([A-Za-z0-9-]+)</code></li>")]
    private static partial Regex RecoveryCodePattern();
}
