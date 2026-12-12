extern alias Identity;

using System.Net;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Pages;
using Identity::Jornada.Identity.Pages.Account;
using Identity::Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// Sign-in with a code by e-mail or SMS (UX-130, workers; BLK-F0-006 part 2d): the same answer for any identifier (SEC-027), 6 digits that live 5 minutes
/// and allow 5 attempts, another code after 60 seconds, the lockout of the account, and the session with <c>amr</c> = <c>email</c> or <c>sms</c>. Real
/// host, real SQL.
/// </summary>
public sealed class CodeSignInTests(SqlServerFixture sql)
{
    private const string Password = "Correcaminos-del-2026";
    private static readonly Guid Tenant = TestDatabase.TenantA.Value;

    [Fact]
    public async Task SEC_027_the_same_answer_for_any_identifier_and_a_code_only_for_an_account_that_may_use_one()
    {
        var (mail, sms, mfa) = (new CapturingEmailSender(), new CapturingSmsSender(), new MfaRequiredForStaff());
        await using var server = await StartAsync(mail, sms, mfa);
        await server.CreateUserAsync(email: "lupita@example.test", confirmed: true);
        await server.CreateUserAsync(phoneNumber: "+525512345678", confirmed: true);
        await server.CreateUserAsync(UserStatus.Disabled, email: "baja@example.test", confirmed: true);
        var withFactor = await server.CreateUserAsync(email: "factor@example.test", password: Password, confirmed: true);
        await server.EnableAuthenticatorAsync(withFactor);
        mfa.Staff[await server.CreateUserAsync(email: "rh@example.test", password: Password, confirmed: true)] = true;
        var locked = await server.CreateUserAsync(email: "bloqueada@example.test", confirmed: true);
        await LockAsync(server, locked);

        // Typed by HR and never proven (a wrong digit would hand the account to the owner of that number): no code until the activation confirms it.
        await server.CreateUserAsync(email: "sinconfirmar@example.test", phoneNumber: "+525511112222");

        var pages = new List<string>();
        foreach (var identifier in new[]
        {
            "lupita@example.test", "LUPITA@EXAMPLE.TEST", "55 1234 5678", "nadie@example.test", "55 8765 4321", "baja@example.test", "factor@example.test",
            "rh@example.test", "bloqueada@example.test", "sinconfirmar@example.test", "55 1111 2222",
        })
        {
            using var browser = server.CreateBrowser();
            using var asked = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithCode, Identifier(identifier));
            asked.StatusCode.ShouldBe(HttpStatusCode.Redirect, identifier);
            asked.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.EnterCode, Case.Sensitive, identifier);
            var (status, page, _) = await IdentityServer.GetPageAsync(browser, asked.Headers.Location!.OriginalString);
            status.ShouldBe(HttpStatusCode.OK, identifier);
            pages.Add(System.Text.RegularExpressions.Regex.Replace(page, "value=\"[^\"]+\"", string.Empty));
        }

        pages.Distinct().Count().ShouldBe(1, "the next page never tells whether the account exists or may use a code");
        mail.Codes.Select(static sent => sent.Email).ShouldBe(["lupita@example.test"], "one code: the account got one less than a minute ago when asked again");
        sms.Codes.Select(static sent => sent.PhoneNumber).ShouldBe(["+525512345678"], "the number as typed, normalized to E.164");
        mail.Codes.Concat(sms.Codes).ShouldAllBe(static sent => sent.Code.Length == 6 && sent.Code.All(char.IsAsciiDigit));
    }

    [Theory]
    [InlineData("lupita@example.test", "email")]
    [InlineData("55-1234-5678", "sms")]
    public async Task A_code_signs_in_once_and_the_tokens_say_how(string identifier, string method)
    {
        var (mail, sms) = (new CapturingEmailSender(), new CapturingSmsSender());
        await using var server = await StartAsync(mail, sms, new MfaRequiredForStaff());
        var user = await server.CreateUserAsync(email: "lupita@example.test", phoneNumber: "+525512345678", confirmed: true);
        await server.AddMembershipAsync(user, Tenant);
        var client = IdentityServer.Mobile();
        using var browser = server.CreateBrowser();

        using (var authorize = await browser.GetAsync(IdentityServer.AuthorizeUrl(client), TestContext.Current.CancellationToken))
        {
            authorize.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "no session yet");
        }

        var returnUrl = IdentityServer.AuthorizeUrl(client);
        using (var asked = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithCode + "?ReturnUrl=" + Uri.EscapeDataString(returnUrl), Identifier(identifier)))
        {
            asked.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.EnterCode, Case.Sensitive);
        }

        // Another browser asks for the same account within the minute: no new code, so both hold the same one.
        using var other = server.CreateBrowser();
        using (await IdentityServer.SubmitAsync(other, SessionPaths.LoginWithCode, Identifier(identifier)))
        {
        }

        var code = method == "sms" ? sms.Codes.Single().Code : mail.Codes.Single().Code;
        var enterCode = SessionPaths.EnterCode + "?ReturnUrl=" + Uri.EscapeDataString(returnUrl);
        using (var entered = await IdentityServer.SubmitAsync(browser, enterCode, Code(code[..3] + " " + code[3..])))
        {
            entered.StatusCode.ShouldBe(HttpStatusCode.Redirect, "pasting with a space is allowed");
            entered.Headers.Location.ShouldNotBeNull().OriginalString.ShouldBe(returnUrl);
        }

        var callback = await IdentityServer.AuthorizeAsync(browser, client);
        var tokens = await IdentityServer.ExchangeCodeAsync(browser, client, callback["code"]);
        tokens.Error.ShouldBeNull(tokens.ErrorDescription);
        var accessToken = IdentityServer.Read(tokens.AccessToken!);
        accessToken.Claims.Where(static claim => claim.Type == "amr").Select(static claim => claim.Value).ShouldBe([method]);
        accessToken.GetClaim("sub").Value.ShouldBe(user.ToString());

        // The code is spent: the same code in the other browser opens nothing.
        mail.Codes.Concat(sms.Codes).Count().ShouldBe(1);
        using var replayed = await IdentityServer.SubmitAsync(other, SessionPaths.EnterCode, Code(code));
        Body(await replayed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnterCodeModel.FailedMessage);
    }

    [Fact]
    public async Task SEC_027_a_code_works_for_five_minutes_and_five_attempts_and_not_beyond()
    {
        // A whole second: the time of a code is kept in seconds, so the edge of the 5 minutes falls exactly where the test puts it.
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(TimeProvider.System.GetUtcNow().ToUnixTimeSeconds()));
        var mail = new CapturingEmailSender();
        await using var server = await StartAsync(mail, new CapturingSmsSender(), new MfaRequiredForStaff(), services =>
        {
            services.AddSingleton<TimeProvider>(clock);

            // The lockout of the account would stop the attempts first: this test is about the limits of each code.
            services.Configure<IdentityOptions>(static options => options.Lockout.MaxFailedAccessAttempts = 100);
        });
        await server.CreateUserAsync(email: "lupita@example.test", confirmed: true);

        // SEC-027 in its own numbers, not in the constants of the code: a code lives 5 minutes and allows 5 attempts.
        var lifetime = TimeSpan.FromMinutes(5);
        const int attempts = 5;

        // Still good two seconds before the end of its 5 minutes (an SMS that arrives late still works).
        using (var browser = server.CreateBrowser())
        {
            await AskAsync(browser);
            clock.Advance(lifetime - TimeSpan.FromSeconds(2));
            using var late = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode, Code(mail.Codes[^1].Code));
            late.StatusCode.ShouldBe(HttpStatusCode.Redirect, "a code lives 5 minutes");
        }

        // The fifth attempt is still an attempt: four wrong codes and then the right one.
        using (var browser = server.CreateBrowser())
        {
            await AskAsync(browser);
            var code = mail.Codes[^1].Code;
            for (var attempt = 1; attempt < attempts; attempt++)
            {
                await FailAsync(browser, WrongFor(code));
            }

            using var fifth = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode, Code(code));
            fifth.StatusCode.ShouldBe(HttpStatusCode.Redirect, "5 attempts per code");
        }

        // Exactly at the end of the 5 minutes it is void, and after five wrong attempts the right one is void too.
        using (var browser = server.CreateBrowser())
        {
            await AskAsync(browser);
            clock.Advance(lifetime);
            await FailAsync(browser, mail.Codes[^1].Code);

            using (var resent = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode + "?handler=Resend", new Dictionary<string, string>()))
            {
                Body(await resent.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnterCodeModel.ResentMessage);
            }

            var code = mail.Codes[^1].Code;
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                await FailAsync(browser, WrongFor(code));
            }

            await FailAsync(browser, code);

            // The pending sign-in itself ends: the person starts again from "Correo o celular".
            clock.Advance(PendingCodeSignIn.Lifetime);
            using var ended = await browser.GetAsync(SessionPaths.EnterCode, TestContext.Current.CancellationToken);
            ended.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWithCode, Case.Sensitive);
        }

        mail.Codes.Count.ShouldBe(4);

        static async Task AskAsync(HttpClient browser)
        {
            using var asked = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithCode, Identifier("lupita@example.test"));
            asked.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        }

        static async Task FailAsync(HttpClient browser, string code)
        {
            using var failed = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode, Code(code));
            failed.StatusCode.ShouldBe(HttpStatusCode.OK);
            Body(await failed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnterCodeModel.FailedMessage);
        }

        static string WrongFor(string code) =>
            ((int.Parse(code, System.Globalization.CultureInfo.InvariantCulture) + 1) % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task Of_two_requests_that_read_the_code_at_once_only_the_first_counts_and_the_second_is_refused_even_with_the_right_code()
    {
        var mail = new CapturingEmailSender();
        await using var server = await StartAsync(mail, new CapturingSmsSender(), new MfaRequiredForStaff());
        var userId = await server.CreateUserAsync(email: "lupita@example.test", confirmed: true);
        using (var browser = server.CreateBrowser())
        using (await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithCode, Identifier("lupita@example.test")))
        {
        }

        var code = mail.Codes.Single().Code;

        // Two requests read the account at once; the first saves its attempt, and the second, even with the right code, is refused: only a request whose
        // attempt was saved can succeed, so a burst of parallel guesses gets no more chances than the attempts it saved.
        await using var first = server.Factory.Services.CreateAsyncScope();
        await using var second = server.Factory.Services.CreateAsyncScope();
        var firstUsers = first.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var secondUsers = second.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var asFirst = (await firstUsers.FindByIdAsync(userId.ToString())).ShouldNotBeNull();
        var asSecond = (await secondUsers.FindByIdAsync(userId.ToString())).ShouldNotBeNull();
        var firstCodes = first.ServiceProvider.GetRequiredService<SignInCodes>();
        var secondCodes = second.ServiceProvider.GetRequiredService<SignInCodes>();
        await firstCodes.CurrentAsync(asFirst);
        await secondCodes.CurrentAsync(asSecond);

        (await firstCodes.VerifyAsync(asFirst, code == "000000" ? "111111" : "000000")).ShouldBeNull();
        (await secondCodes.VerifyAsync(asSecond, code)).ShouldBeNull("its attempt could not be saved: another request got ahead");

        await using var fresh = server.Factory.Services.CreateAsyncScope();
        var account = (await fresh.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>().FindByIdAsync(userId.ToString())).ShouldNotBeNull();
        (await fresh.ServiceProvider.GetRequiredService<SignInCodes>().CurrentAsync(account)).ShouldNotBeNull().Attempts
            .ShouldBe(1, "one attempt saved; the refused request left no trace and the code is still alive");
    }

    [Fact]
    public async Task SEC_027_five_wrong_codes_lock_the_account_and_twenty_in_a_minute_get_429()
    {
        var mail = new CapturingEmailSender();
        await using var server = await StartAsync(mail, new CapturingSmsSender(), new MfaRequiredForStaff());
        var user = await server.CreateUserAsync(email: "lupita@example.test", confirmed: true);
        using var browser = server.CreateBrowser();
        using (await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithCode, Identifier("lupita@example.test")))
        {
        }

        // SEC-027 in its own numbers, not in the constants of the code: 5 failures lock the account, 20 attempts a minute get 429.
        const int beforeLockout = 5;
        const int perMinute = 20;
        var code = mail.Codes.Single().Code;
        var wrong = code == "000000" ? "111111" : "000000";
        for (var attempt = 1; attempt <= perMinute; attempt++)
        {
            using var failed = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode, Code(wrong));
            failed.StatusCode.ShouldBe(HttpStatusCode.OK, "attempt " + attempt);
            if (attempt < beforeLockout)
            {
                (await server.LockoutEndAsync(user)).ShouldBeNull("no lockout before the fifth failure: attempt " + attempt);
            }
            else if (attempt == beforeLockout)
            {
                (await server.LockoutEndAsync(user)).ShouldNotBeNull("SEC-027: five failed codes lock the account");
            }
        }

        using var next = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode, Code(code));
        next.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests, "SEC-027 CA: 20 failed codes in a minute, the next attempt gets 429");
    }

    [Fact]
    public async Task Another_code_comes_only_a_minute_after_the_last_and_replaces_it()
    {
        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        var sms = new CapturingSmsSender();
        await using var server = await StartAsync(new CapturingEmailSender(), sms, new MfaRequiredForStaff(), services => services.AddSingleton<TimeProvider>(clock));
        var user = await server.CreateUserAsync(phoneNumber: "+525512345678", confirmed: true);
        await server.AddMembershipAsync(user, Tenant);
        using var browser = server.CreateBrowser();
        using (await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithCode, Identifier("+52 1 55 1234 5678")))
        {
        }

        var first = sms.Codes.Single().Code;
        using (var tooSoon = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode + "?handler=Resend", new Dictionary<string, string>()))
        {
            Body(await tooSoon.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnterCodeModel.TooSoonMessage);
        }

        // Another browser cannot ask the account for more codes either (SMS cost and spam), and its answer is the usual one.
        using (var otherBrowser = server.CreateBrowser())
        using (var other = await IdentityServer.SubmitAsync(otherBrowser, SessionPaths.LoginWithCode, Identifier("5512345678")))
        {
            other.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.EnterCode, Case.Sensitive);
        }

        sms.Codes.Count.ShouldBe(1, "at most one code a minute per account");

        clock.Advance(SignInCodes.ResendInterval);
        using (await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode + "?handler=Resend", new Dictionary<string, string>()))
        {
        }

        sms.Codes.Count.ShouldBe(2);
        using (var old = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode, Code(first)))
        {
            Body(await old.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(EnterCodeModel.FailedMessage, Case.Sensitive, "the new code replaces it");
        }

        using var entered = await IdentityServer.SubmitAsync(browser, SessionPaths.EnterCode, Code(sms.Codes[^1].Code));
        entered.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await IdentityServer.AuthorizeAsync(browser, IdentityServer.Mobile())).ShouldContainKey("code");
    }

    [Fact]
    public async Task Without_a_pending_sign_in_the_code_page_starts_over()
    {
        await using var server = await StartAsync(new CapturingEmailSender(), new CapturingSmsSender(), new MfaRequiredForStaff());
        using var browser = server.CreateBrowser();

        using var page = await browser.GetAsync(SessionPaths.EnterCode, TestContext.Current.CancellationToken);

        page.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        page.Headers.Location.ShouldNotBeNull().OriginalString.ShouldStartWith(SessionPaths.LoginWithCode, Case.Sensitive);
    }

    [Fact]
    public async Task A_text_that_is_neither_an_email_nor_a_mobile_number_is_refused_and_the_sign_in_page_links_to_the_code()
    {
        await using var server = await StartAsync(new CapturingEmailSender(), new CapturingSmsSender(), new MfaRequiredForStaff());
        using var browser = server.CreateBrowser();

        foreach (var typed in new[] { "lupita", "55 1234", "+52 55 1234 567x", "lupita@" })
        {
            using var refused = await IdentityServer.SubmitAsync(browser, SessionPaths.LoginWithCode, Identifier(typed));
            refused.StatusCode.ShouldBe(HttpStatusCode.OK, typed);
            Body(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(LoginWithCodeModel.InvalidIdentifierMessage, Case.Sensitive, typed);
        }

        var (_, login, _) = await IdentityServer.GetPageAsync(browser, SessionPaths.Login);
        login.ShouldContain($"href=\"{SessionPaths.LoginWithCode}\"");
    }

    [Theory]
    [InlineData("5512345678", "+525512345678")]
    [InlineData("55 1234 5678", "+525512345678")]
    [InlineData("(55) 1234-5678", "+525512345678")]
    [InlineData("+52 55 1234 5678", "+525512345678")]
    [InlineData("+52 1 55 1234 5678", "+525512345678")]
    [InlineData("+1 415 555 0100", "+14155550100")]
    [InlineData("551234567", null)]
    [InlineData("055 1234 5678", null)]
    [InlineData("+0 55 1234 5678", null)]
    [InlineData("+1234567", null)]
    [InlineData("+1234567890123456", null)]
    [InlineData("55١٢٣٤٥٦٧٨", null)]
    [InlineData("55 1234 5678 ext 2", null)]
    public void Mobile_numbers_are_normalized_to_e164(string typed, string? expected)
    {
        PhoneNumbers.TryNormalize(typed, out var e164).ShouldBe(expected is not null);
        e164.ShouldBe(expected);
    }

    [Fact]
    public async Task An_account_keeps_its_mobile_number_in_e164_and_no_other_account_has_it()
    {
        await using var server = await StartAsync(new CapturingEmailSender(), new CapturingSmsSender(), new MfaRequiredForStaff());
        await server.CreateUserAsync(phoneNumber: "+525512345678");
        await using var scope = server.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();

        foreach (var (phoneNumber, error) in new[]
        {
            ("+525512345678", UniquePhoneNumberValidator.DuplicatePhoneNumber.Code),
            ("5512345678", UniquePhoneNumberValidator.InvalidPhoneNumber.Code),
            ("+52 55 1234 5678", UniquePhoneNumberValidator.InvalidPhoneNumber.Code),
        })
        {
            var id = Guid.CreateVersion7();
            var result = await users.CreateAsync(new JornadaUser { Id = id, UserName = "u" + id.ToString("N"), DisplayName = "Persona", PhoneNumber = phoneNumber });
            result.Errors.Select(static failure => failure.Code).ShouldBe([error], phoneNumber);
        }
    }

    private async Task<IdentityServer> StartAsync(
        CapturingEmailSender mail, CapturingSmsSender sms, MfaRequiredForStaff mfa, Action<IServiceCollection>? configure = null) =>
        await IdentityServer.StartAsync(sql, services =>
        {
            services.AddSingleton<IIdentityEmailSender>(mail);
            services.AddSingleton<ISmsSender>(sms);
            services.AddSingleton<IMfaPolicy>(mfa);
            configure?.Invoke(services);
        });

    private static async Task LockAsync(IdentityServer server, Guid userId)
    {
        await using var scope = server.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        var user = (await users.FindByIdAsync(userId.ToString())).ShouldNotBeNull();
        (await users.SetLockoutEndDateAsync(user, TimeProvider.System.GetUtcNow().AddMinutes(5))).Succeeded.ShouldBeTrue();
    }

    private static Dictionary<string, string> Identifier(string identifier) => new() { ["Input.Identifier"] = identifier };

    private static Dictionary<string, string> Code(string code) => new() { ["Input.Code"] = code };

    private static string Body(string page) => System.Net.WebUtility.HtmlDecode(page);
}
