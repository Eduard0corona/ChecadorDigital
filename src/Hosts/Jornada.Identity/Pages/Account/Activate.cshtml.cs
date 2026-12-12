using System.ComponentModel.DataAnnotations;
using Jornada.Identity.Activation;
using Jornada.Identity.Oidc;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// "Activa tu cuenta" (05 §8.4 step 3, RF-ADM-008; BLK-F1-009 part 9d-3): with the verified ticket that the authorization endpoint kept in
/// <see cref="PendingActivation"/>, the page greets the worker by the name human resources wrote and asks for a password, checked like any password
/// (length, breached list: SEC-023). The account, its membership and the redemption commit together; then the session opens with <c>amr</c> = <c>pwd</c>,
/// or, when the worker has a role that requires it, the person enrols the second factor first (SEC-024), as in <see cref="LoginModel"/>.
/// A ticket that can no longer activate gets one generic message (SEC-027).
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class ActivateModel(ActivationAccounts accounts, UserManager<JornadaUser> users, IMfaPolicy mfa, PendingSignIn pending, SessionSignIn session)
    : PageModel
{
    /// <summary>The message for a ticket that can no longer activate (expired, redeemed, revoked, or the worker left).</summary>
    public const string InvalidMessage = "Este enlace de activación ya no sirve. Vuelve a la app y escribe de nuevo tu código; si ya no funciona, pide uno nuevo a RH.";

    /// <summary>The message when the e-mail or the mobile of the worker already has an account.</summary>
    public const string AccountExistsMessage =
        "Ya hay una cuenta con tu correo o tu celular. Entra con ella; si no recuerdas la contraseña, usa “¿Olvidaste tu contraseña?” o pide ayuda a RH.";

    [BindProperty]
    public PasswordInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    /// <summary>The name of the worker, to greet them; null when the ticket can no longer activate.</summary>
    public string? DisplayName { get; private set; }

    public IReadOnlyList<string> Errors { get; private set; } = [];

    public bool HasError(string field) => ModelState.TryGetValue(nameof(Input) + "." + field, out var entry) && entry.Errors.Count > 0;

    public async Task<IActionResult> OnGetAsync()
    {
        await GreetAsync().ConfigureAwait(false);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            await GreetAsync().ConfigureAwait(false);
            return Page();
        }

        var result = await accounts.ActivateAsync(PendingActivation.Read(HttpContext), Input.Password, HttpContext.RequestAborted).ConfigureAwait(false);
        switch (result.Outcome)
        {
            case ActivationOutcome.WeakPassword:
                Errors = result.Errors ?? [];
                await GreetAsync().ConfigureAwait(false);
                return Page();
            case ActivationOutcome.AccountExists:
                PendingActivation.End(HttpContext);
                Errors = [AccountExistsMessage];
                return Page();
            case ActivationOutcome.Invalid:
                PendingActivation.End(HttpContext);
                Errors = [InvalidMessage];
                return Page();
        }

        PendingActivation.End(HttpContext);
        var user = result.User!;
        var returnUrl = SessionUrls.LocalOrHome(Url, ReturnUrl);
        if (await mfa.IsRequiredAsync(user, HttpContext.RequestAborted).ConfigureAwait(false))
        {
            // SEC-024: a worker with a role over data of others (a direct manager, a role of staff) enrols the second factor before getting a session. The
            // account is new: it has no authenticator key or passkey yet, so a fresh key is all the enrolment needs.
            await users.ResetAuthenticatorKeyAsync(user).ConfigureAwait(false);
            await pending.SignInAsync(HttpContext, user).ConfigureAwait(false);
            return RedirectToPage("./EnrollAuthenticator", new { ReturnUrl = returnUrl });
        }

        await session.SignInAsync(user, "pwd").ConfigureAwait(false);
        return LocalRedirect(returnUrl);
    }

    private async Task GreetAsync()
    {
        DisplayName = (await accounts.GreetAsync(PendingActivation.Read(HttpContext), HttpContext.RequestAborted).ConfigureAwait(false))?.DisplayName;
        if (DisplayName is null && Errors.Count == 0)
        {
            Errors = [InvalidMessage];
        }
    }

    /// <summary>The fields of the form.</summary>
    public sealed class PasswordInput
    {
        [Required(ErrorMessage = "Escribe tu contraseña.")]
        [DataType(DataType.Password)]
        [Display(Name = "Contraseña")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirma tu contraseña.")]
        [Compare(nameof(Password), ErrorMessage = "Las dos contraseñas no coinciden.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirma la contraseña")]
        public string Confirmation { get; set; } = string.Empty;
    }
}
