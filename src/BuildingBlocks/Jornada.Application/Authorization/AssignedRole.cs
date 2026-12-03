using Jornada.SharedKernel.Authorization;

namespace Jornada.Application.Authorization;

/// <summary>A role of a person in a tenant, with the organizational scope of its assignment (05 §4.6), or a role derived from the structure.</summary>
/// <param name="Role">The role: an assignable one, or the derived <c>Manager</c> with the scope <see cref="AssignmentScope.Self"/> (it comes from the closure of direct managers, D38); never a platform role.</param>
/// <param name="Scope">The scope type.</param>
/// <param name="ScopeId">The employer, work site, department or team; null for <see cref="AssignmentScope.Tenant"/> and <see cref="AssignmentScope.Self"/>.</param>
public sealed record AssignedRole(Role Role, AssignmentScope Scope, Guid? ScopeId);
