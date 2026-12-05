using System.Security.Claims;
using Jornada.Identity.Activation;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Primitives;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Identity.Oidc;

/// <summary>
/// The passthrough endpoints of the OpenIddict server: OpenIddict validates the protocol (client, redirect URI, PKCE, scopes, tokens) before they run, and
/// they decide who gets a token and with which claims.
/// </summary>
/// <remarks>
/// The tokens carry the subject and ONE tenant (05 §8.1, TST-053), never roles (05 §8.5: loaded per request) nor personal data (no name, e-mail or phone):
/// the API reads <c>sub</c> and <c>tenant_id</c> from the access token, and <c>auth_time</c> and <c>amr</c> for the reauthentication of 05 §8.3 (both
/// tokens carry them).
/// </remarks>
internal static class OidcEndpoints
{
    /// <summary>
    /// A private claim (no destination: only in the encrypted codes and refresh tokens) with the hash of the security stamp of the account when it signed
    /// in. A new password or second factor changes the stamp, and every family of refresh tokens issued before stops at its next use (SEC-026).
    /// </summary>
    internal const string SecurityStampClaim = "jornada_stamp";

    /// <summary>The prefix of the <c>login_hint</c> with which the app opens the authorization after the redemption (05 §8.4 step 3).</summary>
    internal const string ActivationHintPrefix = "activation:";

