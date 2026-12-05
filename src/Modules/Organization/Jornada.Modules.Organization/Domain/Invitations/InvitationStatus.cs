namespace Jornada.Modules.Organization.Domain.Invitations;

/// <summary>Where the invitation of a worker stands (06 ENT-Invitation <c>Status</c>, RF-ADM-008: invited, active, without activating after N days).</summary>
internal enum InvitationStatus
{
    /// <summary>Sent and waiting for the worker: the only open state (one per worker at a time).</summary>
    Sent,

    /// <summary>The worker activated their account with its code (<c>MembershipActivatedV1</c>).</summary>
    Activated,

    /// <summary>Its code reached its 7 days without being used.</summary>
    Expired,

    /// <summary>Human resources cancelled it, or replaced it with a new one.</summary>
    Revoked,
}
