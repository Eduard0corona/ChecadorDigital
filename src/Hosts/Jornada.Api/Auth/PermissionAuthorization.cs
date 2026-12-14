using System.Security.Claims;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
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
    public const string MultiFactor = PermissionReach.MultiFactor;

    /// <summary>
    /// Registers the handlers, the effective permissions and their scope (<see cref="IScopeResolver"/>), a policy named after each permission of the matrix
    /// (<see cref="PermissionPolicyProvider"/>) and the fallback policy that denies what declares nothing.
    /// </summary>
    public static IServiceCollection AddJornadaPermissions(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<EffectivePermissions>();
        services.AddScoped<IScopeResolver>(static provider => provider.GetRequiredService<EffectivePermissions>());
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();
        services.AddScoped<IAuthorizationHandler, ScopeAuthorizationHandler>();
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().AddRequirements(DeclaredPermissionRequirement.Instance).Build());
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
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

/// <summary>
/// Checks <see cref="PermissionRequirement"/> and <see cref="DeclaredPermissionRequirement"/> against the effective permissions of the caller. A permission
/// asked about one employee (an <see cref="EmployeeId"/> as the resource) is not decided here: holding it is not enough, the employee must be in its scope
/// (<see cref="ScopeAuthorizationHandler"/>).
/// </summary>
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
                case PermissionRequirement declared when context.Resource is not EmployeeId
                    && await permissions.HoldsAsync(context.User, declared.Permission, cancellationToken).ConfigureAwait(false):
                    context.Succeed(requirement);
                    await RememberRoleAsync(http, context.User, declared.Permission, cancellationToken).ConfigureAwait(false);
                    break;
                case DeclaredPermissionRequirement when http is not null && IsNothingToProtect(http.GetEndpoint()):
                    context.Succeed(requirement);
                    break;
                case DeclaredPermissionRequirement when http?.GetEndpoint()?.Metadata.GetMetadata<RequiredPermissionMetadata>() is { } declared
                    && http.GetEndpoint()!.Metadata.GetMetadata<IAllowAnonymous>() is null
                    && await permissions.HoldsAsync(context.User, declared.Permission, cancellationToken).ConfigureAwait(false):
                    context.Succeed(requirement);
                    await RememberRoleAsync(http, context.User, declared.Permission, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>
    /// Keeps on the request the role its permission was granted with (<see cref="AuthorizingRole"/>), for the audit log. The first permission of the
    /// request decides it: an endpoint declares one.
    /// </summary>
    private async Task RememberRoleAsync(HttpContext? http, ClaimsPrincipal user, PermissionCode permission, CancellationToken cancellationToken)
    {
        if (http is null || http.Features.Get<AuthorizingRole>() is not null)
        {
            return;
        }

        if (await permissions.AuthorizingRoleAsync(user, permission, cancellationToken).ConfigureAwait(false) is { } role)
        {
            http.Features.Set(new AuthorizingRole(role));
        }
    }
}

/// <summary>
/// The role the permission of the request was granted with (06 ENT-AuditEntry <c>ActorRole</c>): set by <see cref="PermissionAuthorizationHandler"/>
/// when it grants the permission of the endpoint, read by <see cref="HttpAuditActorAccessor"/>.
/// </summary>
/// <param name="Role">The role.</param>
internal sealed record AuthorizingRole(Role Role);

/// <summary>
/// The authorization of a permission about one employee (05 §4.6: <c>IAuthorizationService.AuthorizeAsync(user, employeeId, Permissions.ViewTimesheet)</c>,
/// with the code of the permission as the name of the policy): the employee must be in the scope of the caller for that permission. Inside the tenant only:
/// RLS keeps the employees of another tenant out of every query, and an endpoint answers 404 when this fails (07 §2.3), so it never tells whether the
/// employee exists.
/// </summary>
internal sealed class ScopeAuthorizationHandler(IServiceProvider services, IHttpContextAccessor http) : AuthorizationHandler<PermissionRequirement, EmployeeId>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement, EmployeeId resource)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);
        var cancellationToken = http.HttpContext?.RequestAborted ?? CancellationToken.None;

        // Resolved only here, like the roles: every request builds the handlers for the fallback policy, and the structure of the organization needs the database.
        var scope = await services.GetRequiredService<IScopeResolver>().ResolveAsync(context.User, requirement.Permission, cancellationToken).ConfigureAwait(false);
        if (await scope.IncludesAsync(resource, services.GetRequiredService<IEmployeeScopeFilter>(), cancellationToken).ConfigureAwait(false))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>
