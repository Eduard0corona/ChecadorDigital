using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The access of a person in the tenant of the current scope, read now and without a cache: the state of their membership, their employee record and
/// their valid roles (the derived <c>Manager</c> included), as <see cref="ITenantMembers"/> and <see cref="IAssignedRoles"/> give them to a request. For a
/// job that acts for a person without a session, in any host (the asynchronous export of a report resolves the scope of its requester again when it
/// generates, D54; BLK-F1-032 part 32i-1): which roles count for it is decided by its caller (<see cref="PermissionReach.Counting"/>).
/// </summary>
public interface IPersonAccess
{
    /// <summary>The access of <paramref name="user"/>; without an active membership, their status alone (no employee record, no role).</summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<PersonAccess> ReadAsync(UserId user, CancellationToken cancellationToken);
}

/// <summary>The access of a person in a tenant (<see cref="IPersonAccess"/>).</summary>
/// <param name="Status">The state of their membership.</param>
/// <param name="Employee">Their employee record while the membership is active; null otherwise or without one.</param>
/// <param name="Roles">Their valid roles while the membership is active; empty otherwise.</param>
public sealed record PersonAccess(TenantMemberStatus Status, EmployeeId? Employee, IReadOnlyList<AssignedRole> Roles);
