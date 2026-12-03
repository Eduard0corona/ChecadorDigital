using System.Globalization;
using System.Security.Claims;
using Jornada.Api.Auth;
using Jornada.Api.OpenApi;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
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

        // The people of a tenant for the modules (a role is assigned to one of them): added, not tried, so it replaces the default of a module that
        // refuses everyone, whatever the order of registration.
        services.AddScoped<ITenantMembers, TenantMembers>();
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

    internal static async Task<Ok<SessionResponse>> GetSession(ClaimsPrincipal user, EffectivePermissions permissions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(permissions);
        Instant? authenticatedAt = long.TryParse(user.FindFirst(Claims.AuthenticationTime)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            ? Instant.FromUnixTimeSeconds(seconds)
            : null;

        // 05 §8.5: the roles and permissions of the person in this tenant, loaded per request (never from the token); a role that needs a second factor
        // counts only when the session passed one (EffectivePermissions).
        var roles = await permissions.RolesAsync(user, cancellationToken).ConfigureAwait(false);
        var effective = await permissions.PermissionsAsync(user, cancellationToken).ConfigureAwait(false);
        var overOthers = await permissions.PermissionsOverOthersAsync(user, cancellationToken).ConfigureAwait(false);
        return TypedResults.Ok(new SessionResponse(
            UserId: user.FindFirst(Claims.Subject)!.Value,
            TenantId: user.FindFirst(JornadaOidc.TenantIdClaim)!.Value,
            AuthenticatedAt: authenticatedAt is { } at ? Rfc3339.Format(at) : null,
            Methods: [.. user.FindAll(Claims.AuthenticationMethodReference).Select(static claim => claim.Value)],
            ReauthValidUntil: authenticatedAt is { } since ? Rfc3339.Format(since + ReauthenticationWindow) : null,
            Roles: [.. roles.Select(static role => role.Code)],
            Permissions: [.. effective.Select(static permission => permission.Value)],
            PermissionsOverOthers: [.. overOthers.Select(static permission => permission.Value)]));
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
/// <param name="Roles">The roles in the tenant that count for this session (06 ENT-Role codes; one that needs a second factor only after it).</param>
/// <param name="Permissions">The effective permissions of those roles (<c>PermissionMatrix</c>, 05 §8.5).</param>
/// <param name="PermissionsOverOthers">
/// Those of them that a role of the session holds with a reach beyond the person themselves (team, organization, tenant, site, aggregates): what the
/// web of the people who manage others shows (09 §3.4, §3.5). A worker holds <c>Report.View</c> for their own reports, never over others.
/// </param>
internal sealed record SessionResponse(
    string UserId,
    string TenantId,
    string? AuthenticatedAt,
    IReadOnlyList<string> Methods,
    string? ReauthValidUntil,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<string> PermissionsOverOthers);

/// <summary>The tenants of the person (<c>GET /me/tenants</c>), in the list envelope of 07 §1.5.</summary>
internal sealed record TenantsResponse(IReadOnlyList<TenantResponse> Items, string? NextCursor);

/// <summary>A tenant where the person has an active membership.</summary>
/// <param name="TenantId">The tenant.</param>
/// <param name="Current">Whether it is the tenant of the current token.</param>
internal sealed record TenantResponse(string TenantId, bool Current);