/// A policy named after each permission of the matrix (<c>Timesheet.View</c>): an authenticated caller who holds it, or, about one employee, who reaches
/// them. Any other name is the default provider's (the policies the host registers by name).
/// </summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    private static readonly Dictionary<string, AuthorizationPolicy> Policies = PermissionMatrix.Definitions.ToDictionary(
        static definition => definition.Permission.Value,
        static definition => new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(definition.Permission)).Build(),
        StringComparer.Ordinal);

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName) =>
        await base.GetPolicyAsync(policyName).ConfigureAwait(false) ?? Policies.GetValueOrDefault(policyName);
}

/// <summary>
/// The roles, permissions and scopes of the caller in the tenant of the request. A role that needs a second factor (06 ENT-Role <c>RequiresMfa</c>;
/// SEC-024) counts only when the session passed one (<c>amr</c> = <c>mfa</c>): a worker who signed in with a code and also holds a role of HR does not act
/// as HR, nor reach the employees of HR, until they sign in with their second factor.
/// </summary>
internal sealed class EffectivePermissions(IServiceProvider services) : IScopeResolver
{
    private (UserId Person, EmployeeId? Employee)? employeeOf;

    private ManagerReach? teamReach;

    /// <summary>The roles that count for this session (empty without a person or a tenant).</summary>
    public async ValueTask<IReadOnlyList<Role>> RolesAsync(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        [.. (await AssignmentsAsync(user, cancellationToken).ConfigureAwait(false)).Select(static assignment => assignment.Role).Distinct()];

    /// <summary>The effective permissions of this session, in the order of the matrix.</summary>
    public async ValueTask<IReadOnlyList<PermissionCode>> PermissionsAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var held = PermissionMatrix.PermissionsOf(await RolesAsync(user, cancellationToken).ConfigureAwait(false));
        return [.. PermissionMatrix.Definitions.Select(static definition => definition.Permission).Where(held.Contains)];
    }

