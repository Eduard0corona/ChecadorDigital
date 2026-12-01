using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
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
/// Enrolment of the authenticator app (SEC-024 CA: "se le obliga a enrolar antes de acceder"): reached after a right password when the account must have a
/// second factor and has none. A valid code turns the factor on, shows ten recovery codes once and opens the session with <c>amr</c> = <c>pwd</c>,
/// <c>otp</c>, <c>mfa</c>. An account that already has a factor is sent to the second step instead: the enrolment never replaces a factor.
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class EnrollAuthenticatorModel(
    UserManager<JornadaUser> users,
    PendingSignIn pending,
    SessionSignIn session,
    AuthenticatorCodes codes,
    UrlEncoder urlEncoder) : PageModel
{
    public const string FailedMessage = "El código no es válido. Revisa que la hora de tu teléfono sea automática e intenta con el código nuevo.";

    public const string NotSavedMessage = "No pudimos guardar la verificación en dos pasos. Vuelve a iniciar sesión e inténtalo de nuevo.";

    private const int RecoveryCodeCount = 10;

    [BindProperty]
    public CodeInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string FormattedKey { get; private set; } = string.Empty;

    public string AuthenticatorUri { get; private set; } = string.Empty;

    public IReadOnlyList<string>? RecoveryCodes { get; private set; }

    public string ContinueUrl => SessionUrls.LocalOrHome(Url, ReturnUrl);

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PendingUserAsync().ConfigureAwait(false) is not { } user)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        if (await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            return RedirectToPage(await SecondStep.PageForAsync(users, user).ConfigureAwait(false), new { ReturnUrl });
        }

        await LoadKeyAsync(user).ConfigureAwait(false);
        return Page();
    }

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

        await LoadKeyAsync(user).ConfigureAwait(false);
        if (!ModelState.IsValid)
        {
            return Page();
        }

        if (await users.IsLockedOutAsync(user).ConfigureAwait(false) || !await codes.VerifyAsync(user, Input.Code).ConfigureAwait(false))
        {
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            Error = FailedMessage;
            return Page();
        }

        // The codes first, then the factor: if either save fails the factor stays off, the next sign-in enrols again and no session opens. Any passkey
        // left by an earlier enrolment goes right before the factor turns on (EnrolmentPasskeys) (a session with
        // mfa over a factor still off, or a factor on without the codes the page promised, would leave the account without recovery). Codes saved before
        // a failed factor were never shown and are useless: a recovery code needs the factor on, and the next enrolment replaces them.
        var recoveryCodes = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount).ConfigureAwait(false) is { } generated
            ? generated.ToList()
            : [];
        if (recoveryCodes.Count == 0
            || !(await EnrolmentPasskeys.RemoveAllExceptAsync(users, user).ConfigureAwait(false)).Succeeded
            || !(await users.SetTwoFactorEnabledAsync(user, enabled: true).ConfigureAwait(false)).Succeeded)
        {
            Error = NotSavedMessage;
            return Page();
        }

        RecoveryCodes = recoveryCodes;
        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        await session.SignInAsync(user, "pwd", "otp", "mfa").ConfigureAwait(false);
        return Page();
    }

    // The account of a pending sign-in still bound to the current stamp: a new key (another enrolment) ends the older pending sign-ins.
    private async Task<JornadaUser?> PendingUserAsync() =>
        await pending.UserAsync(HttpContext).ConfigureAwait(false) is { Status: UserStatus.Active } user ? user : null;

    // The key of the app: a new one for every sign-in that leads here (Login), kept while that pending sign-in lasts (the person may scan it and reload).
    private async Task LoadKeyAsync(JornadaUser user)
    {
        var key = await users.GetAuthenticatorKeyAsync(user).ConfigureAwait(false);
        if (string.IsNullOrEmpty(key))
        {
            await users.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
            key = await users.GetAuthenticatorKeyAsync(user).ConfigureAwait(false) ?? string.Empty;
        }

        FormattedKey = string.Join(' ', key.Chunk(4).Select(static chunk => new string(chunk))).ToLowerInvariant();
        var account = await users.GetEmailAsync(user).ConfigureAwait(false) ?? await users.GetUserNameAsync(user).ConfigureAwait(false);
        AuthenticatorUri = $"otpauth://totp/{urlEncoder.Encode("Jornada")}:{urlEncoder.Encode(account ?? string.Empty)}?secret={key}&issuer={urlEncoder.Encode("Jornada")}&digits=6";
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
