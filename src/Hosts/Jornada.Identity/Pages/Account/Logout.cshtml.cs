using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// The confirmation of a sign-out that arrives as a GET without <c>id_token_hint</c>: the session cookie is <c>SameSite=Lax</c> and travels with a cross-site
/// navigation, so a link elsewhere could otherwise sign the person out. The confirmation posts the same request to the end session endpoint (a cross-site
/// POST carries no Lax cookie).
/// </summary>
internal sealed class LogoutModel : PageModel
{
    public IReadOnlyList<(string Name, string Value)> Parameters { get; private set; } = [];

    public void OnGet() =>
        Parameters = [.. Request.Query.SelectMany(static parameter => parameter.Value.Select(value => (parameter.Key, value ?? string.Empty)))];
}
