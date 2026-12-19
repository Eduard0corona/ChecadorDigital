using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts.IntegrationEvents;

/// <summary>The answer a version of the weekly summary got (06 ENT-TimesheetAcknowledgement <c>Response</c>, RN-188): never an acceptance by silence (D14).</summary>
public enum TimesheetResponseCode
{
    /// <summary>The worker said "Estoy de acuerdo".</summary>
    Acknowledged,

    /// <summary>The worker objected to some dates: one case for HR (D29).</summary>
    Objected,

    /// <summary>The term passed without an answer: written by the system, never an acceptance.</summary>
    NoResponse,
}

/// <summary>
/// A version of the weekly summary of a worker got its one answer (07 §5.2 <c>TimesheetRespondedV1</c>; RN-188, D14): from BLK-F1-028 part 28d-2 the
/// <c>NoResponse</c> the system writes when its term ends, and from part 28e the agreement or objection of the worker. Published in the same transaction as
/// the row of the answer and its entry <c>TimesheetAcknowledged</c>. Notifications and Reporting (the share without answer of RF-REP-010, part 28i) are its
/// consumers. Only the ids, the week and the answer of 07 §5.2: never the content nor the objected dates.
/// </summary>
/// <param name="TimesheetId">The version answered (06 ENT-Timesheet <c>Id</c>).</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WeekStart">The first date of the week (RN-006).</param>
/// <param name="Response">The answer.</param>
public sealed record TimesheetRespondedV1(Guid TimesheetId, EmployeeId EmployeeId, LocalDate WeekStart, TimesheetResponseCode Response);
