using Jornada.Identity.Oidc;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// Enrolment of a passkey as the second factor (SEC-024: TOTP or passkeys), the alternative to the authenticator app for an account that must have a second
/// factor and has none. A valid new passkey turns the factor on, shows ten recovery codes once and opens the session with <c>amr</c> = <c>pwd</c>,
/// <c>pop</c>, <c>mfa</c>. Like the enrolment of the app, it never replaces a factor: an account that has one is sent to the second step.
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class EnrollPasskeyModel(UserManager<JornadaUser> users, PendingSignIn pending, PasskeyCeremonies passkeys, SessionSignIn session)
    : PageModel
{
    public const string FailedMessage = "No pudimos registrar la llave de acceso. Inténtalo de nuevo o usa una app autenticadora.";

    private const int RecoveryCodeCount = 10;

    // Where Identity keeps the key of the authenticator app (UserStoreBase: the internal provider and the token name it reads in GetAuthenticatorKeyAsync).
    private const string AuthenticatorKeyProvider = "[AspNetUserStore]";
    private const string AuthenticatorKeyName = "AuthenticatorKey";

    [BindProperty]
    public string? Credential { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public IReadOnlyList<string>? RecoveryCodes { get; private set; }

    public string ContinueUrl => SessionUrls.LocalOrHome(Url, ReturnUrl);

    public string OptionsUrl => Url.Page("/Account/EnrollPasskey", "Options")!;

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await PendingUserAsync().ConfigureAwait(false) switch
    {
        null => RedirectToPage("./Login", new { ReturnUrl }),
        var user when await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false) => RedirectToPage(
            await SecondStep.PageForAsync(users, user).ConfigureAwait(false), new { ReturnUrl }),
        _ => Page(),
    };

    /// <summary>The options of <c>navigator.credentials.create()</c>, as JSON, for the script of the page.</summary>
    public async Task<IActionResult> OnPostOptionsAsync() =>
        await PendingUserAsync().ConfigureAwait(false) is { } user && !await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false)
            ? Content(await passkeys.CreationOptionsAsync(HttpContext, user).ConfigureAwait(false), "application/json")
            : BadRequest();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await PendingUserAsync().ConfigureAwait(false) is not { } user)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        if (await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            return RedirectToPage(await SecondStep.PageForAsync(users, user).ConfigureAwait(false), new { ReturnUrl });
        }

        if (await users.IsLockedOutAsync(user).ConfigureAwait(false)
            || string.IsNullOrEmpty(Credential)
            || await passkeys.AttestAsync(HttpContext, user, Credential).ConfigureAwait(false) is not { } passkey)
        {
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            Error = FailedMessage;
            return Page();
        }

        // The passkey and the codes first, then the factor (as with the app): if any save fails the factor stays off, the next sign-in enrols again and no
        // session opens. A passkey saved before a failed save never becomes a factor: the next sign-in that leads to an enrolment removes it, and so does
        // every enrolment right before the factor turns on (EnrolmentPasskeys), keeping only the one of this request. The key of the app that the sign-in
        // prepared and nobody confirmed is removed too: otherwise anyone who saw it (and knows the password) would pass the second step with its codes.
        var saved = await users.AddOrUpdatePasskeyAsync(user, passkey).ConfigureAwait(false);
        var recoveryCodes = saved.Succeeded && await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount).ConfigureAwait(false) is { } generated
            ? generated.ToList()
            : [];
        if (recoveryCodes.Count == 0
            || !(await users.RemoveAuthenticationTokenAsync(user, AuthenticatorKeyProvider, AuthenticatorKeyName).ConfigureAwait(false)).Succeeded
            || !(await EnrolmentPasskeys.RemoveAllExceptAsync(users, user, keep: passkey).ConfigureAwait(false)).Succeeded
            || !(await users.SetTwoFactorEnabledAsync(user, enabled: true).ConfigureAwait(false)).Succeeded)
        {
            Error = EnrollAuthenticatorModel.NotSavedMessage;
            return Page();
        }

        RecoveryCodes = recoveryCodes;
        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        await session.SignInAsync(user, "pwd", "pop", "mfa").ConfigureAwait(false);
        return Page();
    }

    private async Task<JornadaUser?> PendingUserAsync() =>
        await pending.UserAsync(HttpContext).ConfigureAwait(false) is { Status: UserStatus.Active } user ? user : null;
}
