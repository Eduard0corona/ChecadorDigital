namespace Jornada.Application.Authorization;

/// <summary>The organizational scope of a role assignment (05 §4.6, 06 ENT-RoleAssignment <c>ScopeType</c>).</summary>
public enum AssignmentScope
{
    /// <summary>The whole tenant (no scope id).</summary>
    Tenant,

    /// <summary>An employer (razón social).</summary>
    Employer,

    /// <summary>A work site.</summary>
    WorkSite,

    /// <summary>A department (and its subtree, with the closure table of BLK-F1-002).</summary>
    Department,

    /// <summary>A team.</summary>
    Team,

    /// <summary>The person themselves (no scope id).</summary>
    Self,
}
