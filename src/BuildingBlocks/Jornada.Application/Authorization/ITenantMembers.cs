using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The people of the tenant of the current scope (06 ENT-TenantMembership, schema <c>identity</c>): a role is assigned only to one of them (RF-ADM-011).
/// The schema belongs to the identity, so a module asks through this port and never maps it (05 §3.2).
/// </summary>
public interface ITenantMembers
{
    /// <summary>The state of the membership of the person in the tenant; <see cref="TenantMemberStatus.None"/> when they never belonged to it.</summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken);
}

/// <summary>The state of the membership of a person in a tenant (06 §3.2).</summary>
public enum TenantMemberStatus
{
    /// <summary>The person never belonged to the tenant (or belongs to another one only).</summary>
    None,

    /// <summary>Invited, not activated yet.</summary>
    Invited,

    /// <summary>Can sign in to the tenant.</summary>
    Active,

    /// <summary>Temporarily without access.</summary>
    Suspended,

    /// <summary>Without access for good; their history in the tenant stays.</summary>
    Revoked,
}
