using System.ComponentModel.DataAnnotations;
using Jornada.Identity.Oidc;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// A recovery code instead of the authenticator app (lost phone): consumed on use, a wrong one counts as a failed attempt of the account (SEC-027). The
/// session opens with <c>amr</c> = <c>pwd</c>, <c>otp</c>, <c>mfa</c>: a recovery code is a one-time password of the account.
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class LoginWithRecoveryCodeModel(UserManager<JornadaUser> users, SignInManager<JornadaUser> signInManager, SessionSignIn session) : PageModel
{
    public const string FailedMessage =
        "El código no es válido o ya se usó. Después de varios intentos fallidos la cuenta se bloquea unos minutos; espera e intenta de nuevo.";

    [BindProperty]
    public CodeInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync() =>
        await signInManager.GetTwoFactorAuthenticationUserAsync().ConfigureAwait(false) is null ? RedirectToPage("./Login", new { ReturnUrl }) : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await signInManager.GetTwoFactorAuthenticationUserAsync().ConfigureAwait(false);
        if (user is null)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (await users.IsLockedOutAsync(user).ConfigureAwait(false)
            || user.Status != UserStatus.Active
            || !await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false)
            || !(await users.RedeemTwoFactorRecoveryCodeAsync(user, Input.Code).ConfigureAwait(false)).Succeeded)
        {
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            Error = FailedMessage;
            return Page();
        }

        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        await session.SignInAsync(user, "pwd", "otp", "mfa").ConfigureAwait(false);
        return LocalRedirect(SessionUrls.LocalOrHome(Url, ReturnUrl));
    }

    /// <summary>The field of the form.</summary>
    public sealed class CodeInput
    {
        [Required(ErrorMessage = "Escribe uno de tus códigos de recuperación.")]
        [StringLength(32, ErrorMessage = "Escribe uno de tus códigos de recuperación.")]
        [Display(Name = "Código de recuperación")]
        public string Code { get; set; } = string.Empty;
    }
}
