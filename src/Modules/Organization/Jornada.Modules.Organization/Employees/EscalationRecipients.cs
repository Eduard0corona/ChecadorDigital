using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Employees;

/// <summary>The rule of <see cref="IOrganizationQueries.GetEscalationRecipientAsync"/> (RN-025, D63), without input or output so the unit tests reach it.</summary>
internal static class EscalationRecipients
{
    /// <summary>
    /// <see cref="EscalationRecipient.Manager"/> when there is a direct manager now (<paramref name="managerNow"/>) and they were also the direct manager
    /// on the date of the workday (<paramref name="managerOfDate"/>); <see cref="EscalationRecipient.Hr"/> otherwise.
    /// </summary>
    /// <param name="managerNow">The direct manager in force at the instant of the escalation, or null.</param>
    /// <param name="managerOfDate">The direct manager on the date of the workday, or null.</param>
    public static EscalationRecipient Of(EmployeeId? managerNow, EmployeeId? managerOfDate) =>
        managerNow is { } manager && managerOfDate == manager ? EscalationRecipient.Manager : EscalationRecipient.Hr;
}
