namespace Jornada.SharedKernel.Authorization;

/// <summary>A role that holds a permission, how far, and with what condition (a cell of the matrix of 07 §2.3).</summary>
/// <param name="Role">The role.</param>
/// <param name="Scope">How far the permission reaches for that role.</param>
/// <param name="Condition">What it needs besides the role.</param>
public sealed record PermissionGrant(Role Role, PermissionScope Scope, PermissionCondition Condition = PermissionCondition.None);
