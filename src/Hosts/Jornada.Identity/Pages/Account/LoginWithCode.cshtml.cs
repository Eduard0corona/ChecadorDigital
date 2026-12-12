using System.ComponentModel.DataAnnotations;
using Jornada.Identity.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// Sign-in with a code, first step (UX-130, workers): "Correo o celular". Any valid identifier leads to the same next page (SEC-027, no enumeration); a code
/// is sent only when the identifier names an account that may sign in with one (<see cref="SignInCodes.AccountAsync"/>).
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class LoginWithCodeModel(SignInCodes codes, PendingCodeSignIn pending) : PageModel
{
    /// <summary>The message of a text that is neither an e-mail nor a mobile number.</summary>
    public const string InvalidIdentifierMessage = "Escribe tu correo o tu número de celular de 10 dígitos.";

    [BindProperty]
    public IdentifierInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public bool HasError => ModelState.TryGetValue(nameof(Input) + "." + nameof(IdentifierInput.Identifier), out var entry) && entry.Errors.Count > 0;

    public async Task<IActionResult> OnPostAsync()
    {
        if (ModelState.IsValid && !SignInIdentifier.TryParse(Input.Identifier, out _))
        {
            ModelState.AddModelError(nameof(Input) + "." + nameof(IdentifierInput.Identifier), InvalidIdentifierMessage);
        }

        if (!ModelState.IsValid || !SignInIdentifier.TryParse(Input.Identifier, out var identifier))
        {
            return Page();
        }

        if (await codes.AccountAsync(identifier, HttpContext.RequestAborted).ConfigureAwait(false) is { } user)
        {
            await codes.SendAsync(user, identifier, HttpContext.RequestAborted).ConfigureAwait(false);
        }

        pending.Begin(HttpContext, identifier);
        return RedirectToPage("./EnterCode", new { ReturnUrl = SessionUrls.LocalOrHome(Url, ReturnUrl) });
    }

    /// <summary>The field of the form.</summary>
    public sealed class IdentifierInput
    {
        [Required(ErrorMessage = InvalidIdentifierMessage)]
        [StringLength(254, ErrorMessage = InvalidIdentifierMessage)]
        [Display(Name = "Correo o celular")]
        public string Identifier { get; set; } = string.Empty;
    }
}
