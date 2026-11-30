using Jornada.Identity.Oidc;
using Microsoft.AspNetCore.Mvc;

namespace Jornada.Identity.Pages;

/// <summary>Where the pages send the browser back: only local URLs (no open redirect), and the selection of tenant only to the authorization endpoint.</summary>
internal static class SessionUrls
{
    public static string LocalOrHome(IUrlHelper url, string? returnUrl) => returnUrl is { Length: > 0 } && url.IsLocalUrl(returnUrl) ? returnUrl : "/";

    public static bool IsAuthorizationRequest(IUrlHelper url, string? returnUrl) =>
        returnUrl is { Length: > 0 }
        && url.IsLocalUrl(returnUrl)
        && returnUrl.StartsWith("/" + OidcPaths.Authorize + "?", StringComparison.Ordinal);
}
