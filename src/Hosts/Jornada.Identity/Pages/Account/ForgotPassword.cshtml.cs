using System.ComponentModel.DataAnnotations;
using System.Text;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// "¿Olvidaste tu contraseña?" (UX-130): the same answer for any address (SEC-027, no enumeration). An active account with a password gets a link to choose a
/// new one; the link lives one hour and works once (the new password changes the security stamp).
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class ForgotPasswordModel(UserManager<JornadaUser> users, IIdentityEmailSender sender, PublicOrigin origin) : PageModel
{
    [BindProperty]
    public EmailInput Input { get; set; } = new();

    public bool Sent { get; private set; }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = await users.FindByEmailAsync(Input.Email).ConfigureAwait(false);
        if (user is { Status: UserStatus.Active } && await users.HasPasswordAsync(user).ConfigureAwait(false))
        {
            var token = await users.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
            // The path from the routes, the origin from the configuration: never the Host of the request (PublicOrigin).
            var path = Url.Page(
                "/Account/ResetPassword",
                pageHandler: null,
                values: new { userId = user.Id, code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token)) })!;
            await sender.SendPasswordResetAsync(Input.Email, new Uri(origin.Of(Request), path), HttpContext.RequestAborted).ConfigureAwait(false);
        }

        Sent = true;
        return Page();
    }

    /// <summary>The field of the form.</summary>
    public sealed class EmailInput
    {
        [Required(ErrorMessage = "Escribe tu correo electrónico.")]
        [EmailAddress(ErrorMessage = "Escribe un correo electrónico válido.")]
        [Display(Name = "Correo electrónico")]
        public string Email { get; set; } = string.Empty;
    }
}
