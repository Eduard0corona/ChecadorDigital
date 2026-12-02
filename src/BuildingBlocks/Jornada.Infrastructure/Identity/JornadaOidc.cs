namespace Jornada.Infrastructure.Identity;

/// <summary>
/// The names of the OpenID Connect contract between <c>Jornada.Identity</c> and its clients (05 §8.1–§8.2, 07 §2.1), shared by the identity host, the
/// migrator that registers the clients and, in part 3 of BLK-F0-006, the BFF and the token validation of <c>Jornada.Api</c>.
/// </summary>
public static class JornadaOidc
{
    /// <summary>The scope that grants an access token for <c>/api/v1</c>.</summary>
    public const string ApiScope = "api";

    /// <summary>The audience of the access tokens of <c>/api/v1</c>.</summary>
    public const string ApiAudience = "jornada-api";

    /// <summary>The claim with the one tenant of the token (05 §8.1): changing tenant takes a new token.</summary>
    public const string TenantIdClaim = "tenant_id";

    /// <summary>The claim with the person (<c>sub</c>, OpenID Connect Core §2): the <c>UserId</c>, in the access token and in the session of the BFF.</summary>
    public const string SubjectClaim = "sub";

    /// <summary>The authorization request parameter with the tenant chosen by the client (<c>/bff/switch-tenant</c>, 07 API-Session).</summary>
    public const string TenantHintParameter = "tenant_hint";

    /// <summary>The confidential client of the BFF of <c>Jornada.Api</c> (Code + PKCE).</summary>
    public const string BffClientId = "jornada-bff";

    /// <summary>The public client of the mobile app (Code + PKCE in the browser of the system).</summary>
    public const string MobileClientId = "jornada-mobile";
}
