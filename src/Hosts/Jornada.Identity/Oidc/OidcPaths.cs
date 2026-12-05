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

    /// <summary>Sign-in with a code by e-mail or SMS, first step: "Correo o celular" (UX-130, workers).</summary>
    public const string LoginWithCode = "/Account/LoginWithCode";

    /// <summary>Sign-in with a code, second step: the 6 digits.</summary>
    public const string EnterCode = "/Account/EnterCode";

    /// <summary>The second factor, after the password.</summary>
    public const string LoginWith2fa = "/Account/LoginWith2fa";

    /// <summary>The second factor with a passkey, after the password.</summary>
    public const string LoginWithPasskey = "/Account/LoginWithPasskey";

    /// <summary>Enrolment of a passkey as the second factor (SEC-024), the alternative to the authenticator app.</summary>
    public const string EnrollPasskey = "/Account/EnrollPasskey";

    /// <summary>A recovery code instead of the second factor.</summary>
    public const string LoginWithRecoveryCode = "/Account/LoginWithRecoveryCode";

    /// <summary>Enrolment of the authenticator app of an account that must have a second factor (SEC-024).</summary>
    public const string EnrollAuthenticator = "/Account/EnrollAuthenticator";

    /// <summary>The confirmation of a sign-out requested by a link (GET without <c>id_token_hint</c>).</summary>
    public const string Logout = "/Account/Logout";

    /// <summary>"¿Olvidaste tu contraseña?": the link to choose a new password.</summary>
    public const string ForgotPassword = "/Account/ForgotPassword";

    /// <summary>The new password, from the link.</summary>
    public const string ResetPassword = "/Account/ResetPassword";

    /// <summary>The activation of an account with a verified ticket (05 §8.4 step 3): the authorization endpoint sends here a <c>login_hint=activation:…</c>.</summary>
    public const string Activate = "/Account/Activate";

    /// <summary>Choice of tenant: the authorization endpoint sends here a person with several memberships and no <c>tenant_hint</c>.</summary>
    public const string SelectTenant = "/Account/SelectTenant";
}
