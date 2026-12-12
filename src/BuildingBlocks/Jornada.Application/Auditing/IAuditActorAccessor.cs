using System.Net;

namespace Jornada.Application.Auditing;

/// <summary>
/// Who is doing the action in progress, for the audit log (the <c>[E]</c> block of 06 §2 and ENT-AuditEntryNetwork). The host fills it: the API from the
/// validated token and the connection, the Worker as the system. Read only by <see cref="IAuditTrail"/>; never logged.
/// </summary>
public interface IAuditActorAccessor
{
    /// <summary>The actor of the action in progress.</summary>
    AuditActorContext Current { get; }
}

/// <summary>The actor of an audited action and its network.</summary>
/// <param name="Kind"><c>User</c>, <c>System</c>, <c>Kiosk</c> or <c>Support</c> (06 §2).</param>
/// <param name="UserId">The global pseudonymous id of the person, or null for the system.</param>
/// <param name="Role">The code of the role the action was done with, or null when the host cannot tell.</param>
/// <param name="SupportGrantId">The grant of an assisted access (06 ENT-SupportGrant), or null.</param>
/// <param name="IpAddress">The IP the request came from (<c>compl.AuditEntryNetwork</c>, deleted after a year, 08 D13), or null.</param>
/// <param name="UserAgent">The user agent of the request, or null. At most 256 characters are kept.</param>
public sealed record AuditActorContext(string Kind, Guid? UserId, string? Role, Guid? SupportGrantId, IPAddress? IpAddress, string? UserAgent)
{
    /// <summary>The platform itself: a job, a reaction to an event, a migration. No person, no network.</summary>
    public static AuditActorContext System { get; } = new("System", null, null, null, null, null);

    /// <inheritdoc />
    public override string ToString() => $"AuditActorContext {{ Kind = {Kind} }}";
}

/// <summary>
/// The actor of a host where no person acts (the Worker: jobs and reactions to events): always the system. A host registers it explicitly. There is no
/// default on purpose: a host that forgot its accessor would record the actions of people as actions of the system (fail-open), so the audit log refuses
/// to record without one.
/// </summary>
public sealed class SystemAuditActorAccessor : IAuditActorAccessor
{
    /// <inheritdoc />
    public AuditActorContext Current => AuditActorContext.System;
}
