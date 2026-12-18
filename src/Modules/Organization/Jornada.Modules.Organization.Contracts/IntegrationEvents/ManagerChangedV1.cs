using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Organization.Contracts.IntegrationEvents;

/// <summary>
/// A field of 06 ENT-ManagerAssignment that a change of manager changed (07 §5.2: "campos cambiados (nombres de campo, no valores)"). The numbers are the
/// wire format of the events: a new field takes a new number and none is renumbered.
/// </summary>
public enum ManagerAssignmentField
{
    /// <summary>The direct manager (<c>ManagerEmployeeId</c>).</summary>
    ManagerEmployeeId = 0,
}

/// <summary>
/// A worker got a new direct manager (07 §5.2 <c>ManagerChangedV1</c>; RF-ADM-009, D38, RN-205): the assignment in force ended the day before
/// <paramref name="EffectiveDate"/> and another one starts that day. Requests moves the pending steps of the worker that the chain of managers decides
/// (RN-205). Only the worker, the day and the names of the fields that changed, never their values (05 §3.5): whoever needs the manager reads it from
/// <c>IOrganizationQueries</c>, as it is in force when the event arrives.
/// </summary>
/// <param name="EmployeeId">The worker whose direct manager changed.</param>
/// <param name="EffectiveDate">The first day with the new manager: today or before at the work site of the worker (a change is never for a later day).</param>
/// <param name="ChangedFields">The fields of the assignment that changed.</param>
public sealed record ManagerChangedV1(EmployeeId EmployeeId, LocalDate EffectiveDate, IReadOnlyList<ManagerAssignmentField> ChangedFields);
