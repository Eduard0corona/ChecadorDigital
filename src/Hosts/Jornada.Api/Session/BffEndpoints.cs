using System.Globalization;
using System.Security.Claims;
using Jornada.Api.Auth;
using Jornada.Api.OpenApi;
using Jornada.Api.Problems;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Jornada.SharedKernel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Api.Session;

/// <summary>
/// The endpoints of the BFF (07 §3, relative to <c>/api/v1</c>): <c>GET /bff/login</c>, <c>POST /bff/logout</c>, <c>GET /bff/session</c> and
/// <c>POST /bff/switch-tenant</c>. The web session lives in the cookie <c>__Host-jornada</c> (<see cref="BffAuthentication"/>); the SPA never sees a token.
/// </summary>
internal static class BffEndpoints
{
    /// <summary>The policy of the endpoints of the web session: the cookie of the BFF only (never Bearer), with one tenant in the session.</summary>
    public const string WebSessionPolicy = "web-session";

    public static IServiceCollection AddJornadaBffEndpoints(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder().AddPolicy(WebSessionPolicy, static policy => policy
            .AddAuthenticationSchemes(BffAuthentication.CookieScheme)
            .RequireAuthenticatedUser()

            // A request of the web session carries the cookie only: with an Authorization header the pipeline would have resolved the tenant (and the
            // CSRF exemption) from another principal than the one this endpoint gets.
            .RequireAssertion(static context => context.Resource is not HttpContext http || !http.Request.Headers.ContainsKey("Authorization"))
            .RequireAssertion(static context => Guid.TryParse(context.User.FindFirst(JornadaOidc.TenantIdClaim)?.Value, out var tenant) && tenant != Guid.Empty)
            .RequireAssertion(static context => Guid.TryParse(context.User.FindFirst(Claims.Subject)?.Value, out var user) && user != Guid.Empty));
        return services;
    }

