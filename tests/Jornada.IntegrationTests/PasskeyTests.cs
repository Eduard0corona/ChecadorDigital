extern alias Identity;

using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Identity::Jornada.Identity;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Pages.Account;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// Passkeys as the second factor (SEC-024: TOTP or passkeys; 05 §8.3; BLK-F0-006 part 2e): enrolment, use after the password, and the checks of the
/// ceremony (challenge, origin, relying party, user verification, account). A WebAuthn authenticator in software answers the real options of the host
/// (<see cref="SoftwareAuthenticator"/>). Real host, real SQL.
/// </summary>
public sealed partial class PasskeyTests(SqlServerFixture sql)
{
    private const string Password = "Correcaminos-del-2026";
    private static readonly Guid Tenant = TestDatabase.TenantA.Value;

    [Fact]
    public async Task SEC_024_a_passkey_is_enrolled_as_the_second_factor_and_then_signs_in_after_the_password()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        using var authenticator = new SoftwareAuthenticator();

        using (var browser = server.CreateBrowser())
        {
            var page = await EnrollAsync(browser, authenticator, "rh@example.test");
            RecoveryCodePattern().Count(page).ShouldBe(10, "the codes are shown once, as with the app");
            await ShouldGetTokensWithAsync(browser, server, "pwd", "pop", "mfa");
        }

        await using (var scope = server.Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
            var account = (await users.FindByIdAsync(user.ToString())).ShouldNotBeNull();
            (await users.GetTwoFactorEnabledAsync(account)).ShouldBeTrue();
            (await users.GetPasskeysAsync(account)).Count.ShouldBe(1);
        }

        using (var browser = server.CreateBrowser())
        {
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test"));
            signIn.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWithPasskey, Case.Sensitive, "an account with a passkey uses it");

