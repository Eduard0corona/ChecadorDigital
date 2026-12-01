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
}