    public static IEndpointRouteBuilder MapJornadaBffEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var bff = endpoints.MapGroup("/api/v1/bff").WithTags("API-BFF");
        bff.MapGet("/login", LoginAsync).AllowAnonymous().WithName("Bff_Login")
            .WithSummary("Inicia el inicio de sesión web (OIDC, Code + PKCE) y vuelve a una ruta local")
            .Produces(StatusCodes.Status302Found)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(new ContractExtensions([], ["SEC-023", "SEC-024", "SEC-044"], ContractExtensions.Anonymous));
        bff.MapPost("/logout", LogoutAsync).RequireAuthorization(WebSessionPolicy).WithName("Bff_Logout")
            .WithSummary("Cierra la sesión web y revoca su refresh token")
            .WithMetadata(new ContractExtensions([], ["SEC-026", "SEC-044"], ContractExtensions.SessionRoles));
        bff.MapGet("/session", SessionEndpoints.GetSession).RequireAuthorization(WebSessionPolicy).WithName("Bff_GetSession")
            .WithSummary("La sesión web: persona, tenant, autenticación y reautenticación reciente")
            .WithMetadata(new ContractExtensions([], ["SEC-024", "SEC-026", "SEC-044"], ContractExtensions.SessionRoles));
        bff.MapPost("/switch-tenant", SwitchTenantAsync).RequireAuthorization(WebSessionPolicy).WithName("Bff_SwitchTenant")
            .WithSummary("Cambia de tenant: un inicio de sesión nuevo con tenant_hint")
            .Produces<SwitchTenantResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithMetadata(new ContractExtensions([], ["SEC-026", "SEC-044"], ContractExtensions.SessionRoles));
        bff.MapGet("/signout-callback", static () => Results.Redirect("/")).AllowAnonymous().ExcludeFromDescription();
        return endpoints;
    }

    /// <summary>
    /// <c>GET /bff/login?returnUrl=&amp;tenantHint=&amp;reauthenticate=</c>: the challenge of the OIDC client. Only a local <c>returnUrl</c> is followed (no
    /// open redirect); <c>tenantHint</c> asks Jornada.Identity for that tenant; <c>reauthenticate=true</c> asks for a fresh authentication (05 §8.3).
    /// </summary>
    internal static async Task<IResult> LoginAsync(
        HttpContext context, IAuthenticationSchemeProvider schemes, string? returnUrl, string? tenantHint, bool? reauthenticate)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(schemes);
        if (await schemes.GetSchemeAsync(BffAuthentication.OidcScheme).ConfigureAwait(false) is null)
        {
            // Development without the secret of the client: the web sign-in is not offered.
            return new ProblemResult(Error.NotFound(ProblemCodes.NotFound, "El inicio de sesión web no está configurado en este entorno."));
        }

        var properties = new AuthenticationProperties { RedirectUri = IsLocal(returnUrl) ? returnUrl : "/" };
        if (tenantHint is not null)
        {
            if (!TenantId.TryParse(tenantHint, out var tenant))
            {
                return new ProblemResult(Error.InvalidField("tenantHint", ProblemCodes.ValidationFailed, "El tenant no es un identificador válido."));
            }

            properties.Items[BffAuthentication.TenantHintItem] = tenant.ToString();
        }

        if (reauthenticate == true)
        {
            properties.Items[BffAuthentication.FreshAuthenticationItem] = "1";
        }

        return Results.Challenge(properties, [BffAuthentication.OidcScheme]);
    }

    /// <summary>
    /// <c>POST /bff/logout</c>: revokes the refresh token of the session (and its family, SEC-026), ends the cookie and answers where the browser closes the
    /// session of Jornada.Identity. SUPUESTO: without <c>id_token_hint</c> (the SPA never sees a token), so Jornada.Identity asks the person to confirm.
    /// </summary>
    internal static async Task<Ok<LogoutResponse>> LogoutAsync(
        HttpContext context, BffTokens tokens, IOptionsMonitor<OpenIdConnectOptions> oidc, ILogger<BffTokens> logger, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(oidc);
        // The revocation never throws for a failure of Jornada.Identity (BffTokens.IsProviderFailure): the cookie ends whatever happens with it, since
        // the person asked to leave, and the answer says whether the refresh token was revoked.
        var session = await context.AuthenticateAsync(BffAuthentication.CookieScheme).ConfigureAwait(false);
        var revoked = session.Properties?.GetTokenValue("refresh_token") is { Length: > 0 } refreshToken
            && await tokens.RevokeAsync(refreshToken, cancellationToken).ConfigureAwait(false);
        await context.SignOutAsync(BffAuthentication.CookieScheme).ConfigureAwait(false);

        if (!revoked)
        {
            BffLog.RevocationNotConfirmed(logger);
        }

        return TypedResults.Ok(new LogoutResponse(await EndSessionUrlAsync(context, oidc, cancellationToken).ConfigureAwait(false), revoked));
    }

    // Where the browser closes the session of Jornada.Identity; null when the provider cannot tell (the cookie is already gone either way).
    private static async Task<string?> EndSessionUrlAsync(HttpContext context, IOptionsMonitor<OpenIdConnectOptions> oidc, CancellationToken cancellationToken)
    {
        if (oidc.Get(BffAuthentication.OidcScheme).ConfigurationManager is not { } manager)
        {
            return null;
        }

        try
        {
            var configuration = await manager.GetConfigurationAsync(cancellationToken).ConfigureAwait(false);
            return QueryHelpers.AddQueryString(configuration.EndSessionEndpoint, new Dictionary<string, string?>
            {
                ["client_id"] = JornadaOidc.BffClientId,
                ["post_logout_redirect_uri"] = context.Request.Scheme + Uri.SchemeDelimiter + context.Request.Host.ToUriComponent() + BffAuthentication.SignedOutPath,
            });
        }
        catch (Exception exception) when (BffTokens.IsProviderFailure(exception, cancellationToken))
        {
            return null;
        }
    }

    /// <summary>
    /// <c>POST /bff/switch-tenant</c>: another tenant of the person (an active membership, else <c>404</c>) needs a new sign-in with its
    /// <c>tenant_hint</c>, since a session carries one tenant (05 §8.1, TST-053). The refresh token of the current session is revoked; the answer is
    /// where the browser goes for the new sign-in.
    /// </summary>
    internal static async Task<IResult> SwitchTenantAsync(
        HttpContext context, SwitchTenantRequest request, JornadaIdentityDbContext db, BffTokens tokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(tokens);
        if (!TenantId.TryParse(request.TenantId, out var tenant))
        {
            return new ProblemResult(Error.InvalidField("tenantId", ProblemCodes.ValidationFailed, "El tenant no es un identificador válido."));
        }

        var userId = Guid.Parse(context.User.FindFirst(Claims.Subject)!.Value);
        var member = await db.Memberships.AsNoTracking()
            .AnyAsync(membership => membership.UserId == userId && membership.TenantId == tenant.Value && membership.Status == MembershipStatus.Active, cancellationToken)
            .ConfigureAwait(false);
        if (!member)
        {
            return new ProblemResult(Error.NotFound(ProblemCodes.NotFound, "No perteneces a ese tenant."));
        }

        var session = await context.AuthenticateAsync(BffAuthentication.CookieScheme).ConfigureAwait(false);
        if (session.Properties?.GetTokenValue("refresh_token") is { Length: > 0 } refreshToken)
        {
            await tokens.RevokeAsync(refreshToken, cancellationToken).ConfigureAwait(false);
        }

        var login = QueryHelpers.AddQueryString("/api/v1/bff/login", new Dictionary<string, string?>
        {
            ["tenantHint"] = tenant.ToString(),
            ["returnUrl"] = IsLocal(request.ReturnUrl) ? request.ReturnUrl : "/",
        });
        return TypedResults.Ok(new SwitchTenantResponse(login));
    }

    // A path of this site: one slash, not "//" or "/\" (other hosts), no scheme, and no control character anywhere: browsers drop TAB, CR and LF while
    // parsing a URL, so "/\t/evil.test" would become "//evil.test" (another host). The same checks as Url.IsLocalUrl of ASP.NET Core.
    private static bool IsLocal(string? url) =>
        url is { Length: > 0 }
        && !url.Any(char.IsControl)
        && url[0] == '/'
        && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'))
        && !url.Contains("://", StringComparison.Ordinal);
}