            using var answered = await AnswerAsync(browser, authenticator.Get(await OptionsAsync(browser, SessionPaths.LoginWithPasskey)));
            answered.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            await ShouldGetTokensWithAsync(browser, server, "pwd", "pop", "mfa");
        }

        await using (var scope = server.Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
            var account = (await users.FindByIdAsync(user.ToString())).ShouldNotBeNull();
            (await users.GetPasskeysAsync(account)).Single().SignCount.ShouldBe(1u, "the signature counter of the authenticator is kept");
        }
    }

    [Fact]
    public async Task A_passkey_answer_counts_only_for_its_challenge_its_account_its_origin_and_with_user_verification()
    {
        // The lockout of the account would stop the cases first: it has its own test.
        await using var server = await IdentityServer.StartAsync(
            sql, services => services.Configure<IdentityOptions>(static options => options.Lockout.MaxFailedAccessAttempts = 100));
        var ana = await server.CreateUserAsync(email: "ana@example.test", password: Password);
        await server.CreateUserAsync(email: "beto@example.test", password: Password);
        using var anaKey = new SoftwareAuthenticator();
        using var betoKey = new SoftwareAuthenticator();
        using (var browser = server.CreateBrowser())
        {
            await EnrollAsync(browser, anaKey, "ana@example.test");
        }

        using (var browser = server.CreateBrowser())
        {
            await EnrollAsync(browser, betoKey, "beto@example.test");
        }

        // An answer observed once: for a new challenge it is worth nothing.
        string observed;
        using (var browser = await SecondStepAsync(server, "ana@example.test"))
        {
            observed = anaKey.Get(await OptionsAsync(browser, SessionPaths.LoginWithPasskey));
            using var used = await AnswerAsync(browser, observed);
            used.StatusCode.ShouldBe(HttpStatusCode.Redirect, "control: the answer is good once");
        }

        var refusals = new (string Case, Func<string, string> Answer)[]
        {
            ("replayed for another challenge", _ => observed),
            ("the passkey of another account", options => betoKey.Get(options, betoKey.CredentialIds.Single())),
            ("without user verification", options => WithAuthenticator(anaKey, key => key.VerifiesUser = false, options)),
            ("from another origin", options => WithAuthenticator(anaKey, key => key.Origin = "https://atacante.example", options)),
        };
        foreach (var (name, answer) in refusals)
        {
            using var browser = await SecondStepAsync(server, "ana@example.test");
            using var refused = await AnswerAsync(browser, answer(await OptionsAsync(browser, SessionPaths.LoginWithPasskey)));
            refused.StatusCode.ShouldBe(HttpStatusCode.OK, name);
            Body(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginWithPasskeyModel.FailedMessage, Case.Sensitive, name);
            using var authorize = await browser.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken);
            authorize.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, name + ": no session");
        }

        // One answer per ceremony: after a failed answer, even the right one for the same options finds no state (it asks again).
        using (var browser = await SecondStepAsync(server, "ana@example.test"))
        {
            var ceremony = await OptionsAsync(browser, SessionPaths.LoginWithPasskey);
            using (await AnswerAsync(browser, "{}"))
            {
            }

            using var late = await AnswerAsync(browser, anaKey.Get(ceremony));
            Body(await late.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginWithPasskeyModel.FailedMessage);
        }

        // Without asking for options first there is no ceremony to answer.
        using (var browser = await SecondStepAsync(server, "ana@example.test"))
        using (var unasked = await AnswerAsync(browser, anaKey.Get("{\"challenge\":\"AAAA\",\"rpId\":\"localhost\"}")))
        {
            Body(await unasked.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginWithPasskeyModel.FailedMessage);
        }

        (await server.LockoutEndAsync(ana)).ShouldBeNull("control: the lockout is out of the way here");

        // No pending sign-in, no options.
        using var stranger = server.CreateBrowser();
        var (_, _, token) = await IdentityServer.GetPageAsync(stranger, SessionPaths.Login);
        using var request = new HttpRequestMessage(HttpMethod.Post, SessionPaths.LoginWithPasskey + "?handler=Options");
        request.Headers.Add("RequestVerificationToken", token);
        using var options = await stranger.SendAsync(request, TestContext.Current.CancellationToken);
        options.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task SEC_027_five_failed_passkey_answers_lock_the_account_and_not_fewer()
    {
        // SEC-027 in its own number, not in the constant of the code.
        const int beforeLockout = 5;
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        using var authenticator = new SoftwareAuthenticator();
        using (var enrolment = server.CreateBrowser())
        {
            await EnrollAsync(enrolment, authenticator, "rh@example.test");
        }

        using var browser = await SecondStepAsync(server, "rh@example.test");
        for (var attempt = 1; attempt <= beforeLockout; attempt++)
        {
            var options = await OptionsAsync(browser, SessionPaths.LoginWithPasskey);
            using var refused = await AnswerAsync(browser, WithAuthenticator(authenticator, static key => key.VerifiesUser = false, options));
            Body(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginWithPasskeyModel.FailedMessage);
            if (attempt < beforeLockout)
            {
                (await server.LockoutEndAsync(user)).ShouldBeNull("no lockout before the fifth failure: attempt " + attempt);
            }
        }

        (await server.LockoutEndAsync(user)).ShouldNotBeNull("five failed answers lock the account, like five wrong codes");
        using var right = await AnswerAsync(browser, authenticator.Get(await OptionsAsync(browser, SessionPaths.LoginWithPasskey)));
        Body(await right.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginWithPasskeyModel.FailedMessage, Case.Sensitive, "locked: even the right answer");
    }

    [Fact]
    public async Task An_enrolment_answer_from_another_origin_is_refused_and_the_factor_stays_off()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        using var authenticator = new SoftwareAuthenticator { Origin = "https://atacante.example" };
        using var browser = server.CreateBrowser();
        using (await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test")))
        {
        }

        using var refused = await AnswerAsync(browser, authenticator.Create(await OptionsAsync(browser, SessionPaths.EnrollPasskey)), SessionPaths.EnrollPasskey);

        Body(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnrollPasskeyModel.FailedMessage);
        await using var scope = server.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var account = (await users.FindByIdAsync(user.ToString())).ShouldNotBeNull();
        (await users.GetTwoFactorEnabledAsync(account)).ShouldBeFalse();
        (await users.GetPasskeysAsync(account)).ShouldBeEmpty();
    }

    [Fact]
    public async Task With_an_issuer_the_relying_party_is_its_host_and_only_its_origin_counts_whatever_host_the_request_names()
    {
        await using var server = await IdentityServer.StartAsync(
            sql, configuration: new Dictionary<string, string?> { [IdentityServerSetup.IssuerKey] = "https://id.jornada.test/" });
        await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.CreateUserAsync(email: "otra@example.test", password: Password);

        using (var browser = Browser(server, "https://id.jornada.test"))
        using (var authenticator = new SoftwareAuthenticator { Origin = "https://id.jornada.test" })
        {
            using (await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test")))
            {
            }

            var options = await OptionsAsync(browser, SessionPaths.EnrollPasskey);
            ((string?)JsonNode.Parse(options)!["rp"]!["id"]).ShouldBe("id.jornada.test");
            using var enrolled = await AnswerAsync(browser, authenticator.Create(options), SessionPaths.EnrollPasskey);
            RecoveryCodePattern().Count(Body(await enrolled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))).ShouldBe(10);
        }

        // A request that names another host, answered from that host: the origin is not the one of the issuer.
        using (var browser = Browser(server, "https://atacante.example"))
        using (var authenticator = new SoftwareAuthenticator { Origin = "https://atacante.example" })
        {
            using (await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("otra@example.test")))
            {
            }

            var options = await OptionsAsync(browser, SessionPaths.EnrollPasskey);
            ((string?)JsonNode.Parse(options)!["rp"]!["id"]).ShouldBe("id.jornada.test", "the relying party never follows the Host of the request");
            using var refused = await AnswerAsync(browser, authenticator.Create(options), SessionPaths.EnrollPasskey);
            Body(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnrollPasskeyModel.FailedMessage);
        }
    }

    [Fact]
    public async Task SEC_024_a_key_of_the_app_shown_before_choosing_a_passkey_never_becomes_a_factor()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        using var authenticator = new SoftwareAuthenticator();
        string shownKey;
        using (var browser = server.CreateBrowser())
        {
            // The sign-in prepares a key of the app and the enrolment of the app shows it; the person chooses a passkey instead.
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials("rh@example.test"));
            var (_, page, _) = await IdentityServer.GetPageAsync(browser, signIn.Headers.Location.ShouldNotBeNull().OriginalString);
            page.ShouldContain($"href=\"{SessionPaths.EnrollPasskey}");
            shownKey = KeyPattern().Match(page).Groups[1].Value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
            shownKey.ShouldNotBeEmpty();
            await EnrollAsync(browser, authenticator, "rh@example.test", alreadySignedIn: true);
        }

        await using (var scope = server.Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
            (await users.GetAuthenticatorKeyAsync((await users.FindByIdAsync(user.ToString())).ShouldNotBeNull())).ShouldBeNull("only the passkey is the factor");
        }

        using var second = await SecondStepAsync(server, "rh@example.test");
        var (_, passkeyPage, _) = await IdentityServer.GetPageAsync(second, SessionPaths.LoginWithPasskey);
        passkeyPage.ShouldNotContain($"href=\"{SessionPaths.LoginWith2fa}", Case.Sensitive, "no app to offer");
        using var code = await IdentityServer.SubmitAsync(second, SessionPaths.LoginWith2fa, new Dictionary<string, string> { ["Input.Code"] = IdentityServer.Totp(shownKey) });
        Body(await code.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginWith2faModel.FailedMessage, Case.Sensitive, "the key shown before is worth nothing");
        using var authorize = await second.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken);
        authorize.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "no session");
    }

    [Fact]
    public async Task An_account_with_a_passkey_and_an_app_can_sign_in_with_either_and_each_page_links_to_the_other()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        using var authenticator = new SoftwareAuthenticator();
        using (var browser = server.CreateBrowser())
        {
            await EnrollAsync(browser, authenticator, "rh@example.test");
        }

        // SUPUESTO: there is no page yet to add a second factor to an account that has one (it arrives with the settings of the account); the app is
        // added here the way that page will, with a key the person then uses.
        string key;
        await using (var scope = server.Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
            var account = (await users.FindByIdAsync(user.ToString())).ShouldNotBeNull();
            (await users.ResetAuthenticatorKeyAsync(account)).Succeeded.ShouldBeTrue();
            key = (await users.GetAuthenticatorKeyAsync(account)).ShouldNotBeNull();
        }

        using (var browser = await SecondStepAsync(server, "rh@example.test"))
        {
            var (_, passkeyPage, _) = await IdentityServer.GetPageAsync(browser, SessionPaths.LoginWithPasskey);
            passkeyPage.ShouldContain($"href=\"{SessionPaths.LoginWith2fa}");
            var (_, appPage, _) = await IdentityServer.GetPageAsync(browser, SessionPaths.LoginWith2fa);
            appPage.ShouldContain($"href=\"{SessionPaths.LoginWithPasskey}");

            using var code = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWith2fa, new Dictionary<string, string> { ["Input.Code"] = IdentityServer.Totp(key) });
            code.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            await ShouldGetTokensWithAsync(browser, server, "pwd", "otp", "mfa");

            // The ceremony runs in a script of this origin (the Content-Security-Policy allows no inline script).
            passkeyPage.ShouldContain("<script src=\"/js/passkey.js\"></script>");
            using var script = await browser.GetAsync("/js/passkey.js", TestContext.Current.CancellationToken);
            script.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await script.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("navigator.credentials.get");
        }

        using (var browser = await SecondStepAsync(server, "rh@example.test"))
        {
            using var answered = await AnswerAsync(browser, authenticator.Get(await OptionsAsync(browser, SessionPaths.LoginWithPasskey)));
            answered.StatusCode.ShouldBe(HttpStatusCode.Redirect);
            await ShouldGetTokensWithAsync(browser, server, "pwd", "pop", "mfa");
        }
    }

    [Fact]
    public async Task SEC_024_a_passkey_left_by_a_failed_enrolment_never_becomes_a_factor()
    {
        var refusal = new RefuseRecoveryCodesWhileArmed();
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<IUserValidator<JornadaUser>>(refusal));
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        using var intruderKey = new SoftwareAuthenticator();

        // Someone who knows the password enrols a passkey, and a later save of that enrolment fails (as a concurrent sign-in would make it fail).
        using (var intruder = server.CreateBrowser())
        {
            using (await IdentityServer.SubmitAsync(intruder, SessionPaths.Login, Credentials("rh@example.test")))
            {
            }

            refusal.Armed = true;
            using var failed = await AnswerAsync(intruder, intruderKey.Create(await OptionsAsync(intruder, SessionPaths.EnrollPasskey)), SessionPaths.EnrollPasskey);
            Body(await failed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnrollAuthenticatorModel.NotSavedMessage);
            refusal.Armed = false;
        }

        (await PasskeysOfAsync(server, user)).ShouldBe(1, "control: the failed enrolment left its passkey");

        // The person signs in to enrol: the passkey left behind goes, and the app becomes the only factor.
        using (var person = server.CreateBrowser())
        {
            using var signIn = await IdentityServer.SubmitAsync(person, SessionPaths.Login, Credentials("rh@example.test"));
            (await PasskeysOfAsync(server, user)).ShouldBe(0, "the sign-in that leads to an enrolment removes the passkeys of an account without a factor");
            await EnrollAppAsync(person, signIn.Headers.Location.ShouldNotBeNull().OriginalString);
        }

        using var next = server.CreateBrowser();
        using var again = await IdentityServer.SubmitAsync(next, SessionPaths.Login, Credentials("rh@example.test"));
        again.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWith2fa, Case.Sensitive, "no passkey to answer with");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SEC_024_when_the_factor_turns_on_only_the_passkey_of_that_enrolment_remains(bool withPasskey)
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        using var authenticator = new SoftwareAuthenticator();
        using var person = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(person, SessionPaths.Login, Credentials("rh@example.test"));

        // A passkey saved while the person enrols (a request of someone else that passed its checks before the sign-in renewed the stamp).
        await using (var scope = server.Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
            var account = (await users.FindByIdAsync(user.ToString())).ShouldNotBeNull();
            var stray = new UserPasskeyInfo(
                System.Security.Cryptography.RandomNumberGenerator.GetBytes(32), [1, 2, 3], TimeProvider.System.GetUtcNow(), 0, ["internal"], true, false, false, [4], [5]);
            (await users.AddOrUpdatePasskeyAsync(account, stray)).Succeeded.ShouldBeTrue();
        }

        if (withPasskey)
        {
            await EnrollAsync(person, authenticator, "rh@example.test", alreadySignedIn: true);
        }
        else
        {
            await EnrollAppAsync(person, signIn.Headers.Location.ShouldNotBeNull().OriginalString);
        }

        await using var check = server.Factory.Services.CreateAsyncScope();
        var checkUsers = check.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var passkeys = await checkUsers.GetPasskeysAsync((await checkUsers.FindByIdAsync(user.ToString())).ShouldNotBeNull());
        passkeys.Select(static passkey => WebEncoders.Base64UrlEncode(passkey.CredentialId))
            .ShouldBe(withPasskey ? authenticator.CredentialIds : [], "the stray passkey is gone; only the one enrolled by this request remains");
    }

    [Fact]
    public async Task A_wrong_code_of_the_app_still_offers_the_passkey()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        var user = await server.CreateUserAsync(email: "rh@example.test", password: Password);
        using var authenticator = new SoftwareAuthenticator();
        using (var browser = server.CreateBrowser())
        {
            await EnrollAsync(browser, authenticator, "rh@example.test");
        }

        await using (var scope = server.Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
            (await users.ResetAuthenticatorKeyAsync((await users.FindByIdAsync(user.ToString())).ShouldNotBeNull())).Succeeded.ShouldBeTrue();
        }

        using var second = await SecondStepAsync(server, "rh@example.test");
        using var wrong = await IdentityServer.SubmitAsync(second, SessionPaths.LoginWith2fa, new Dictionary<string, string> { ["Input.Code"] = "000000" });

        var page = Body(await wrong.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        page.ShouldContain(LoginWith2faModel.FailedMessage);
        page.ShouldContain($"href=\"{SessionPaths.LoginWithPasskey}", Case.Sensitive, "the link to the passkey survives a wrong code");
    }

    private static async Task EnrollAppAsync(HttpClient browser, string enrolment)
    {
        var (_, page, _) = await IdentityServer.GetPageAsync(browser, enrolment);
        var key = KeyPattern().Match(page).Groups[1].Value.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        using var enrolled = await IdentityServer.SubmitAsync(browser, enrolment, new Dictionary<string, string> { ["Input.Code"] = IdentityServer.Totp(key) });
        RecoveryCodePattern().Count(Body(await enrolled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))).ShouldBe(10, "the app is enrolled");
    }

    private static async Task<int> PasskeysOfAsync(IdentityServer server, Guid userId)
    {
        await using var scope = server.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        return (await users.GetPasskeysAsync((await users.FindByIdAsync(userId.ToString())).ShouldNotBeNull())).Count;
    }

    private static async Task<string> EnrollAsync(HttpClient browser, SoftwareAuthenticator authenticator, string email, bool alreadySignedIn = false)
    {
        if (!alreadySignedIn)
        {
            using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials(email));
            signIn.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.EnrollAuthenticator, Case.Sensitive);
        }

        using var enrolled = await AnswerAsync(browser, authenticator.Create(await OptionsAsync(browser, SessionPaths.EnrollPasskey)), SessionPaths.EnrollPasskey);
        enrolled.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = Body(await enrolled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        page.ShouldNotContain(EnrollPasskeyModel.FailedMessage);
        return page;
    }

    private static async Task<HttpClient> SecondStepAsync(IdentityServer server, string email)
    {
        var browser = server.CreateBrowser();
        using var signIn = await IdentityServer.SubmitAsync(browser, SessionPaths.Login, Credentials(email));
        signIn.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWithPasskey, Case.Sensitive);
        return browser;
    }

    // What the script of the page does: posts for the options with the antiforgery token of the form.
    private static async Task<string> OptionsAsync(HttpClient browser, string page)
    {
        var (status, body, token) = await IdentityServer.GetPageAsync(browser, page);
        status.ShouldBe(HttpStatusCode.OK, body);
        using var request = new HttpRequestMessage(HttpMethod.Post, page + "?handler=Options");
        request.Headers.Add("RequestVerificationToken", token.ShouldNotBeNull());
        using var response = await browser.SendAsync(request, TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/json");
        return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
    }

    private static Task<HttpResponseMessage> AnswerAsync(HttpClient browser, string credentialJson, string page = SessionPaths.LoginWithPasskey) =>
        IdentityServer.SubmitAsync(browser, page, new Dictionary<string, string> { ["Credential"] = credentialJson });

    private static string WithAuthenticator(SoftwareAuthenticator authenticator, Action<SoftwareAuthenticator> change, string options)
    {
        var (origin, verifies) = (authenticator.Origin, authenticator.VerifiesUser);
        change(authenticator);
        try
        {
            return authenticator.Get(options);
        }
        finally
        {
            (authenticator.Origin, authenticator.VerifiesUser) = (origin, verifies);
        }
    }

    private static async Task ShouldGetTokensWithAsync(HttpClient browser, IdentityServer server, params string[] methods)
    {
        var client = server.Bff();
        var callback = await IdentityServer.AuthorizeAsync(browser, client);
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"]);
        tokens.Error.ShouldBeNull(tokens.ErrorDescription);
        IdentityServer.Read(tokens.AccessToken!).Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value)
            .ShouldBe(methods, ignoreOrder: true);
    }

    private static HttpClient Browser(IdentityServer server, string origin) => server.Factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri(origin),
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    private static Dictionary<string, string> Credentials(string email) => new() { ["Input.Email"] = email, ["Input.Password"] = Password };

    private static string Body(string page) => System.Net.WebUtility.HtmlDecode(page);

    // Fails the save of new recovery codes while armed (codes pending in the context, factor still off), as a concurrent write to the account would.
    private sealed class RefuseRecoveryCodesWhileArmed : IUserValidator<JornadaUser>
    {
        public bool Armed { get; set; }

        public async Task<IdentityResult> ValidateAsync(UserManager<JornadaUser> manager, JornadaUser user) =>
            Armed && !user.TwoFactorEnabled && await manager.CountRecoveryCodesAsync(user) > 0
                ? IdentityResult.Failed(manager.ErrorDescriber.ConcurrencyFailure())
                : IdentityResult.Success;
    }

    [GeneratedRegex("<li><code>([A-Za-z0-9-]+)</code></li>")]
    private static partial Regex RecoveryCodePattern();

    [GeneratedRegex("<code id=\"key\">([a-z0-9 ]+)</code>")]
    private static partial Regex KeyPattern();
}
