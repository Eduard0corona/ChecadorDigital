using System.Security.Claims;
using Jornada.SharedKernel.Authorization;

namespace Jornada.Application.Authorization;

/// <summary>
/// Which employees a person reaches with a permission in the tenant of the current scope (05 §4.6, <c>IScopeResolver.Resolve(user, permission)</c>): the
/// union, over the roles that count for the session (the second factor of SEC-024 included), of the reach the matrix gives each grant of the permission,
/// bounded by the scope of the assignment of the role.
/// </summary>
public interface IScopeResolver
{
    /// <summary>The scope; <see cref="EmployeeScope.Nothing"/> without a person, a tenant or a role that holds the permission.</summary>
    ValueTask<EmployeeScope> ResolveAsync(ClaimsPrincipal user, PermissionCode permission, CancellationToken cancellationToken);

    /// <summary>
    /// The reach of the grants of the permission that need <paramref name="condition"/> (07 §2.3: "si política"), which <see cref="ResolveAsync"/> leaves
    /// out: the caller evaluates the condition for each employee in it before acting on them. <see cref="EmployeeScope.Nothing"/> when no role of the
    /// session holds such a grant.
    /// </summary>
    /// <param name="user">The caller.</param>
    /// <param name="permission">The permission.</param>
    /// <param name="condition">The condition, never <see cref="PermissionCondition.None"/>.</param>
    /// <param name="cancellationToken">Cancels the resolution.</param>
    ValueTask<EmployeeScope> ResolveConditionalAsync(
        ClaimsPrincipal user, PermissionCode permission, PermissionCondition condition, CancellationToken cancellationToken);
}
