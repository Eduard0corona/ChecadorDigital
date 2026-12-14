using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance;

/// <summary>
/// The values of the attendance of a date that come from the schedule, the policies and the zone of the date (04 §2.2, MET-005; BLK-F1-032 part 32b-1),
/// for <see cref="AttendanceQueries.GetAttendanceDaysAsync"/>.
/// </summary>
internal static class AttendanceDays
{
    /// <summary>A schedule with its hours known in advance (04 §2.2 <c>ScheduleKind</c>).</summary>
    public const string Fixed = nameof(Fixed);

    /// <summary>A schedule of rotating shifts (04 §2.2): an assignment of a rotation (06 ENT-ShiftRotation; BLK-F2-003 part 3e).</summary>
    public const string Rotating = nameof(Rotating);

    /// <summary>A schedule of flexible hours (04 §2.2; templates <c>Flexible</c>, BLK-F2-003).</summary>
    public const string Flexible = nameof(Flexible);

    /// <summary>"Sin horario" (04 §2.2, RN-044): no assignment governs the date, or its template is <c>Unscheduled</c>.</summary>
    public const string None = nameof(None);

    /// <summary>
    /// The <c>ScheduleKind</c> of the date (04 §2.2) from the kind of its template (06 ENT-WorkSchedule <c>Kind</c>), or <c>Rotating</c> when an assignment
    /// of a rotation governs it, on a shift as on a rest position (BLK-F2-003 part 3e), also on a day of it with a change of shift. <c>SUPUESTO</c> of
    /// BLK-F2-003 part 3f: any other day with a change of shift (RN-040 step 1) is <c>Fixed</c>, a shift or rest known in advance, whatever the assignment it
    /// replaces on that day.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> 06 has the kinds <c>Fixed</c>, <c>WeeklyVariable</c>, <c>Flexible</c> and <c>Unscheduled</c>, and 04 <c>Fixed</c>, <c>Rotating</c>,
    /// <c>Flexible</c> and <c>None</c>. A <c>WeeklyVariable</c> template repeats the same hours every week, known in advance, so it is <c>Fixed</c>: what 04
    /// tells apart is whether the expected start is known (MET-011 evaluates <c>Fixed</c> and <c>Rotating</c> alike). No template of 06 is <c>Rotating</c>:
    /// a rotation is (06 ENT-ShiftRotation), whatever the kind of the template of its shift of the date.
    /// </remarks>
    /// <param name="schedule">The schedule of the date.</param>
    /// <exception cref="InvalidOperationException">The template has a kind 06 does not have (the check of <c>sched.WorkSchedule</c> refuses it).</exception>
    public static string ScheduleKind(ScheduleOfDay schedule)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (schedule.Unscheduled)
        {
            return None;
        }

        if (schedule.Assignment?.ShiftRotationId is not null)
        {
            return Rotating;
        }

        if (schedule.Override is not null)
        {
            return Fixed;
        }

        var kind = schedule.Assignment!.TemplateKind;
        return kind switch
        {
            "Fixed" or "WeeklyVariable" => Fixed,
            "Flexible" => Flexible,
            _ => throw new InvalidOperationException($"A template of kind '{kind}' is not a kind of 06 ENT-WorkSchedule."),
        };
    }

    /// <summary>The minute of the day of <paramref name="instant"/> in <paramref name="zone"/>, from 0 to 1439 (04 §2.2 <c>ShiftStartLocalMinute</c>).</summary>
    /// <param name="instant">The instant.</param>
    /// <param name="zone">The reference zone of the date.</param>
    public static int LocalMinute(Instant instant, DateTimeZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var time = instant.InZone(zone).TimeOfDay;
        return (time.Hour * 60) + time.Minute;
    }

    /// <summary>The end of <paramref name="date"/> in the zone named <paramref name="timeZone"/>: the start of the next date there.</summary>
    /// <param name="date">The date.</param>
    /// <param name="timeZone">The IANA name of its reference zone.</param>
    public static Instant EndOf(LocalDate date, string timeZone) => date.PlusDays(1).AtStartOfDayInZone(JornadaTzdb.Provider[timeZone]).ToInstant();

    /// <summary>
    /// How long after the expected start a worker without an entry is "sin registrar" (04 MET-005: <c>grace_in_minutes ?? reminder_in_minutes</c>), in
    /// whole minutes; null without policies (the worker is not placed for Organization that date).
    /// </summary>
    /// <param name="policies">The <c>Attendance</c> policies of the worker on the date.</param>
    public static int? RegistrationGrace(WorkdayPolicies? policies) =>
        policies is null ? null : (int)(policies.GraceIn ?? policies.ReminderIn).TotalMinutes;
}
