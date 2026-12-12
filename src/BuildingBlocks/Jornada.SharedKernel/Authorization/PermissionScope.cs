namespace Jornada.SharedKernel.Authorization;

/// <summary>
/// How far a grant reaches (07 §2.3, 05 §4.6), stored in <c>plat.RolePermission.DefaultScope</c>. The organizational scope of a role comes from its
/// assignment (<c>org.RoleAssignment.ScopeType</c>); this is the reach the matrix gives the permission for that role.
/// </summary>
public enum PermissionScope
{
    /// <summary><c>S</c>: the data of the person themselves.</summary>
    Self,

    /// <summary><c>T</c>: the team of the manager or of the manager who delegates.</summary>
    Team,

    /// <summary><c>O</c>: the organizational scope of the assignment (employer, work site, department or team).</summary>
    Organization,

    /// <summary><c>A</c>: the whole tenant.</summary>
    Tenant,

    /// <summary><c>G</c>: aggregates with the minimum cell size only (D40).</summary>
    Aggregates,

    /// <summary>The work site of a kiosk (07 §2.3: "su centro").</summary>
    Site,

    /// <summary>The realm of the platform, outside the data of the tenants.</summary>
    Platform,

    /// <summary>The tenants that approved an assisted access still valid (RF-PLT-007), read only.</summary>
    SupportGrant,
}
