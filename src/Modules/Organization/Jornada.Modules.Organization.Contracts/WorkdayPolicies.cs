using NodaTime;

namespace Jornada.Modules.Organization.Contracts;

/// <summary>
/// The values of the <c>Attendance</c> policies that the calculation of a workday reads (03 §12.3, BLK-F1-017), each one by the hierarchy of RN-220 for
/// the worker on a date, or the default of 03 §12.3 (<see cref="IOrganizationQueries.GetWorkdayPoliciesAsync"/>). Values of the company, never personal data.
/// </summary>
/// <param name="AssociationWindow"><c>Attendance.workday_association_window_minutes</c> (RN-004; 240 min by default).</param>
/// <param name="MergeGap"><c>Attendance.segment_merge_gap_hours</c> (RN-005; 6 h by default).</param>
/// <param name="MissingClockOutGrace"><c>Attendance.missing_clockout_grace_hours</c> (RN-005; 4 h by default).</param>
/// <param name="OpenWorkdayMax"><c>Attendance.open_workday_max_hours</c> (RN-005; 16 h by default, 1 or more).</param>
/// <param name="DuplicateWindow"><c>Attendance.duplicate_window_seconds</c> (RN-023; 60 s by default, at most 60).</param>
/// <param name="BreakOverrunGrace"><c>Attendance.break_overrun_grace_minutes</c> (RN-026; 0 min by default).</param>
/// <param name="EarlyArrivalCounts"><c>Attendance.early_arrival_counts</c> (RN-027, RN-071; true by default).</param>
/// <param name="GraceIn">
/// <c>Attendance.grace_in_minutes</c> (RN-061; none by default, NRM-047): the tolerance of the entry. With <paramref name="ReminderIn"/>, what tells the
/// dashboard of the day when a worker scheduled is "sin registrar" (04 MET-005; BLK-F1-032 part 32b-1).
/// </param>
/// <param name="ReminderIn"><c>Attendance.reminder_in_minutes</c> (RN-069; 10 min by default): the reminder of the entry after the expected start.</param>
public sealed record WorkdayPolicies(
    Duration AssociationWindow,
    Duration MergeGap,
    Duration MissingClockOutGrace,
    Duration OpenWorkdayMax,
    Duration DuplicateWindow,
    Duration BreakOverrunGrace,
    bool EarlyArrivalCounts,
    Duration? GraceIn,
    Duration ReminderIn);
