using Jornada.SharedKernel.Authorization;

namespace Jornada.Application.Authorization;

/// <summary>A role of a person in a tenant, with the organizational scope of its assignment (05 §4.6).</summary>
/// <param name="Role">The role (never a derived nor a platform role: those do not come from an assignment).</param>
/// <param name="Scope">The scope type.</param>
/// <param name="ScopeId">The employer, work site, department or team; null for <see cref="AssignmentScope.Tenant"/> and <see cref="AssignmentScope.Self"/>.</param>
public sealed record AssignedRole(Role Role, AssignmentScope Scope, Guid? ScopeId);
