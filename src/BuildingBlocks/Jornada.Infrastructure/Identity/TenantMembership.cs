namespace Jornada.Infrastructure.Identity;

/// <summary>
/// The link between a <see cref="JornadaUser"/> and a tenant, and optionally the employee of that person in it (06 §3.2, ENT-TenantMembership). A person
/// chooses the tenant when signing in and the token carries a single <c>tenant_id</c> (05 §8.1). Only ids: the schema <c>identity</c> has no row-level
/// security (06 §4.2) and its access is limited by permissions.
/// </summary>
public sealed class TenantMembership
{
    /// <summary>The user.</summary>
    public Guid UserId { get; set; }

    /// <summary>The tenant.</summary>
    public Guid TenantId { get; set; }

    /// <summary>The employee of the user in the tenant, when there is one.</summary>
    public Guid? EmployeeId { get; set; }

    /// <summary>The state of the membership.</summary>
    public MembershipStatus Status { get; set; } = MembershipStatus.Invited;

    /// <summary>When it was activated.</summary>
    public DateTime? ActivatedAtUtc { get; set; }

    /// <summary>When it was revoked.</summary>
    public DateTime? RevokedAtUtc { get; set; }
}

/// <summary>The state of a membership (06 §3.2).</summary>
public enum MembershipStatus
{
    /// <summary>Invited, not activated yet.</summary>
    Invited,

    /// <summary>The user can sign in to the tenant.</summary>
    Active,

    /// <summary>Temporarily without access.</summary>
    Suspended,

    /// <summary>Without access for good.</summary>
    Revoked,
}
