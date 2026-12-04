namespace Jornada.Modules.Organization.Domain.Policies;

/// <summary>The policy a key belongs to (06 ENT-PolicyValue <c>Policy</c>; 03 §0.1 and §12.3).</summary>
internal enum PolicyArea
{
    /// <summary>Attendance: workdays, grace, reminders, disconnection.</summary>
    Attendance,

    /// <summary>Verification: clock, offline window, location, review thresholds and the rule (06 <c>Verification.rule_id</c>).</summary>
    Verification,

    /// <summary>Overtime.</summary>
    Overtime,

    /// <summary>Vacation.</summary>
    Vacation,

    /// <summary>Corrections and the weekly summary.</summary>
    Correction,

    /// <summary>Approvals.</summary>
    Approval,

    /// <summary>Business trips and travel time.</summary>
    Travel,

    /// <summary>Pay periods.</summary>
    PayPeriod,

    /// <summary>Retention (06 lists it; its values live in <c>RetentionPolicy</c> and no key of this catalogue is of it yet).</summary>
    Retention,

    /// <summary>Reports (04 S-08, 06 §9.3).</summary>
    Reports,
}

/// <summary>
/// The level a value of a policy is set at (06 ENT-PolicyValue <c>ScopeType</c>), from the least specific to the most specific: the order of RN-220,
/// <c>Tenant → Employer → WorkSite → Team → PolicyGroup → Employee</c> (Team between the work site and the group: 03 S-21).
/// </summary>
internal enum PolicyScopeType
{
    /// <summary>The whole organization.</summary>
    Tenant,

    /// <summary>An employer.</summary>
    Employer,

    /// <summary>A work site.</summary>
    WorkSite,

    /// <summary>A team (03 S-21).</summary>
    Team,

    /// <summary>A policy group (06 ENT-PolicyGroup), by its priority.</summary>
    PolicyGroup,

    /// <summary>One worker: an exception for them.</summary>
    Employee,
}

/// <summary>Where an effective value comes from (RN-220: "la vista 'política efectiva' muestra el valor y su origen").</summary>
internal enum PolicyOrigin
{
    /// <summary>The default of the platform (03 §12.3): no level of the tenant sets the key.</summary>
    Default,

    /// <summary>The legal value in force (01 §5, <c>L.*</c>): no level of the tenant improves it.</summary>
    Law,

    /// <summary>The value of the whole organization.</summary>
    Tenant,

    /// <summary>The value of the employer of the worker.</summary>
    Employer,

    /// <summary>The value of the work site of the worker.</summary>
    WorkSite,

    /// <summary>The value of one of the teams of the worker.</summary>
    Team,

    /// <summary>The value of one of the policy groups of the worker.</summary>
    PolicyGroup,

    /// <summary>The value of the worker themselves.</summary>
    Employee,
}
