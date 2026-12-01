using System.Security.Claims;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Jornada.Api.Auth;

/// <summary>
/// Authorization by permission (05 §8.5): an endpoint declares <see cref="RequiredPermissionMetadata"/>, the roles of the person come from <see cref="IAssignedRoles"/>
/// (SQL, cached for 60 seconds; never from the token), and <see cref="PermissionMatrix"/> says which permissions they give. Denied by default: an endpoint
/// that declares nothing is refused (<see cref="DeclaredPermissionRequirement"/> is the fallback policy).
/// </summary>
internal static class PermissionAuthorization
{
    /// <summary>The value of <c>amr</c> that says the session passed a second factor (RFC 8176).</summary>
    public const string MultiFactor = "mfa";

    /// <summary>Registers the handler, the effective permissions and the fallback policy that denies what declares nothing.</summary>
    public static IServiceCollection AddJornadaPermissions(this IServiceCollection services)
    {
        services.AddScoped<EffectivePermissions>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().AddRequirements(DeclaredPermissionRequirement.Instance).Build());
        return services;
    }

    /// <summary>
    /// Makes every endpoint of the group that declares <see cref="RequiredPermissionMetadata"/> require it, whatever other policy it has: the permission joins the
    /// policy of the endpoint (<see cref="IAuthorizationRequirementData"/>), after the conventions of the endpoint itself. Fails when the host starts if
    /// a permission is not in the matrix or the endpoint is also anonymous: a contradiction is never resolved in favour of access.
    /// </summary>
    public static TBuilder RequireDeclaredPermissions<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Finally(static endpoint =>
        {
            var required = endpoint.Metadata.OfType<RequiredPermissionMetadata>().ToList();
            if (required.Count == 0)
            {
                return;
            }

            if (endpoint.Metadata.OfType<IAllowAnonymous>().Any())
            {
                throw new InvalidOperationException($"{endpoint.DisplayName} requires a permission and allows anonymous callers: declare one or the other.");
            }

            foreach (var permission in required.Select(static declared => declared.Permission))
            {
                if (PermissionMatrix.Find(permission) is null)
                {
                    throw new InvalidOperationException($"{endpoint.DisplayName} requires {permission}, which is not in PermissionMatrix.");
                }

                endpoint.Metadata.Add(new PermissionRequirement(permission));
            }
        });
        return builder;
    }
}

/// <summary>A permission the policy of an endpoint requires; joins whatever other policy the endpoint has.</summary>
internal sealed record PermissionRequirement(PermissionCode Permission) : IAuthorizationRequirement, IAuthorizationRequirementData
{
    public IEnumerable<IAuthorizationRequirement> GetRequirements()
    {
        yield return this;
    }
}

/// <summary>
/// The requirement of the fallback policy: an endpoint without any declaration of authorization. It is met only by an endpoint mapped outside the group of
/// <see cref="PermissionAuthorization.RequireDeclaredPermissions"/> that declares a permission the caller holds, and by a request with no endpoint at all
/// (nothing to protect: it ends in 404). Anything else is denied.
/// </summary>
internal sealed class DeclaredPermissionRequirement : IAuthorizationRequirement
{
    public static readonly DeclaredPermissionRequirement Instance = new();

    private DeclaredPermissionRequirement()
    {
    }
}

/// <summary>Checks <see cref="PermissionRequirement"/> and <see cref="DeclaredPermissionRequirement"/> against the effective permissions of the caller.</summary>
internal sealed class PermissionAuthorizationHandler(EffectivePermissions permissions) : IAuthorizationHandler
{
    /// <summary>
    /// A request without an endpoint (a route that does not exist: 404), or with one of the rejection endpoints that routing itself creates (405 for the
    /// wrong method, 415 for the wrong content type: not a route, no metadata). Neither runs any code of the API, so there is nothing to protect, and the
    /// caller gets the real answer instead of a 401.
    /// </summary>
    private static bool IsNothingToProtect(Endpoint? endpoint) => endpoint is null || (endpoint is not RouteEndpoint && endpoint.Metadata.Count == 0);

    public async Task HandleAsync(AuthorizationHandlerContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = context.Resource as HttpContext;
        var cancellationToken = http?.RequestAborted ?? CancellationToken.None;
        foreach (var requirement in context.PendingRequirements.ToList())
        {
            switch (requirement)
            {
                case PermissionRequirement declared when await permissions.HoldsAsync(context.User, declared.Permission, cancellationToken).ConfigureAwait(false):
                    context.Succeed(requirement);
                    break;
                case DeclaredPermissionRequirement when http is not null && IsNothingToProtect(http.GetEndpoint()):
                    context.Succeed(requirement);
                    break;
                case DeclaredPermissionRequirement when http?.GetEndpoint()?.Metadata.GetMetadata<RequiredPermissionMetadata>() is { } declared
                    && http.GetEndpoint()!.Metadata.GetMetadata<IAllowAnonymous>() is null
                    && await permissions.HoldsAsync(context.User, declared.Permission, cancellationToken).ConfigureAwait(false):
                    context.Succeed(requirement);
                    break;
            }
        }
    }
}

/// <summary>
/// The roles and permissions of the caller in the tenant of the request. A role that needs a second factor (06 ENT-Role <c>RequiresMfa</c>; SEC-024) counts
/// only when the session passed one (<c>amr</c> = <c>mfa</c>): a worker who signed in with a code and also holds a role of HR does not act as HR until they
/// sign in with their second factor.
/// </summary>
internal sealed class EffectivePermissions(IServiceProvider services)
{
    /// <summary>The roles that count for this session (empty without a person or a tenant).</summary>
    public async ValueTask<IReadOnlyList<Role>> RolesAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Identity?.IsAuthenticated != true
            || TenantScope.Current is null
            || !UserId.TryParse(user.FindFirst(Claims.Subject)?.Value, out var person))
        {
            return [];
        }

        // Resolved only here: the fallback policy runs on every request (a probe, a route that does not exist), and the roles need the database.
        var assignedRoles = services.GetRequiredService<IAssignedRoles>();
        var multiFactor = user.FindAll(Claims.AuthenticationMethodReference).Any(static claim => claim.Value == PermissionAuthorization.MultiFactor);
        var assigned = await assignedRoles.GetAsync(person, cancellationToken).ConfigureAwait(false);
        return [.. assigned.Select(static assignment => assignment.Role).Where(role => multiFactor || !role.RequiresMfa).Distinct()];
    }

    /// <summary>The effective permissions of this session, in the order of the matrix.</summary>
    public async ValueTask<IReadOnlyList<PermissionCode>> PermissionsAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var held = PermissionMatrix.PermissionsOf(await RolesAsync(user, cancellationToken).ConfigureAwait(false));
        return [.. PermissionMatrix.Definitions.Select(static definition => definition.Permission).Where(held.Contains)];
    }

    public async ValueTask<bool> HoldsAsync(ClaimsPrincipal user, PermissionCode permission, CancellationToken cancellationToken) =>
        PermissionMatrix.Find(permission) is not null && (await PermissionsAsync(user, cancellationToken).ConfigureAwait(false)).Contains(permission);
}
