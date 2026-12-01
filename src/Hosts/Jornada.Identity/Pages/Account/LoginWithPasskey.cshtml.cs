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
/// The second factor with a passkey (SEC-024: TOTP or passkeys; UX-130): after the password, the browser asks the authenticator of the person (biometrics or
/// PIN: user verification required). A failed answer counts as a failed attempt of the account (locked after five, SEC-027). The session is opened with
/// <c>amr</c> = <c>pwd</c>, <c>pop</c>, <c>mfa</c> (RFC 8176: proof of possession of a key).
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class LoginWithPasskeyModel(UserManager<JornadaUser> users, PendingSignIn pending, PasskeyCeremonies passkeys, SessionSignIn session)
    : PageModel
{
    /// <summary>The message for any failed attempt.</summary>
    public const string FailedMessage =
        "No pudimos verificar tu llave de acceso. Inténtalo de nuevo o usa otro método; después de varios intentos fallidos la cuenta se bloquea unos minutos.";

    [BindProperty]
    public string? Credential { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? Error { get; private set; }

    /// <summary>Whether the account also has an authenticator app, for the link to its code.</summary>
    public bool HasAuthenticator { get; private set; }

    public string OptionsUrl => Url.Page("/Account/LoginWithPasskey", "Options")!;

    public async Task<IActionResult> OnGetAsync()
    {
        if (await SecondStepUserAsync().ConfigureAwait(false) is not { } user)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        await LoadAsync(user).ConfigureAwait(false);
        return Page();
    }

    /// <summary>The options of <c>navigator.credentials.get()</c>, as JSON, for the script of the page.</summary>
    public async Task<IActionResult> OnPostOptionsAsync() =>
        await SecondStepUserAsync().ConfigureAwait(false) is { } user
            ? Content(await passkeys.RequestOptionsAsync(HttpContext, user).ConfigureAwait(false), "application/json")
            : BadRequest();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await SecondStepUserAsync().ConfigureAwait(false) is not { } user)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        await LoadAsync(user).ConfigureAwait(false);
        if (await users.IsLockedOutAsync(user).ConfigureAwait(false)
            || string.IsNullOrEmpty(Credential)
            || await passkeys.AssertAsync(HttpContext, user, Credential).ConfigureAwait(false) is not { } passkey
            || !(await users.AddOrUpdatePasskeyAsync(user, passkey).ConfigureAwait(false)).Succeeded)
        {
            // The new signature counter is saved before the session opens, with the concurrency stamp of the account, or nothing opens.
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            Error = FailedMessage;
            return Page();
        }

        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        await session.SignInAsync(user, "pwd", "pop", "mfa").ConfigureAwait(false);
        return LocalRedirect(SessionUrls.LocalOrHome(Url, ReturnUrl));
    }

    // The account of a pending sign-in that has its second factor on and a passkey to answer with.
    private async Task<JornadaUser?> SecondStepUserAsync() =>
        await pending.UserAsync(HttpContext).ConfigureAwait(false) is { Status: UserStatus.Active } user
        && await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false)
        && (await users.GetPasskeysAsync(user).ConfigureAwait(false)).Count > 0
            ? user
            : null;

    private async Task LoadAsync(JornadaUser user) =>
        HasAuthenticator = !string.IsNullOrEmpty(await users.GetAuthenticatorKeyAsync(user).ConfigureAwait(false));
}
