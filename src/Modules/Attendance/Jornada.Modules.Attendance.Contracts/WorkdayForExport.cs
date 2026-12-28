using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Attendance.Contracts;

/// <summary>
/// A calculated workday as the export for the authority writes it (<see cref="IAttendanceQueries.GetWorkdaysForExportAsync"/>, RF-AUT-002; BLK-F1-029
/// part 29f-3): what the calculation recorded in 06 ENT-WorkdayRecord about where the worker was placed, what the date was, when the workday began and
/// ended and how its minutes classify.
/// </summary>
/// <param name="Date">The date of the workday (<c>WorkdayDate</c>, RN-004).</param>
/// <param name="Ordinal">Its place among the workdays of its date, from 1 (<c>DoubleShift</c>, RN-005).</param>
/// <param name="EmployerId">The employer of the labour relation it was calculated under.</param>
/// <param name="WorkSiteId">The work site of the adscription it was calculated under.</param>
/// <param name="ReferenceTimeZone">The IANA zone that governs the date (RN-002): the zone of the reference time.</param>
/// <param name="WorkMode">The work mode of the date (RN-140): <c>OnSite</c>, <c>Remote</c> or <c>Field</c>.</param>
/// <param name="DayKind">The kind of the date (RN-041): <c>Workday</c>, <c>NonWorkingDay</c>, <c>RestDay</c> or <c>Holiday</c>.</param>
/// <param name="IsHoliday">Whether a mandatory rest day applies (RN-041).</param>
/// <param name="DesignatedToWork">Whether the worker is designated to work on that holiday (art. 75).</param>
/// <param name="WorkdayType">The classification that governs it (RN-045): <c>Day</c>, <c>Night</c> or <c>Mixed</c>.</param>
/// <param name="Start">Its first entry in force; null when it has none (an exit without its entry).</param>
/// <param name="End">Its last exit in force; null while it is open or when the exit is missing: an exit is never estimated.</param>
/// <param name="ScheduledMinutes">The scheduled minutes it carries (<c>S_d</c>, RN-040); 0 when it is not scheduled.</param>
/// <param name="GrossMinutes">The minutes from its first entry to its last exit.</param>
/// <param name="EffectiveMinutes"><c>W_d</c> (RN-026).</param>
/// <param name="ComputableBreakMinutes">The minutes of the breaks that count as time worked.</param>
/// <param name="NonComputableBreakMinutes">The minutes of the breaks that do not.</param>
/// <param name="ProvisionalMinutes">The part of <c>W_d</c> that rests on punches "en revisión" (RN-030).</param>
/// <param name="DisputedMinutes">The part of <c>W_d</c> resolved by the employer (RN-162).</param>
/// <param name="UnclassifiedBreakMinutes">
/// The real closed minutes of its breaks without their type ("pausa sin clasificar, cálculo provisional", RN-026): a pending concept, never a definitive
/// payment or deduction, and not their provisional part of <c>W_d</c>, which has no field yet (MET-018); null, unknown, when an older version calculated
/// it (part 16b of the alignment of BLK-F1-016).
/// </param>
/// <param name="OrdinaryMinutes">The ordinary minutes (RN-080); 0 until the block that classifies them.</param>
/// <param name="ExcessOverAgreedMinutes">The minutes beyond the agreed workday (RN-080, RN-082); 0 until that block.</param>
/// <param name="ExcessOverLegalMinutes">The minutes beyond the legal maximum (RN-082); 0 until that block.</param>
/// <param name="RestDayWorkMinutes">
/// The minutes worked on a rest day (art. 73): <c>min(W_d, L_d)</c> on a <c>RestDay</c> (RN-049), 0 on any other kind and in a row calculated before
/// BLK-F2-003 part 3j until its date is recalculated.
/// </param>
/// <param name="HolidayWorkMinutes">
/// The minutes worked on a mandatory rest day (art. 75): <c>min(W_d, L_d)</c> on a <c>Holiday</c> (RN-049), 0 on any other kind and in a row calculated
/// before BLK-F2-003 part 3j until its date is recalculated.
/// </param>
/// <param name="Flags">Its flags (RN-031), <c>NoAgreement</c>, <c>Exempt</c> and <c>UnclassifiedBreakPending</c> among them; always exported.</param>
/// <param name="CalculationVersion">The version of the calculation that wrote it (RN-222).</param>
/// <param name="RuleSetVersion">The set of rules in force it was calculated with (RN-222).</param>
/// <param name="PunchIds">
/// The punches the calculation put in it, the invalidated ones included (<c>SegmentsJson</c>, P-4), in the order it recorded them: where each punch row of
/// the export takes its workday date (<c>punch.workdayDate</c>, RN-004).
/// </param>
public sealed record WorkdayForExport(
    LocalDate Date,
    int Ordinal,
    Guid EmployerId,
    Guid WorkSiteId,
    string ReferenceTimeZone,
    string WorkMode,
    string DayKind,
    bool IsHoliday,
    bool DesignatedToWork,
    string WorkdayType,
    Instant? Start,
    Instant? End,
    int ScheduledMinutes,
    int GrossMinutes,
    int EffectiveMinutes,
    int ComputableBreakMinutes,
    int NonComputableBreakMinutes,
    int ProvisionalMinutes,
    int DisputedMinutes,
    int? UnclassifiedBreakMinutes,
    int OrdinaryMinutes,
    int ExcessOverAgreedMinutes,
    int ExcessOverLegalMinutes,
    int RestDayWorkMinutes,
    int HolidayWorkMinutes,
    WorkdayStates Flags,
    int CalculationVersion,
    string RuleSetVersion,
    IReadOnlyList<Guid> PunchIds);
