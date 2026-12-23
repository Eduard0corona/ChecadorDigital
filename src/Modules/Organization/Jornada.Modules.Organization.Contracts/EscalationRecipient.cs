namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The category of whom an escalation about a workday of a worker goes to (RN-025, D59, D63; 07 §5.2 <c>recipient</c>), as
/// <see cref="IOrganizationQueries.GetEscalationRecipientAsync"/> decides it. A category, never a person: whoever delivers the notice resolves the people
/// and revalidates their authorization when it delivers.
/// </summary>
public enum EscalationRecipient
{
    /// <summary>The direct manager of the worker now, whose scope covers the date of the workday (D63).</summary>
    Manager = 0,

    /// <summary>HR: the worker has no direct manager now (a termination ended the assignment, D38), or the one they have now does not cover that date.</summary>
    Hr = 1,
}