    public static IEndpointRouteBuilder MapJornadaOidcEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMethods("/" + OidcPaths.Authorize, [HttpMethods.Get, HttpMethods.Post], AuthorizeAsync);
        endpoints.MapPost("/" + OidcPaths.Token, ExchangeAsync);
        endpoints.MapMethods("/" + OidcPaths.EndSession, [HttpMethods.Get, HttpMethods.Post], EndSessionAsync);
        return endpoints;
    }

    /// <summary>
    /// The authorization endpoint: requires a session of the identity provider (a fresh one for <c>prompt=login</c> or <c>max_age</c>) and resolves the one
    /// tenant of the token: the <c>tenant_hint</c> of the client if the person is an active member, else the only active membership; several and no hint
    /// send the person to choose.
    /// </summary>
    internal static async Task<IResult> AuthorizeAsync(
        HttpContext context, UserManager<JornadaUser> users, TenantMemberships memberships, IMfaPolicy mfa, ActivationAccounts activations)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        // 05 §8.4 step 3: the app opens the authorization with login_hint=activation:{ticket}. A verified ticket that can still activate goes to the page that
        // creates the account, whatever session the browser has (the account to sign in is the one of the ticket); the return URL drops the hint, so the
        // authorization goes on with the new session. A ticket that can no longer activate is only a hint, and the sign-in goes on as usual.
        if (request.LoginHint is { } hint && hint.StartsWith(ActivationHintPrefix, StringComparison.Ordinal)
            && hint[ActivationHintPrefix.Length..] is { Length: > 0 } ticket
            && await activations.GreetAsync(ticket, context.RequestAborted).ConfigureAwait(false) is not null)
        {
            if (request.HasPromptValue(PromptValues.None))
            {
                return Forbid(Errors.InteractionRequired, "The user must activate the account.");
            }

            PendingActivation.Begin(context, ticket);
            return Results.Redirect(SessionPaths.Activate
                + QueryString.Create("ReturnUrl", ReturnUrl(context.Request, removeFreshAuthentication: true, removeLoginHint: true)));
        }

        var session = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);

        // SUPUESTO: any max_age asks for a fresh authentication (05 §8.3 only uses max_age=0); it never under-authenticates. Both parameters are removed from
        // the request the browser comes back with, so the fresh session satisfies it instead of looping.
        if (!session.Succeeded || request.HasPromptValue(PromptValues.Login) || request.MaxAge is not null)
        {
            if (request.HasPromptValue(PromptValues.None))
            {
                return Forbid(Errors.LoginRequired, "The user must sign in.");
            }

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = ReturnUrl(context.Request, removeFreshAuthentication: true) },
                [IdentityConstants.ApplicationScheme]);
        }

        var user = await users.GetUserAsync(session.Principal).ConfigureAwait(false);
        if (user is null || user.Status != UserStatus.Active)
        {
            return Forbid(Errors.AccessDenied, "The account cannot sign in.");
        }

        // SEC-024: an account that must use a second factor gets no token from a session opened without one (signed in before the requirement, or by any
        // other path): it signs in again, and the sign-in asks for the factor or makes it enrol one.
        if (await mfa.IsRequiredAsync(user, context.RequestAborted).ConfigureAwait(false)
            && !session.Principal.HasClaim(Claims.AuthenticationMethodReference, "mfa"))
        {
            if (request.HasPromptValue(PromptValues.None))
            {
                return Forbid(Errors.InteractionRequired, "The user must sign in with a second factor.");
            }

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = ReturnUrl(context.Request, removeFreshAuthentication: true) },
                [IdentityConstants.ApplicationScheme]);
        }

        var tenants = await memberships.ActiveTenantsAsync(user.Id, context.RequestAborted).ConfigureAwait(false);
        Guid tenant;
        if (request.GetParameter(JornadaOidc.TenantHintParameter) is { } hintParameter)
        {
            // A hint that is not an active membership is refused, never replaced by another tenant: the client asked for that one.
            if (!Guid.TryParse((string?)hintParameter, out tenant) || !tenants.Contains(tenant))
            {
                return Forbid(Errors.AccessDenied, "The account has no access to the requested tenant.");
            }
        }
        else if (tenants.Count == 1)
        {
            tenant = tenants[0];
        }
        else if (tenants.Count == 0)
        {
            return Forbid(Errors.AccessDenied, "The account has no active membership.");
        }
        else if (request.HasPromptValue(PromptValues.None))
        {
            return Forbid(Errors.AccountSelectionRequired, "The user must choose a tenant.");
        }
        else
        {
            return Results.Redirect(SessionPaths.SelectTenant + QueryString.Create("ReturnUrl", ReturnUrl(context.Request, removeFreshAuthentication: false)));
        }

        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id.ToString());
        identity.SetClaim(JornadaOidc.TenantIdClaim, tenant.ToString());
        CopySessionClaims(session.Principal, identity);
        identity.SetClaim(SecurityStampClaim, SecurityStampHash.Of(await users.GetSecurityStampAsync(user).ConfigureAwait(false)));
        identity.SetScopes(request.GetScopes());
        if (request.HasScope(JornadaOidc.ApiScope))
        {
            identity.SetResources(JornadaOidc.ApiAudience);
        }

        identity.SetDestinations(Destinations);
        return Results.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// The token endpoint, for the two grants of the server (authorization code, refresh token): OpenIddict already validated the code or refresh token,
    /// its PKCE and its family; a token is issued again only while the account is active, its membership in the tenant of the token too, and its security
    /// stamp is still the one of the sign-in.
    /// </summary>
    internal static async Task<IResult> ExchangeAsync(HttpContext context, UserManager<JornadaUser> users, TenantMemberships memberships)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            throw new InvalidOperationException("The grant type is not supported.");
        }

        var result = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ConfigureAwait(false);
        var principal = result.Principal ?? throw new InvalidOperationException("The validated principal of the token cannot be retrieved.");
        if (!Guid.TryParse(principal.GetClaim(Claims.Subject), out var userId) || !Guid.TryParse(principal.GetClaim(JornadaOidc.TenantIdClaim), out var tenantId))
        {
            return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
        }

        var user = await users.FindByIdAsync(userId.ToString()).ConfigureAwait(false);
        if (user is null
            || user.Status != UserStatus.Active
            || await users.IsLockedOutAsync(user).ConfigureAwait(false)
            || !await memberships.IsActiveAsync(userId, tenantId, context.RequestAborted).ConfigureAwait(false)
            || principal.GetClaim(SecurityStampClaim) != SecurityStampHash.Of(await users.GetSecurityStampAsync(user).ConfigureAwait(false)))
        {
            return Forbid(Errors.InvalidGrant, "The token is no longer valid.");
        }

        var identity = new ClaimsIdentity(principal.Claims, TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        identity.SetDestinations(Destinations);
        return Results.SignIn(new ClaimsPrincipal(identity), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// The end session endpoint: closes the session of the identity provider; OpenIddict validates the post-logout redirect URI and the signature and
    /// issuer of the <c>id_token_hint</c>. A GET is a link anyone could plant (the Lax session cookie travels with a cross-site navigation): it closes the
    /// session without asking only when its hint names the account of that session; any other GET asks the person first.
    /// </summary>
    internal static async Task<IResult> EndSessionAsync(HttpContext context, SignInManager<JornadaUser> signInManager)
    {
        var request = context.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        var session = await context.AuthenticateAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        if (HttpMethods.IsGet(context.Request.Method)
            && session.Succeeded
            && !await HintNamesTheSessionAsync(context, request, signInManager.UserManager.GetUserId(session.Principal)).ConfigureAwait(false))
        {
            return Results.Redirect(SessionPaths.Logout + context.Request.QueryString);
        }

        // Without a session there is nothing of the person to close (the session of the provider ended before the one of the client): no cookie is touched.
        if (session.Succeeded)
        {
            await signInManager.SignOutAsync().ConfigureAwait(false);
        }

        return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }

    // OpenIddict accepts the id_token of any account it issued (an expired one too): the hint proves who the client signed in, not who holds this browser.
    private static async Task<bool> HintNamesTheSessionAsync(HttpContext context, OpenIddictRequest request, string? sessionUserId)
    {
        if (string.IsNullOrEmpty(request.IdTokenHint))
        {
            return false;
        }

        var hint = await context.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme).ConfigureAwait(false);
        return Guid.TryParse(hint.Principal?.GetClaim(Claims.Subject), out var hinted)
            && Guid.TryParse(sessionUserId, out var signedIn)
            && hinted == signedIn;
    }

    private static void CopySessionClaims(ClaimsPrincipal session, ClaimsIdentity identity)
    {
        if (session.FindFirst(Claims.AuthenticationTime) is { } authenticationTime)
        {
            identity.AddClaim(new Claim(Claims.AuthenticationTime, authenticationTime.Value, ClaimValueTypes.Integer64));
        }

        foreach (var method in session.FindAll(Claims.AuthenticationMethodReference))
        {
            identity.AddClaim(new Claim(Claims.AuthenticationMethodReference, method.Value));
        }
    }

    private static IEnumerable<string> Destinations(Claim claim) => claim.Type switch
    {
        Claims.Subject or JornadaOidc.TenantIdClaim => [OpenIddictConstants.Destinations.AccessToken, OpenIddictConstants.Destinations.IdentityToken],
        // In the access token too: the API asks for a recent authentication itself (05 §8.3, RFC 9470 step-up), with Bearer as well as with the BFF.
        Claims.AuthenticationTime or Claims.AuthenticationMethodReference => [OpenIddictConstants.Destinations.AccessToken, OpenIddictConstants.Destinations.IdentityToken],

        // Everything else, the stamp of the account included, stays in the encrypted codes and refresh tokens only.
        _ => [],
    };

    // The authorization request again (query or form), for the browser to come back with once it has a session or a tenant.
    private static string ReturnUrl(HttpRequest request, bool removeFreshAuthentication, bool removeLoginHint = false)
    {
        var parameters = (request.HasFormContentType ? request.Form.AsEnumerable() : request.Query.AsEnumerable())
            .Where(parameter => !removeFreshAuthentication || parameter.Key != Parameters.MaxAge)
            .Where(parameter => !removeLoginHint || parameter.Key != Parameters.LoginHint)
            .Select(parameter => removeFreshAuthentication && parameter.Key == Parameters.Prompt
                ? new KeyValuePair<string, StringValues>(parameter.Key, string.Join(' ', parameter.Value.ToString().Split(' ').Where(static value => value != PromptValues.Login)))
                : parameter)
            .Where(static parameter => !StringValues.IsNullOrEmpty(parameter.Value) && parameter.Value.ToString().Length > 0);
        return request.PathBase + request.Path + QueryString.Create(parameters);
    }

    private static IResult Forbid(string error, string description) => Results.Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }),
        [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
}
