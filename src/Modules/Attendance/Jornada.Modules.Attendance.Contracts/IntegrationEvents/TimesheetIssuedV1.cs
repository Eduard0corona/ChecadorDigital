using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts.IntegrationEvents;

/// <summary>
/// A version of the weekly summary of a worker was issued (07 §5.2 <c>TimesheetIssuedV1</c>; RN-169, D21, D37; BLK-F1-028 part 28d-1): the first one of
/// its week, or a new one because the content of the week changed. Published once per version, in the same transaction that writes it; Notifications (N-24)
/// and Reporting are its consumers. Only the ids and the week of 07 §5.2: never the content, a name or a time of a punch.
/// </summary>
/// <param name="TimesheetId">The version (06 ENT-Timesheet <c>Id</c>).</param>
/// <param name="EmployeeId">The worker.</param>
/// <param name="WeekStart">The first date of the week (RN-006).</param>
public sealed record TimesheetIssuedV1(Guid TimesheetId, EmployeeId EmployeeId, LocalDate WeekStart);
