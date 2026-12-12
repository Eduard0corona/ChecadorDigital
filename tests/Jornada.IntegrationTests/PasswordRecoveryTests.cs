extern alias Identity;

using System.Net;
using Identity::Jornada.Identity;
using Identity::Jornada.Identity.Oidc;
using Identity::Jornada.Identity.Pages.Account;
using Identity::Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// "¿Olvidaste tu contraseña?" (UX-130; BLK-F0-006 part 2c): the same answer for any address (SEC-027), a one-hour link that works once, the new password
/// checked like any other (SEC-023), and every session and refresh family of the account closed by it (SEC-026). Real host, real SQL.
/// </summary>
public sealed class PasswordRecoveryTests(SqlServerFixture sql)
{
    private const string Password = "Correcaminos-del-2026";
    private const string NewPassword = "Una-frase-larga-y-nueva-2027";
    private static readonly Guid Tenant = TestDatabase.TenantA.Value;

    [Fact]
    public async Task SEC_027_the_same_answer_for_any_address_and_a_link_only_for_an_active_account_with_a_password()
    {
        var mail = new CapturingEmailSender();
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<IIdentityEmailSender>(mail));
        await server.CreateUserAsync(email: "ana@example.test", password: Password);
        await server.CreateUserAsync(UserStatus.Disabled, email: "beto@example.test", password: Password);
        await server.CreateUserAsync(email: "invitada@example.test");

