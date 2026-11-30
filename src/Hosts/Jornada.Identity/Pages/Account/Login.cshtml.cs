using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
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
/// Sign-in with e-mail and password (UX-130, staff with access to data of others). One generic message for every failure (wrong password, unknown account,
/// locked or inactive account: SEC-027, no enumeration), and an unknown account costs the same password verification as a known one (no enumeration by
/// timing). An account with a second factor goes on to <see cref="LoginWith2faModel"/>, and one that must have a factor and has none to
/// <see cref="EnrollAuthenticatorModel"/> (SEC-024); the session is opened only after them.
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class LoginModel(
    UserManager<JornadaUser> users,
    SignInManager<JornadaUser> signInManager,
    SessionSignIn session,
    IPasswordHasher<JornadaUser> hasher,
    IMfaPolicy mfa) : PageModel
{
    /// <summary>The message for any failed attempt.</summary>
    public const string FailedMessage =
        "No pudimos iniciar sesión con esos datos. Después de varios intentos fallidos la cuenta se bloquea unos minutos; espera e intenta de nuevo.";

    private static readonly Lazy<string> UnknownAccountHash = new(static () =>
        new PasswordHasher<JornadaUser>().HashPassword(new JornadaUser(), Guid.NewGuid().ToString("N")));

    [BindProperty]
    public LoginInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? Error { get; private set; }

    public bool HasError(string field) => ModelState.TryGetValue(nameof(Input) + "." + field, out var entry) && entry.Errors.Count > 0;

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Every failed attempt costs exactly one password verification, whatever the account: an unknown, locked or passwordless account (invited, not
        // activated yet) would otherwise answer faster than a known one (Identity refuses those before hashing) and tell by timing that it exists. The
        // write of the failed attempt of an existing account remains a smaller difference.
        var user = await users.FindByEmailAsync(Input.Email).ConfigureAwait(false);
        if (user is null
            || await users.IsLockedOutAsync(user).ConfigureAwait(false)
            || !await users.HasPasswordAsync(user).ConfigureAwait(false))
        {
            hasher.VerifyHashedPassword(new JornadaUser(), UnknownAccountHash.Value, Input.Password);
            return Failed();
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, Input.Password, lockoutOnFailure: true).ConfigureAwait(false);
        if (!result.Succeeded || user.Status != UserStatus.Active)
        {
            return Failed();
        }

        var returnUrl = SessionUrls.LocalOrHome(Url, ReturnUrl);
        if (await users.GetTwoFactorEnabledAsync(user).ConfigureAwait(false))
        {
            // The password is right; the second factor completes the sign-in.
            await SignInPendingAsync(user).ConfigureAwait(false);
            return RedirectToPage("./LoginWith2fa", new { ReturnUrl = returnUrl });
        }

        if (await mfa.IsRequiredAsync(user, HttpContext.RequestAborted).ConfigureAwait(false))
        {
            // SEC-024: no second factor yet and one is required: the person enrols it before getting a session. A new key for every enrolment: a key
            // shown to an earlier sign-in (perhaps with a leaked password) never becomes the factor that the person enrols later.
            await users.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
            await SignInPendingAsync(user).ConfigureAwait(false);
            return RedirectToPage("./EnrollAuthenticator", new { ReturnUrl = returnUrl });
        }

        await session.SignInAsync(user, "pwd").ConfigureAwait(false);
        return LocalRedirect(returnUrl);
    }

    // Identity's short-lived cookie of the pending second factor: the password is verified, the session is not open.
    private Task SignInPendingAsync(JornadaUser user)
    {
        var pending = new ClaimsIdentity(IdentityConstants.TwoFactorUserIdScheme);
        pending.AddClaim(new Claim(ClaimTypes.Name, user.Id.ToString()));
        return HttpContext.SignInAsync(IdentityConstants.TwoFactorUserIdScheme, new ClaimsPrincipal(pending));
    }

    private PageResult Failed()
    {
        Error = FailedMessage;
        return Page();
    }

    /// <summary>The fields of the form.</summary>
    public sealed class LoginInput
    {
        [Required(ErrorMessage = "Escribe tu correo electrónico.")]
        [EmailAddress(ErrorMessage = "Escribe un correo electrónico válido.")]
        [Display(Name = "Correo electrónico")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Escribe tu contraseña.")]
        [DataType(DataType.Password)]
        [Display(Name = "Contraseña")]
        public string Password { get; set; } = string.Empty;
    }
}
