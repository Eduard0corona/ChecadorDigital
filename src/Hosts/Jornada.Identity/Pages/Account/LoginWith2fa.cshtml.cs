using System.ComponentModel.DataAnnotations;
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
/// The second factor after the password (SEC-024, UX-130): a code of the authenticator app. A wrong code counts as a failed attempt of the account (locked
/// after five, SEC-027) and gets the same generic message; a code already used is refused while it is still valid (no replay of an observed code). The
/// session is opened with <c>amr</c> = <c>pwd</c>, <c>otp</c>, <c>mfa</c> (RFC 8176). The codes are checked by <see cref="AuthenticatorCodes"/>.
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class LoginWith2faModel(UserManager<JornadaUser> users, PendingSignIn pending, SessionSignIn session, AuthenticatorCodes codes)
    : PageModel
{
    /// <summary>The message for any failed attempt.</summary>
    public const string FailedMessage =
        "El código no es válido. Después de varios intentos fallidos la cuenta se bloquea unos minutos; espera e intenta de nuevo.";

    [BindProperty]
    public CodeInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? Error { get; private set; }

    public bool HasCodeError => ModelState.TryGetValue(nameof(Input) + "." + nameof(CodeInput.Code), out var entry) && entry.Errors.Count > 0;

    /// <summary>Whether the account also has a passkey, for the link to it.</summary>
    public bool HasPasskey { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (await pending.UserAsync(HttpContext).ConfigureAwait(false) is not { } user)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        HasPasskey = (await users.GetPasskeysAsync(user).ConfigureAwait(false)).Count > 0;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await pending.UserAsync(HttpContext).ConfigureAwait(false);
        if (user is null)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        // A page shown again after a wrong code still offers the passkey: the method that resists phishing, right when the app fails.
        HasPasskey = (await users.GetPasskeysAsync(user).ConfigureAwait(false)).Count > 0;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        // An account still enrolling has a key but not the factor: it finishes the enrolment (recovery codes, new stamp), never signs in here.
        if (await users.IsLockedOutAsync(user).ConfigureAwait(false)
            || user.Status != UserStatus.Active
            || !await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            return Failed();
        }

        if (!await codes.VerifyAsync(user, Input.Code).ConfigureAwait(false))
        {
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            return Failed();
        }

        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        await session.SignInAsync(user, "pwd", "otp", "mfa").ConfigureAwait(false);
        return LocalRedirect(SessionUrls.LocalOrHome(Url, ReturnUrl));
    }

    private PageResult Failed()
    {
        Error = FailedMessage;
        return Page();
    }

    /// <summary>The field of the form.</summary>
    public sealed class CodeInput
    {
        [Required(ErrorMessage = "Escribe el código de 6 dígitos.")]
        [RegularExpression(@"^\s*\d{3}[\s-]?\d{3}\s*$", ErrorMessage = "Escribe los 6 dígitos del código.")]
        [Display(Name = "Código de verificación")]
        public string Code { get; set; } = string.Empty;
    }
}
