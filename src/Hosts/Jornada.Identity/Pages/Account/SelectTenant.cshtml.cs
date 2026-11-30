using Jornada.Identity.Oidc;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Jornada.Identity.Pages.Account;

/// <summary>
/// The choice of tenant of a person with several active memberships (05 §8.1, UX-130): the chosen tenant goes back to the authorization request as
/// <c>tenant_hint</c>, which the authorization endpoint checks again against the memberships; the token carries only that tenant.
/// </summary>
internal sealed class SelectTenantModel(UserManager<JornadaUser> users, TenantMemberships memberships, ITenantDirectory directory) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public Guid? Tenant { get; set; }

    public IReadOnlyList<(Guid Id, string Name)> Tenants { get; private set; } = [];

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync().ConfigureAwait(false) ?? Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await LoadAsync().ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (Tenant is not { } tenant || !Tenants.Any(option => option.Id == tenant))
        {
            Error = "Elige una de las empresas de la lista.";
            return Page();
        }

        return LocalRedirect(SessionPagesSetup.WithTenantHint(ReturnUrl!, tenant));
    }

    // The tenants of the session, or why the page is not shown.
    private async Task<IActionResult?> LoadAsync()
    {
        if (!SessionUrls.IsAuthorizationRequest(Url, ReturnUrl))
        {
            return BadRequest();
        }

        if (await users.GetUserAsync(User).ConfigureAwait(false) is not { Status: UserStatus.Active } user)
        {
            return RedirectToPage("./Login", new { ReturnUrl });
        }

        var tenants = await memberships.ActiveTenantsAsync(user.Id, HttpContext.RequestAborted).ConfigureAwait(false);
        var names = await directory.NamesAsync(tenants, HttpContext.RequestAborted).ConfigureAwait(false);
        Tenants = [.. tenants.Select(tenant => (tenant, names[tenant])).OrderBy(static option => option.Item2, StringComparer.CurrentCulture)];
        return null;
    }
}
