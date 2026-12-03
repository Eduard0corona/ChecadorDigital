using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The roles of a person in the tenant of the current scope, assigned in <c>org.RoleAssignment</c> and valid today, and the derived <c>Manager</c> while
/// their employee record has a direct report (05 §4.6, D38). Loaded per request from SQL with a cache of 60 seconds (05 §8.5): roles never travel in the
/// token, and a change is effective within a minute.
/// </summary>
public interface IAssignedRoles
{
    /// <summary>The valid roles of the person; empty when there are none (no role, no permission: denied by default).</summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<IReadOnlyList<AssignedRole>> GetAsync(UserId user, CancellationToken cancellationToken);
}
