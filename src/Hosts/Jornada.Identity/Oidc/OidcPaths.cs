namespace Jornada.Identity.Oidc;

/// <summary>The standard OpenID Connect endpoints of the host (07 §2: not repeated in the catalog of <c>/api/v1</c>).</summary>
internal static class OidcPaths
{
    public const string Authorize = "connect/authorize";
    public const string Token = "connect/token";
    public const string Revoke = "connect/revoke";
    public const string EndSession = "connect/logout";
}

/// <summary>The pages of the session (Razor Pages es-MX, UX-130).</summary>
internal static class SessionPaths
{
    /// <summary>Sign-in: the authorization endpoint sends here whoever has no session (or must authenticate again).</summary>
    public const string Login = "/Account/Login";

    /// <summary>The second factor, after the password.</summary>
    public const string LoginWith2fa = "/Account/LoginWith2fa";

    /// <summary>Choice of tenant: the authorization endpoint sends here a person with several memberships and no <c>tenant_hint</c>.</summary>
    public const string SelectTenant = "/Account/SelectTenant";
}