/// <summary>The answer of <c>POST /bff/logout</c>: the cookie is always gone.</summary>
/// <param name="EndSessionUrl">Where the browser closes the session of Jornada.Identity (null when it is not configured or did not answer).</param>
/// <param name="RefreshRevoked">Whether Jornada.Identity confirmed the revocation of the refresh token (SEC-026); when not, its family lives until it expires.</param>
internal sealed record LogoutResponse(string? EndSessionUrl, bool RefreshRevoked);

/// <summary>The logs of the BFF (no personal data: SEC-047).</summary>
internal static partial class BffLog
{
    [LoggerMessage(EventId = 4202, Level = LogLevel.Warning, Message = "The refresh token of a web session could not be revoked at sign-out; its family lives until it expires.")]
    public static partial void RevocationNotConfirmed(ILogger logger);
}

/// <summary>The body of <c>POST /bff/switch-tenant</c>.</summary>
/// <param name="TenantId">The tenant to switch to.</param>
/// <param name="ReturnUrl">The local path to come back to (default <c>/</c>).</param>
internal sealed record SwitchTenantRequest(string? TenantId, string? ReturnUrl);

/// <summary>The answer of <c>POST /bff/switch-tenant</c>.</summary>
/// <param name="LoginUrl">Where the browser goes for the sign-in in the new tenant.</param>
internal sealed record SwitchTenantResponse(string LoginUrl);
