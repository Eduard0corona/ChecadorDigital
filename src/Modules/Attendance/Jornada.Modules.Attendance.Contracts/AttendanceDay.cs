using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts;

/// <summary>
/// The attendance of a worker on a date of a labour relation in force (<see cref="IAttendanceQueries.GetAttendanceDaysAsync"/>): where they were placed
/// and under whom, what the date was and what it scheduled, their standing before the agreement of register at its end, and the workdays calculated on
/// it, if any. What the daily fact projects (04 §2.2, BLK-F1-017 part 17f-2, BLK-F1-032 part 32b-1). Identifiers, values of the calendar and of the
/// schedule and minutes only: no time of a punch, no place, no name.
/// </summary>
/// <param name="Employee">The worker.</param>
/// <param name="Date">The date (<c>WorkdayDate</c>, RN-004).</param>
/// <param name="EmployerId">The employer of the labour relation in force on the date (RF-REP-011).</param>
/// <param name="WorkSiteId">The work site of the adscription in force on the date.</param>
/// <param name="DepartmentId">The department of that adscription; null without one.</param>
/// <param name="DayKind">The kind of the date (RN-041): <c>Workday</c>, <c>NonWorkingDay</c>, <c>RestDay</c> or <c>Holiday</c>.</param>
/// <param name="IsHoliday">Whether a mandatory rest day applies (RN-041), also on a rest day.</param>
/// <param name="DesignatedToWork">Whether the worker is designated to work on that holiday (art. 75).</param>
/// <param name="WorkMode">The work mode of the date (RN-140): <c>OnSite</c>, <c>Remote</c> or <c>Field</c>, never hybrid.</param>
/// <param name="ReferenceTimeZone">The IANA zone that governs the date (RN-002).</param>
/// <param name="ScheduledMinutes"><c>S_d</c> (RN-040): the scheduled minutes of the date; 0 when it is not scheduled.</param>
/// <param name="Workdays">The calculated workdays of the date by their place among them: none, one, or more than one (<c>DoubleShift</c>, RN-005).</param>
/// <param name="OpenMissingPunches">How many missing punches of the date stand (RN-025).</param>
/// <param name="Manager">The direct manager of the worker on the date (04 §2.2 <c>ManagerEmployeeId</c>, D38); null when none is assigned.</param>
/// <param name="ScheduleKind">
/// The kind of the schedule of the date (04 §2.2, RN-044): <c>Fixed</c>, <c>Rotating</c>, <c>Flexible</c> or <c>None</c> ("sin horario": no assignment,
/// or an <c>Unscheduled</c> template).
/// </param>
/// <param name="ScheduleTemplateId">
/// The template that governs the date (06 ENT-WorkSchedule, 04 §2.2); null when no assignment does. With a rotation (BLK-F2-003 part 3e), the template of
/// the shift of the date, and null on a rest position; with a change of shift (part 3f), the template of its shift, and null for rest.
/// </param>
/// <param name="ShiftStartLocalMinute">
/// The minute of the day, in the reference zone, at which the scheduled hours of the date start (04 §2.2, 0 to 1439); null when the date schedules no hours.
/// For a flexible day, the minute of its <c>ExpectedStart</c>, <c>LateRef</c> (RN-060; <c>SUPUESTO</c> 47 of BLK-F2-003).
/// </param>
/// <param name="ExpectedStart">
/// <c>ExpectedStart</c> (04 MET-005, RN-060): the instant the scheduled hours of the date start; null when it schedules none. Without permissions by hours
/// (BLK-F2-005), the start of the shift; for a flexible day, <c>LateRef</c> (RN-043, RN-060).
/// </param>
/// <param name="RegistrationGraceMinutes">
/// How long after <paramref name="ExpectedStart"/> a worker without an entry is "sin registrar" in the dashboard of the day (04 MET-005:
/// <c>grace_in_minutes ?? reminder_in_minutes</c>); null when the date schedules no hours.
/// </param>
/// <param name="AgreementStatus">
/// The standing of the worker before the agreement of register of the employer at the end of the date (04 §2.2, MET-045, RN-168): <c>Accepted</c>,
/// <c>PendingReacceptance</c>, <c>WithoutAgreement</c> or <c>Declined</c>.
/// </param>
/// <param name="AgreementVersion">The number of the last version of that agreement the worker had accepted by then (04 §2.2); null when none.</param>
public sealed record AttendanceDay(
    EmployeeId Employee,
    LocalDate Date,
    Guid EmployerId,
    Guid WorkSiteId,
    Guid? DepartmentId,
    string DayKind,
    bool IsHoliday,
    bool DesignatedToWork,
    string WorkMode,
    string ReferenceTimeZone,
    int ScheduledMinutes,
    IReadOnlyList<CalculatedWorkday> Workdays,
    int OpenMissingPunches,
    EmployeeId? Manager,
    string ScheduleKind,
    Guid? ScheduleTemplateId,
    int? ShiftStartLocalMinute,
    Instant? ExpectedStart,
    int? RegistrationGraceMinutes,
    string AgreementStatus,
    int? AgreementVersion)
{
    /// <summary>
    /// The real closed minutes of the breaks without their type of the workdays of the date, not their provisional part of <c>W_d</c> (RN-026 "Pausa sin
    /// clasificar"; part 16b of the alignment of
    /// BLK-F1-016): their sum when every workday knows them, null, unknown, when one does not (a double shift with a workday of an older version is not
    /// summed as if it had none); 0 on a date without workdays. <see cref="UnclassifiedBreakCoverage"/> says how many know them.
    /// </summary>
    public int? UnclassifiedBreakMinutes =>
        Workdays.All(static workday => workday.UnclassifiedBreakMinutes is not null) ? Workdays.Sum(static workday => workday.UnclassifiedBreakMinutes!.Value) : null;

    /// <summary>How many workdays of the date know their minutes of breaks without their type (the coverage of <see cref="UnclassifiedBreakMinutes"/>).</summary>
    public int UnclassifiedBreakCoverage => Workdays.Count(static workday => workday.UnclassifiedBreakMinutes is not null);
}