        var answers = new List<string>();
        foreach (var email in new[] { "ana@example.test", "nadie@example.test", "beto@example.test", "invitada@example.test" })
        {
            using var browser = server.CreateBrowser();
            using var response = await IdentityServer.SubmitAsync(browser, SessionPaths.ForgotPassword, new Dictionary<string, string> { ["Input.Email"] = email });
            response.StatusCode.ShouldBe(HttpStatusCode.OK, email);
            answers.Add(Status(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)));
        }

        answers.Distinct().Count().ShouldBe(1, "the page never tells whether the account exists");
        answers[0].ShouldStartWith("Si hay una cuenta con ese correo, te enviamos un enlace", Case.Sensitive, "and that answer is the confirmation, not an empty page");
        mail.Sent.Select(static message => message.Email).ShouldBe(["ana@example.test"], "only an active account with a password gets a link");
        var link = mail.Sent.Single().Link;
        link.AbsolutePath.ShouldBe(SessionPaths.ResetPassword);
        QueryHelpers.ParseQuery(link.Query).Keys.ShouldBe(["userId", "code"], ignoreOrder: true);
        server.Factory.Services.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value.TokenLifespan
            .ShouldBe(IdentityServerSetup.PasswordResetLinkLifetime, "the link lives one hour");
    }

    [Fact]
    public async Task SEC_026_a_new_password_from_the_link_closes_every_session_and_refresh_family_and_the_link_works_once()
    {
        var mail = new CapturingEmailSender();
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<IIdentityEmailSender>(mail));
        var user = await server.CreateUserAsync(email: "ana@example.test", password: Password);
        await server.AddMembershipAsync(user, Tenant);
        using var device = server.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(device, server.Bff(), user);

        using (var browser = server.CreateBrowser())
        {
            using var asked = await IdentityServer.SubmitAsync(browser, SessionPaths.ForgotPassword, new Dictionary<string, string> { ["Input.Email"] = "ana@example.test" });
        }

        var reset = mail.Sent.Single().Link.PathAndQuery;
        using var page = server.CreateBrowser();
        foreach (var (password, confirmation, expected) in new[]
        {
            ("contraseña1", "contraseña1", "apareció en filtraciones"),
            ("corta", "corta", "al menos 8 caracteres"),
            (NewPassword, NewPassword + "x", "no coinciden"),
        })
        {
            using var refused = await IdentityServer.SubmitAsync(page, reset, Passwords(password, confirmation));
            Feedback(await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain(expected, Case.Insensitive, password);
            (await PasswordOfAsync(server, user, Password)).ShouldBeTrue("nothing changed yet");
        }

        using (var saved = await IdentityServer.SubmitAsync(page, reset, Passwords(NewPassword, NewPassword)))
        {
            System.Net.WebUtility.HtmlDecode(await saved.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("ya puedes entrar con tu contraseña nueva");
        }

        (await PasswordOfAsync(server, user, NewPassword)).ShouldBeTrue();
        (await PasswordOfAsync(server, user, Password)).ShouldBeFalse();
        using (var authorize = await page.GetAsync(IdentityServer.AuthorizeUrl(server.Bff()), TestContext.Current.CancellationToken))
        {
            authorize.Headers.Location.ShouldNotBeNull().AbsolutePath.ShouldBe(SessionPaths.Login, "the link opens no session: the person signs in again, second factor included");
        }

        (await IdentityServer.RefreshAsync(device, server.Bff(), tokens.RefreshToken!)).Error.ShouldBe("invalid_grant", "a refresh token issued before the new password stops");

        using (var again = await IdentityServer.SubmitAsync(page, reset, Passwords(NewPassword + "-otra", NewPassword + "-otra")))
        {
            System.Net.WebUtility.HtmlDecode(await again.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
                .ShouldContain("El enlace no es válido o ya venció", Case.Sensitive, "the link works once");
        }

        using (var forged = await IdentityServer.SubmitAsync(page, SessionPaths.ResetPassword + "?userId=" + user + "&code=no-es-un-codigo", Passwords(NewPassword, NewPassword)))
        {
            System.Net.WebUtility.HtmlDecode(await forged.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("El enlace no es válido o ya venció");
        }

        // An identifier mangled by a mail client is an invalid link, never a server error.
        using var mangled = await IdentityServer.SubmitAsync(page, SessionPaths.ResetPassword + "?userId=abc&code=" + reset.Split("code=")[1], Passwords(NewPassword, NewPassword));
        mangled.StatusCode.ShouldBe(HttpStatusCode.OK);
        System.Net.WebUtility.HtmlDecode(await mangled.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("El enlace no es válido o ya venció");
    }

    [Fact]
    public async Task A_new_password_does_not_lift_a_lockout()
    {
        var mail = new CapturingEmailSender();
        await using var server = await IdentityServer.StartAsync(sql, services => services.AddSingleton<IIdentityEmailSender>(mail));
        var user = await server.CreateUserAsync(email: "ana@example.test", password: Password);
        await using (var scope = server.Factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
            var account = (await users.FindByIdAsync(user.ToString())).ShouldNotBeNull();
            (await users.SetLockoutEndDateAsync(account, TimeProvider.System.GetUtcNow().AddMinutes(5))).Succeeded.ShouldBeTrue();
        }

        using var browser = server.CreateBrowser();
        using (await IdentityServer.SubmitAsync(browser, SessionPaths.ForgotPassword, new Dictionary<string, string> { ["Input.Email"] = "ana@example.test" }))
        {
        }

        using var saved = await IdentityServer.SubmitAsync(browser, mail.Sent.Single().Link.PathAndQuery, Passwords(NewPassword, NewPassword));

        System.Net.WebUtility.HtmlDecode(await saved.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldContain("ya puedes entrar con tu contraseña nueva");
        (await server.LockoutEndAsync(user)).ShouldNotBeNull().ShouldBeGreaterThan(TimeProvider.System.GetUtcNow(), "SEC-027: the lockout runs its course");
    }

    [Fact]
    public async Task The_link_starts_with_the_configured_origin_never_with_the_host_the_request_names()
    {
        var mail = new CapturingEmailSender();
        await using var server = await IdentityServer.StartAsync(
            sql,
            services => services.AddSingleton<IIdentityEmailSender>(mail),
            new Dictionary<string, string?> { [IdentityServerSetup.IssuerKey] = "https://id.jornada.test/" });
        await server.CreateUserAsync(email: "ana@example.test", password: Password);

        // The request names another host (a forged Host header): a link to it would hand the token to whoever runs that site.
        using var forged = server.Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://atacante.example"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        using var response = await IdentityServer.SubmitAsync(forged, SessionPaths.ForgotPassword, new Dictionary<string, string> { ["Input.Email"] = "ana@example.test" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var link = mail.Sent.Single().Link;
        link.GetLeftPart(UriPartial.Authority).ShouldBe("https://id.jornada.test");
        link.AbsolutePath.ShouldBe(SessionPaths.ResetPassword);
    }

    [Fact]
    public async Task The_sign_in_page_links_to_the_recovery()
    {
        await using var server = await IdentityServer.StartAsync(sql);
        using var browser = server.CreateBrowser();

        var (_, page, _) = await IdentityServer.GetPageAsync(browser, SessionPaths.Login);

        page.ShouldContain($"href=\"{SessionPaths.ForgotPassword}\"");
        page.ShouldContain("¿Olvidaste tu contraseña?");
    }

    private static Dictionary<string, string> Passwords(string password, string confirmation) =>
        new() { ["Input.Password"] = password, ["Input.Confirmation"] = confirmation };

    // What the page says about the form (the alert and the messages of the fields), not the hints it always shows.
    private static string Feedback(string page) => System.Net.WebUtility.HtmlDecode(string.Concat(
        System.Text.RegularExpressions.Regex.Matches(page, "<div class=\"alert\" role=\"alert\">(.*?)</div>|<span class=\"[^\"]*field-validation-error[^\"]*\"[^>]*>(.*?)</span>", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(static match => match.Groups[1].Value + match.Groups[2].Value)));

    private static string Status(string page) =>
        System.Text.RegularExpressions.Regex.Match(page, "<p role=\"status\">(.*?)</p>", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;

    private static async Task<bool> PasswordOfAsync(IdentityServer server, Guid userId, string password)
    {
        await using var scope = server.Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<JornadaUser>>();
        return await users.CheckPasswordAsync((await users.FindByIdAsync(userId.ToString())).ShouldNotBeNull(), password);
    }
}
