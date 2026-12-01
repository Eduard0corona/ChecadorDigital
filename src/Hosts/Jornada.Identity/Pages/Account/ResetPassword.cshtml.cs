using System.ComponentModel.DataAnnotations;
using System.Text;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// The new password from the link of <see cref="ForgotPasswordModel"/>: checked like any password (length, breached list: SEC-023). It changes the security
/// stamp, which closes every session and refresh family of the account (SEC-026) and makes the link useless. It opens no session: the person signs in again,
/// second factor included.
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class ResetPasswordModel(UserManager<JornadaUser> users, IdentityErrorDescriber describer) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? UserId { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Code { get; set; }

    [BindProperty]
    public PasswordInput Input { get; set; } = new();

    public IReadOnlyList<string> Errors { get; private set; } = [];

    public bool Done { get; private set; }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        // The link is typed or mangled by mail clients too: an identifier that is not a GUID is an invalid link, never a 500 (the store would throw).
        var user = Guid.TryParse(UserId, out var userId) ? await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false) : null;
        var token = Decode(Code);
        if (user is not { Status: UserStatus.Active } || token is null)
        {
            Errors = [describer.InvalidToken().Description];
            return Page();
        }

        var result = await users.ResetPasswordAsync(user, token, Input.Password).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            Errors = [.. result.Errors.Select(static error => error.Description).Distinct()];
            return Page();
        }

        Done = true;
        return Page();
    }

    private static string? Decode(string? code)
    {
        try
        {
            return code is { Length: > 0 } ? Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code)) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>The fields of the form.</summary>
    public sealed class PasswordInput
    {
        [Required(ErrorMessage = "Escribe tu contraseña nueva.")]
        [DataType(DataType.Password)]
        [Display(Name = "Contraseña nueva")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirma tu contraseña nueva.")]
        [Compare(nameof(Password), ErrorMessage = "Las dos contraseñas no coinciden.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirma la contraseña")]
        public string Confirmation { get; set; } = string.Empty;
    }
}
