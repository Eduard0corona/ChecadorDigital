using System.Globalization;
using System.Security.Claims;
using Jornada.Api.OpenApi;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using NodaTime;
using NodaTime.Text;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Api.Session;

/// <summary>
/// The session of the person as the API sees it (07 §3: <c>GET /me/session</c>, <c>GET /me/tenants</c>): who, in which tenant, how and when they
/// authenticated, until when that counts as recent (05 §8.3), and the tenants they may switch to (05 §8.1).
/// </summary>
internal static class SessionEndpoints
{
    /// <summary>The policy of the endpoints that act inside a tenant: an authenticated person whose token names exactly one tenant (TST-053).</summary>
    public const string MemberPolicy = "member";

    /// <summary>05 §8.3: an authentication counts as recent for 10 minutes (exports, sensitive data, changes of rules).</summary>
    public static readonly Duration ReauthenticationWindow = Duration.FromMinutes(10);

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    public static IServiceCollection AddJornadaSessionEndpoints(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddJornadaIdentityStore(configuration);
        services.AddAuthorizationBuilder().AddPolicy(MemberPolicy, static policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(static context => Guid.TryParse(context.User.FindFirst(JornadaOidc.TenantIdClaim)?.Value, out var tenant) && tenant != Guid.Empty)
            .RequireAssertion(static context => Guid.TryParse(context.User.FindFirst(Claims.Subject)?.Value, out var user) && user != Guid.Empty));
        return services;
    }

    public static IEndpointRouteBuilder MapJornadaSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var me = endpoints.MapGroup("/api/v1/me").RequireAuthorization(MemberPolicy).WithTags("API-Session");
        me.MapGet("/session", GetSession).WithName("Me_GetSession").WithSummary("La sesión: persona, tenant, autenticación y reautenticación reciente")
            .WithMetadata(new ContractExtensions([], ["SEC-024", "SEC-026"], ContractExtensions.SessionRoles));
        me.MapGet("/tenants", GetTenantsAsync).WithName("Me_GetTenants").WithSummary("Los tenants a los que pertenece la persona")
            .WithMetadata(new ContractExtensions([], ["SEC-026"], ContractExtensions.SessionRoles));
        return endpoints;
    }

    internal static Ok<SessionResponse> GetSession(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        Instant? authenticatedAt = long.TryParse(user.FindFirst(Claims.AuthenticationTime)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            ? Instant.FromUnixTimeSeconds(seconds)
            : null;

        // SUPUESTO: the roles and effective permissions arrive with BLK-F0-007 (05 §8.5, loaded per request); until then both lists are empty.
        return TypedResults.Ok(new SessionResponse(
            UserId: user.FindFirst(Claims.Subject)!.Value,
            TenantId: user.FindFirst(JornadaOidc.TenantIdClaim)!.Value,
            AuthenticatedAt: authenticatedAt is { } at ? Rfc3339.Format(at) : null,
            Methods: [.. user.FindAll(Claims.AuthenticationMethodReference).Select(static claim => claim.Value)],
            ReauthValidUntil: authenticatedAt is { } since ? Rfc3339.Format(since + ReauthenticationWindow) : null,
            Roles: [],
            Permissions: []));
    }

    internal static async Task<Ok<TenantsResponse>> GetTenantsAsync(ClaimsPrincipal user, JornadaIdentityDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(db);
        var userId = Guid.Parse(user.FindFirst(Claims.Subject)!.Value);
        var current = user.FindFirst(JornadaOidc.TenantIdClaim)!.Value;
        var tenants = await db.Memberships.AsNoTracking()
            .Where(membership => membership.UserId == userId && membership.Status == MembershipStatus.Active)
            .OrderBy(static membership => membership.TenantId)
            .Select(static membership => membership.TenantId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var items = tenants.Select(tenant => tenant.ToString("D", CultureInfo.InvariantCulture))
            .Select(tenant => new TenantResponse(tenant, Current: tenant == current))
            .ToList();
        return TypedResults.Ok(new TenantsResponse(items, NextCursor: null));
    }
}

/// <summary>The session (<c>GET /me/session</c>).</summary>
/// <param name="UserId">The person (<c>sub</c>).</param>
/// <param name="TenantId">The one tenant of the token (TST-053).</param>
/// <param name="AuthenticatedAt">When the person authenticated (<c>auth_time</c>), RFC 3339 UTC.</param>
/// <param name="Methods">How (<c>amr</c>, RFC 8176): <c>pwd</c>, <c>otp</c>, <c>pop</c>, <c>sms</c>, <c>email</c>, <c>mfa</c>.</param>
/// <param name="ReauthValidUntil">Until when the authentication counts as recent (05 §8.3: 10 minutes); the name of 07 §3 (<c>reauthValidUntil</c>).</param>
/// <param name="Roles">The roles in the tenant (BLK-F0-007).</param>
/// <param name="Permissions">The effective permissions (BLK-F0-007).</param>
internal sealed record SessionResponse(
    string UserId,
    string TenantId,
    string? AuthenticatedAt,
    IReadOnlyList<string> Methods,
    string? ReauthValidUntil,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);

/// <summary>The tenants of the person (<c>GET /me/tenants</c>), in the list envelope of 07 §1.5.</summary>
internal sealed record TenantsResponse(IReadOnlyList<TenantResponse> Items, string? NextCursor);

/// <summary>A tenant where the person has an active membership.</summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="Current">Whether it is the tenant of the current token.</param>
internal sealed record TenantResponse(string TenantId, bool Current);
