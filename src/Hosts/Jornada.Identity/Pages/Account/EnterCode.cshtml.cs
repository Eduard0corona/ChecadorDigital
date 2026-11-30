using System.ComponentModel.DataAnnotations;
using Jornada.Identity.Oidc;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// Sign-in with a code, second step (UX-130): the 6 digits (pasting allowed) and "Reenviar código" after 60 seconds. One generic message for every failure
/// (wrong, expired or spent code; no account: SEC-027); a wrong code also counts as a failed attempt of the account, which locks it after five. A right code
/// opens the session with <c>amr</c> = <c>sms</c> or <c>email</c>.
/// </summary>
[EnableRateLimiting(SessionPagesSetup.SignInAttemptsPolicy)]
internal sealed class EnterCodeModel(UserManager<JornadaUser> users, SignInCodes codes, PendingCodeSignIn pending, SessionSignIn session, TimeProvider timeProvider)
    : PageModel
{
    /// <summary>The message for any failed code.</summary>
    public const string FailedMessage = "El código no es válido o ya venció. Revísalo o pide uno nuevo.";

    /// <summary>The answer to "Reenviar código" before 60 seconds.</summary>
    public const string TooSoonMessage = "Espera un minuto desde el último código para pedir otro.";

    /// <summary>The answer to "Reenviar código".</summary>
    public const string ResentMessage = "Si hay una cuenta con ese correo o celular, te enviamos un código nuevo. El anterior ya no sirve.";

    [BindProperty]
    public CodeInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? Error { get; private set; }

    public string? Info { get; private set; }

    public bool HasCodeError => Error is not null
        || (ModelState.TryGetValue(nameof(Input) + "." + nameof(CodeInput.Code), out var entry) && entry.Errors.Count > 0);

    public IActionResult OnGet() => pending.Read(HttpContext) is null ? RedirectToPage("./LoginWithCode", new { ReturnUrl }) : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (pending.Read(HttpContext) is not { } started)
        {
            return RedirectToPage("./LoginWithCode", new { ReturnUrl });
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = await codes.AccountAsync(started.Identifier, HttpContext.RequestAborted).ConfigureAwait(false);
        if (user is null)
        {
            return Failed();
        }

        if (await codes.VerifyAsync(user, Input.Code).ConfigureAwait(false) is not { } channel)
        {
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            return Failed();
        }

        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        PendingCodeSignIn.End(HttpContext);
        await session.SignInAsync(user, SignInIdentifier.MethodOf(channel)).ConfigureAwait(false);
        return LocalRedirect(SessionUrls.LocalOrHome(Url, ReturnUrl));
    }

    public async Task<IActionResult> OnPostResendAsync()
    {
        if (pending.Read(HttpContext) is not { } started)
        {
            return RedirectToPage("./LoginWithCode", new { ReturnUrl });
        }

        // The wait counts from the last code this browser asked for, never from the account: the answer is the same with or without an account. The
        // account itself gets at most one code a minute however many browsers ask (SignInCodes.SendAsync).
        ModelState.Clear();
        if (timeProvider.GetUtcNow() - started.RequestedAt < SignInCodes.ResendInterval)
        {
            Info = TooSoonMessage;
            return Page();
        }

        if (await codes.AccountAsync(started.Identifier, HttpContext.RequestAborted).ConfigureAwait(false) is { } user)
        {
            await codes.SendAsync(user, started.Identifier, HttpContext.RequestAborted).ConfigureAwait(false);
        }

        pending.Begin(HttpContext, started.Identifier);
        Info = ResentMessage;
        return Page();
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
        [Display(Name = "Código")]
        public string Code { get; set; } = string.Empty;
    }
}
