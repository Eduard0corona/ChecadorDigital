using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts.IntegrationEvents;

/// <summary>
/// The objection of a worker to some days of a version of their weekly summary opened its one case for HR (07 §5.2
/// <c>TimesheetObjectionCaseOpenedV1</c>; D29, RN-188; BLK-F1-028 part 28e-1). Published in the same transaction as the case, the answer
/// <c>Objected</c> and its entry <c>TimesheetAcknowledged</c>. Notifications (N-35 to HR of the scope, part 28h) and Reporting consume it. Only the ids and
/// the week of 07 §5.2: never the objected dates nor anything the worker wrote.
/// </summary>
/// <param name="ObjectionCaseId">The case (06 ENT-TimesheetObjectionCase <c>Id</c>).</param>
/// <param name="TimesheetId">The version objected.</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WeekStart">The first date of the week (RN-006).</param>
public sealed record TimesheetObjectionCaseOpenedV1(Guid ObjectionCaseId, Guid TimesheetId, EmployeeId EmployeeId, LocalDate WeekStart);
