using Jornada.Infrastructure.Exports;

namespace Jornada.Api.Verification;

/// <summary>
/// <c>GET /.well-known/jwks.json</c> (07 API-PublicVerify, SEC-054; 05 §5.7, §14 point 11; ADR-IMP-011): the public keys that verify the <c>manifest.jws</c>
/// of the evidence packages, so an inspector checks a package with no access to the system. Anonymous and outside <c>/api/v1</c>: no session, no tenant
/// (the keys belong to the platform, not to a tenant) and no database, so nothing sets the <c>SESSION_CONTEXT</c> of a connection and no data of a tenant
/// is reachable from here. Gateway sends the host <c>verify.</c> to this API (infra/modules/gateway.bicep).
/// </summary>
/// <remarks>
/// <para>
/// The answer is the canonical form of the set (<see cref="Jornada.Verifier.JwksV1.Canonicalize"/>), <c>application/jwk-set+json</c> (RFC 7517 §8.5.1),
/// cacheable by anyone for 5 minutes, as long as the keys are kept in memory (<see cref="KeyVaultManifestKeys.CacheLifetime"/>). The keys come from
/// that cache, so a flood of requests never reaches Key Vault; 07 §1.7 gives the endpoint no policy, and the WAF limits by IP before (SEC-055).
/// </para>
/// <para>
/// A request with cookies is answered <c>no-store</c> instead: the endpoint runs after authentication, as every endpoint, and the session of the BFF
/// may renew its cookie on any answer (sliding expiration, refreshed tokens), which a shared cache must never keep and replay to someone else. A
/// verifier sends no cookies, so it always gets the cacheable answer, with no <c>Set-Cookie</c>.
/// </para>
/// <para>
/// SUPUESTO: outside the OpenAPI document, as the probes: the document describes <c>/api/v1</c> (no path outside it is there), the fragment of 07 does
/// not list this path, and the form of the answer is fixed by RFC 7517 and <c>jornada-signature/v1</c>, not by a schema of the contract.
/// SUPUESTO: every host of the API answers it, not only <c>verify.</c>: the keys are public, and a filter by host would depend on the domains of 05
/// A-01, which are placeholders.
/// </para>
/// </remarks>
internal static class JwksEndpoint
{
    /// <summary>The path (RFC 8615, 07 API-PublicVerify).</summary>
    public const string Path = "/.well-known/jwks.json";

    /// <summary>The media type of a JWK Set (RFC 7517 §8.5.1).</summary>
    public const string ContentType = "application/jwk-set+json";

    /// <summary>Anyone may keep the set for the time the API keeps it in memory.</summary>
    public const string CacheControl = "public, max-age=300";

    /// <summary>The answer to a request with cookies, which may carry a renewed session (see the remarks).</summary>
    public const string CacheControlWithCookies = "no-store";

    /// <summary>Maps the endpoint, anonymous and outside the group of the API.</summary>
    public static IEndpointRouteBuilder MapJornadaJwks(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(Path, GetAsync).AllowAnonymous().ExcludeFromDescription();
        return endpoints;
    }

    private static async Task<IResult> GetAsync(IManifestKeySet keys, HttpContext context, CancellationToken cancellationToken)
    {
        var jwks = await keys.GetAsync(cancellationToken).ConfigureAwait(false);
        context.Response.Headers.CacheControl = context.Request.Headers.Cookie.Count == 0 ? CacheControl : CacheControlWithCookies;
        return Results.Bytes(jwks.Canonicalize(), ContentType);
    }
}