    /// <summary>
    /// The effective permissions that a role of this session holds with a reach beyond the person themselves (<c>T</c>, <c>O</c>, <c>A</c>, a site,
    /// aggregates, an assisted access), in the order of the matrix: what the web of the people who manage others shows (09 §3.4, §3.5).
    /// </summary>
    public async ValueTask<IReadOnlyList<PermissionCode>> PermissionsOverOthersAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var roles = (await RolesAsync(user, cancellationToken).ConfigureAwait(false)).ToHashSet();
        return
        [
            .. PermissionMatrix.Definitions
                .Where(definition => definition.Grants.Any(grant => grant.Scope != PermissionScope.Self && roles.Contains(grant.Role)))
                .Select(static definition => definition.Permission),
        ];
    }

    public async ValueTask<bool> HoldsAsync(ClaimsPrincipal user, PermissionCode permission, CancellationToken cancellationToken) =>
        PermissionMatrix.Find(permission) is not null && (await PermissionsAsync(user, cancellationToken).ConfigureAwait(false)).Contains(permission);

    /// <summary>
    /// The role of this session the permission is used with, for the audit log (06 ENT-AuditEntry <c>ActorRole</c>): only a role that could have
    /// authorized whatever the request does, since the entry is append-only and a role named wrongly can never be corrected. The only role of the session
    /// that holds the permission authorized it. When several do, the scope of the request is the union of their reaches, and which one covered the thing
    /// it touched depends on that thing: only a role whose grant reaches the whole tenant covers anything, so <c>SUPUESTO</c> (BLK-F1-003 note, §7) the
    /// first of those in the order of the grants of the matrix (the columns of 07 §2.3), and null when none does (a role of a department and one of an
    /// employer: the column allows it, and naming either could be false). Null too when no role that counts holds it.
    /// </summary>
    public async ValueTask<Role?> AuthorizingRoleAsync(ClaimsPrincipal user, PermissionCode permission, CancellationToken cancellationToken)
    {
        if (PermissionMatrix.Find(permission) is not { } definition)
        {
            return null;
        }

        var assignments = await AssignmentsAsync(user, cancellationToken).ConfigureAwait(false);
        var holders = definition.Grants.Select(static grant => grant.Role).Where(role => assignments.Any(assignment => assignment.Role == role)).Distinct().ToList();
        if (holders.Count <= 1)
        {
            return holders.FirstOrDefault();
        }

        // The whole tenant never depends on the employee record of the person (Reach), so no lookup: a grant with a condition reaches nobody (ResolveAsync).
        return definition.Grants
            .Where(static grant => grant.Condition == PermissionCondition.None)
            .FirstOrDefault(grant => assignments.Any(
                assignment => assignment.Role == grant.Role && PermissionReach.Reach(grant.Scope, assignment, employee: null, ManagerReach.DirectReports).IsWholeTenant))
            ?.Role;
    }

    /// <summary>
    /// The union of the reach of each grant of the permission to a role that counts, bounded by the scope of its assignment. A grant with a condition
    /// (a grant of sensitive data, an explicit grant, a policy of the company, only the entries about devices) reaches nobody here: it fails closed, and the
    /// block that stores the condition reads its reach with <see cref="ResolveConditionalAsync"/> and evaluates it.
    /// </summary>
    public async ValueTask<EmployeeScope> ResolveAsync(ClaimsPrincipal user, PermissionCode permission, CancellationToken cancellationToken) =>
        (await ReachAsync(user, permission, PermissionCondition.None, audience: null, cancellationToken).ConfigureAwait(false)).Scope;

    /// <summary>
    /// The union of the reach of each grant of the permission, without a condition, to a role of <paramref name="audience"/> that counts for the session
    /// (the second factor of SEC-024 included), bounded by the scope of its assignment; null when none holds it.
    /// </summary>
    public async ValueTask<EmployeeScope?> ResolveAmongAsync(
        ClaimsPrincipal user, PermissionCode permission, IReadOnlyCollection<Role> audience, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audience);
        var (scope, held) = await ReachAsync(user, permission, PermissionCondition.None, audience, cancellationToken).ConfigureAwait(false);
        return held ? scope : null;
    }

    /// <summary>
    /// The union of the reach of each grant of the permission that needs <paramref name="condition"/>, to a role that counts, bounded by the scope of its
    /// assignment: what <see cref="ResolveAsync"/> leaves out until the caller evaluates the condition for each employee (a manager proposes corrections of
    /// their team only when the policy of that worker allows it, BLK-F1-019).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="condition"/> is <see cref="PermissionCondition.None"/>: that reach is <see cref="ResolveAsync"/>.</exception>
    public ValueTask<EmployeeScope> ResolveConditionalAsync(
        ClaimsPrincipal user, PermissionCode permission, PermissionCondition condition, CancellationToken cancellationToken) =>
        condition == PermissionCondition.None
            ? throw new ArgumentException("A grant without a condition is resolved by ResolveAsync.", nameof(condition))
            : ConditionalReachAsync(user, permission, condition, cancellationToken);

    private async ValueTask<EmployeeScope> ConditionalReachAsync(
        ClaimsPrincipal user, PermissionCode permission, PermissionCondition condition, CancellationToken cancellationToken) =>
        (await ReachAsync(user, permission, condition, audience: null, cancellationToken).ConfigureAwait(false)).Scope;

    /// <summary>
    /// The union of the reaches of the grants with <paramref name="condition"/> (of the roles of <paramref name="audience"/> only, when given), and whether
    /// a role of the session holds any of them.
    /// </summary>
    private async ValueTask<(EmployeeScope Scope, bool Held)> ReachAsync(
        ClaimsPrincipal user, PermissionCode permission, PermissionCondition condition, IReadOnlyCollection<Role>? audience, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (PermissionMatrix.Find(permission) is null || !UserId.TryParse(user.FindFirst(Claims.Subject)?.Value, out var person))
        {
            return (EmployeeScope.Nothing, false);
        }

        // The rules of the matrix are those of PermissionReach, which a job that acts for a person without a session applies too (BLK-F1-032 part 32i-1).
        return await PermissionReach.ResolveAsync(
            await AssignmentsAsync(user, cancellationToken).ConfigureAwait(false),
            permission,
            condition,
            audience,
            token => EmployeeAsync(person, token),
            TeamReachAsync,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The employee record of the person in the tenant, read once per request and only when a grant needs it.</summary>
    private async ValueTask<EmployeeId?> EmployeeAsync(UserId person, CancellationToken cancellationToken)
    {
        if (employeeOf is not { } known || known.Person != person)
        {
            var employee = await services.GetRequiredService<ITenantMembers>().GetEmployeeAsync(person, cancellationToken).ConfigureAwait(false);
            employeeOf = (person, employee);
            return employee;
        }

        return known.Employee;
    }

    /// <summary>How far the team of a manager goes in the tenant (<see cref="IManagerReachPolicy"/>), read once per request and only when a grant needs it.</summary>
    private async ValueTask<ManagerReach> TeamReachAsync(CancellationToken cancellationToken) =>
        teamReach ??= await services.GetRequiredService<IManagerReachPolicy>().GetAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>The valid assignments of the person in the tenant of the request whose role counts for this session.</summary>
    private async ValueTask<IReadOnlyList<AssignedRole>> AssignmentsAsync(ClaimsPrincipal user, CancellationToken cancellationToken)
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
        var assigned = await assignedRoles.GetAsync(person, cancellationToken).ConfigureAwait(false);
        return PermissionReach.Counting(assigned, PermissionReach.PassedSecondFactor(user));
    }
}
