extern alias Identity;

using System.Net;
using System.Text.RegularExpressions;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Pages.Account;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.WebUtilities;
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
        await server.EnableAuthenticatorAsync(user);
        using var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));

        using var enrolment = await browser.GetAsync(SessionPaths.EnrollAuthenticator, TestContext.Current.CancellationToken);

        enrolment.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        enrolment.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive);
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

        foreach (var expected in new[] { HttpStatusCode.Redirect, HttpStatusCode.OK })
        {
            using var browser = server.CreateBrowser();
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test", Password));
            signIn.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive);
            using var recovered = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithRecoveryCode, Code(codes[0]));
            recovered.StatusCode.ShouldBe(expected, expected == HttpStatusCode.OK ? "a recovery code works once" : "control: the first use opens the session");
        }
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

    [GeneratedRegex("<code id=\"key\">([a-z0-9 ]+)</code>")]
    private static partial Regex KeyPattern();

    [GeneratedRegex("<li><code>([A-Za-z0-9-]+)</code></li>")]
    private static partial Regex RecoveryCodePattern();
}
