namespace Jornada.SharedKernel.Authorization;

/// <summary>A permission of the matrix with the group of endpoints it belongs to and the roles that hold it.</summary>
/// <param name="Permission">The permission.</param>
/// <param name="Group">The group of 07 §3 (<c>API-*</c>), the tag of its operations.</param>
/// <param name="ChangesData">Whether it changes data (a read-only role, such as the auditor, never holds one that changes data of others).</param>
/// <param name="Grants">The roles that hold it.</param>
public sealed record PermissionDefinition(PermissionCode Permission, string Group, bool ChangesData, IReadOnlyList<PermissionGrant> Grants);