/// <summary>
/// A calculated workday of a date (06 ENT-WorkdayRecord): what calculated it, how it classifies, its minutes, its flags and the ids of the punches the
/// calculation put in it.
/// </summary>
/// <param name="Ordinal">Its place among the workdays of its date, from 1.</param>
/// <param name="CalculationVersion">The version of the calculation that wrote it (RN-222).</param>
/// <param name="RuleSetVersion">The set of rules in force it was calculated with (RN-222).</param>
/// <param name="WorkdayType">The classification that governs it (RN-045): <c>Day</c>, <c>Night</c> or <c>Mixed</c>.</param>
/// <param name="ActualWorkdayType">The real classification of its effective intervals (INV-07).</param>
/// <param name="GrossMinutes">The minutes from its first entry to its last exit.</param>
/// <param name="ComputableBreakMinutes">The minutes of the breaks that count as time worked.</param>
/// <param name="NonComputableBreakMinutes">The minutes of the breaks that do not.</param>
/// <param name="EarlyArrivalExcludedMinutes">The minutes before the shift that do not count (RN-027).</param>
/// <param name="EffectiveMinutes"><c>W_d</c> (RN-026).</param>
/// <param name="ProvisionalMinutes">The part of <c>W_d</c> that rests on punches "en revisión" (RN-030).</param>
/// <param name="DisputedMinutes">The part of <c>W_d</c> resolved by the employer (RN-162).</param>
/// <param name="UnclassifiedBreakMinutes">
/// The real closed minutes of its breaks without their type ("pausa sin clasificar, cálculo provisional", RN-026): neither deducted from <c>W_d</c> nor
/// credited as a break of a type, and not their provisional part of <c>W_d</c> (inside <paramref name="ProvisionalMinutes"/>; its breakdown is
/// pending); null, unknown, when an older version calculated it (part 16b of the alignment of BLK-F1-016).
/// </param>
/// <param name="Flags">Its flags (RN-031), <c>UnclassifiedBreakPending</c> among them.</param>
/// <param name="Punches">
/// The ids of its punches, the ones out of sequence included (P-4), and then of the invalidated ones that fall in it (RN-020, RN-021), as
/// <c>att.WorkdayRecord.SegmentsJson</c> keeps them: the punches of its date that <c>ITimeTrackingQueries.CountPunchesByDateAsync</c> counts (04 §2.2,
/// MET-041; BLK-F1-032 part 32b-3). Identifiers only.
/// </param>
public sealed record CalculatedWorkday(
    int Ordinal,
    int CalculationVersion,
    string RuleSetVersion,
    string WorkdayType,
    string ActualWorkdayType,
    int GrossMinutes,
    int ComputableBreakMinutes,
    int NonComputableBreakMinutes,
    int EarlyArrivalExcludedMinutes,
    int EffectiveMinutes,
    int ProvisionalMinutes,
    int DisputedMinutes,
    int? UnclassifiedBreakMinutes,
    WorkdayStates Flags,
    IReadOnlyList<Guid> Punches);
