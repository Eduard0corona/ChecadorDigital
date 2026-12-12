using NodaTime;

namespace Jornada.Modules.Organization.Contracts.IntegrationEvents;

/// <summary>
/// The policy a value belongs to (06 ENT-PolicyValue <c>Policy</c>, 03 §12.3). The numbers are the wire format of the events: a new policy takes a new
/// number and none is renumbered.
/// </summary>
public enum PolicyValueArea
{
    /// <summary>Workdays, grace, reminders and disconnection.</summary>
    Attendance = 0,

    /// <summary>Clock, offline window, location, review thresholds and the rule of verification.</summary>
    Verification = 1,

    /// <summary>Overtime.</summary>
    Overtime = 2,

    /// <summary>Vacation.</summary>
    Vacation = 3,

    /// <summary>Corrections and the weekly summary.</summary>
    Correction = 4,

    /// <summary>Approvals.</summary>
    Approval = 5,

    /// <summary>Business trips and travel time.</summary>
    Travel = 6,

    /// <summary>Pay periods.</summary>
    PayPeriod = 7,

    /// <summary>Retention.</summary>
    Retention = 8,

    /// <summary>Reports.</summary>
    Reports = 9,
}

/// <summary>
/// The level a value of a policy is set at (06 ENT-PolicyValue <c>ScopeType</c>), from the least specific to the most specific (RN-220). The numbers are
/// the wire format of the events: a new level takes a new number and none is renumbered.
/// </summary>
public enum PolicyValueScope
{
    /// <summary>The whole organization (<c>ScopeId</c> is null).</summary>
    Tenant = 0,

    /// <summary>An employer.</summary>
    Employer = 1,

    /// <summary>A work site.</summary>
    WorkSite = 2,

    /// <summary>A team.</summary>
    Team = 3,

    /// <summary>A policy group.</summary>
    PolicyGroup = 4,

    /// <summary>One worker.</summary>
    Employee = 5,
}

/// <summary>
/// A value of a policy was saved (07 §5.2 <c>PolicyChangedV1</c>, RN-222): the key it sets may change for the workers of its level from
/// <paramref name="ValidFrom"/>, and the workdays from that day may need a recalculation (RN-223). Only ids, enumerations and the day (05 §3.5): the
/// key is text, so the event names the value and whoever consumes it reads the key and the value from it.
/// </summary>
/// <param name="PolicyValueId">The new value (06 ENT-PolicyValue).</param>
/// <param name="Policy">The policy of its key.</param>
/// <param name="ValidFrom">The first day it applies: the first day whose effective policy may change.</param>
/// <param name="ScopeType">The level it is set at.</param>
/// <param name="ScopeId">The employer, work site, team, group or worker; null for the whole organization.</param>
public sealed record PolicyChangedV1(Guid PolicyValueId, PolicyValueArea Policy, LocalDate ValidFrom, PolicyValueScope ScopeType, Guid? ScopeId);
