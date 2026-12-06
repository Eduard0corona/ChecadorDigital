namespace Jornada.Modules.Attendance.Contracts;

/// <summary>
/// Marker of the Attendance contracts assembly (05 §3.3). Queries, integration events and DTOs that other modules may consume go here: since BLK-F1-017
/// the event <c>WorkdayRecalculatedV1</c> (07 §5.2) and, since part 17f-2, the attendance by date (<see cref="IAttendanceQueries"/>). It lets hosts and architecture tests locate the assembly with
/// <c>typeof(AttendanceContracts).Assembly</c>.
/// </summary>
public static class AttendanceContracts;
