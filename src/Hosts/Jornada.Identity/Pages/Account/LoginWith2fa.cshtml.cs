using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Jornada.Identity.Oidc;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// The second factor after the password (SEC-024, UX-130): a code of the authenticator app. A wrong code counts as a failed attempt of the account (locked
/// after five, SEC-027) and gets the same generic message; a code already used is refused while it is still valid (no replay of an observed code). The
/// session is opened with <c>amr</c> = <c>pwd</c>, <c>otp</c>, <c>mfa</c> (RFC 8176).
/// </summary>
internal sealed class LoginWith2faModel(UserManager<JornadaUser> users, SignInManager<JornadaUser> signInManager, SessionSignIn session, TimeProvider timeProvider)
    : PageModel
{
    /// <summary>The message for any failed attempt.</summary>
    public const string FailedMessage =
        "El código no es válido. Después de varios intentos fallidos la cuenta se bloquea unos minutos; espera e intenta de nuevo.";

    private const string LastCodeProvider = "Jornada";
    private const string LastCodeName = "LastAuthenticatorCode";

    // Identity accepts a code for a few 30-second steps around now; a used code is remembered at least that long.
    private static readonly TimeSpan CodeReuseWindow = TimeSpan.FromMinutes(5);

    [BindProperty]
    public CodeInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? Error { get; private set; }

    public bool HasCodeError => ModelState.TryGetValue(nameof(Input) + "." + nameof(CodeInput.Code), out var entry) && entry.Errors.Count > 0;

    public async Task<IActionResult> OnGetAsync() =>
        await signInManager.GetTwoFactorAuthenticationUserAsync().ConfigureAwait(false) is null
            ? RedirectToPage("./Login", new { ReturnUrl })
            : Page();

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

        if (await users.IsLockedOutAsync(user).ConfigureAwait(false) || user.Status != UserStatus.Active)
        {
            return Failed();
        }

        var code = new string([.. Input.Code.Where(char.IsAsciiDigit)]);
        var now = timeProvider.GetUtcNow();
        if (await WasUsedAsync(user, code, now).ConfigureAwait(false)
            || !await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, code).ConfigureAwait(false))
        {
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            return Failed();
        }

        await users.SetAuthenticationTokenAsync(user, LastCodeProvider, LastCodeName, code + "|" + now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))
            .ConfigureAwait(false);
        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await HttpContext.SignOutAsync(IdentityConstants.TwoFactorUserIdScheme).ConfigureAwait(false);
        await session.SignInAsync(user, "pwd", "otp", "mfa").ConfigureAwait(false);
        return LocalRedirect(SessionUrls.LocalOrHome(Url, ReturnUrl));
    }

    private async Task<bool> WasUsedAsync(JornadaUser user, string code, DateTimeOffset now)
    {
        var last = await users.GetAuthenticationTokenAsync(user, LastCodeProvider, LastCodeName).ConfigureAwait(false);
        return last?.Split('|') is [var usedCode, var usedAt]
            && usedCode == code
            && long.TryParse(usedAt, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && now - DateTimeOffset.FromUnixTimeSeconds(seconds) < CodeReuseWindow;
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
