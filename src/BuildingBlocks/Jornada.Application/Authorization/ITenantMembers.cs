using Jornada.SharedKernel;

namespace Jornada.Application.Authorization;

/// <summary>
/// The people of the tenant of the current scope (06 ENT-TenantMembership, schema <c>identity</c>): a role is assigned only to one of them (RF-ADM-011),
/// and their employee record is the link between the person and the worker.
/// The schema belongs to the identity, so a module asks through this port and never maps it (05 §3.2).
/// </summary>
public interface ITenantMembers
{
    /// <summary>The state of the membership of the person in the tenant; <see cref="TenantMemberStatus.None"/> when they never belonged to it.</summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<TenantMemberStatus> GetStatusAsync(UserId user, CancellationToken cancellationToken);

    /// <summary>
    /// The employee record of the person in the tenant (the link of their membership, set by the activation of RF-ADM-008), only while the membership is
    /// <see cref="TenantMemberStatus.Active"/>: null for a person without one, or whose membership is invited, suspended or revoked. It gives the person
    /// their own records and, as direct manager, their team (05 §4.6).
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no tenant in the current scope.</exception>
    ValueTask<EmployeeId?> GetEmployeeAsync(UserId user, CancellationToken cancellationToken);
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
