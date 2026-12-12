using Jornada.SharedKernel;

namespace Jornada.Modules.Reporting.Persistence;

/// <summary>
/// A row of <c>rep.DailyEmployeeFact</c> (06 ENT-DailyEmployeeFact, 04 §2.2, 05 §11.1): the day of a worker on a date of a labour relation in force,
/// dense (04 S-01): a rest day, a holiday or a day without punches has its row too. A projection (06 §5.1): the attendance of the date rebuilds it
/// whole, and <see cref="FactVersion"/> grows with each rewrite (04 §2.7). Since BLK-F1-017 part 17f-1 only the measures of the core (10 BLK-F1-017):
/// the key and its versions, the structure in force, the calendar and the mode of the day, the scheduled and worked minutes and the flags of the
/// workdays; the other groups of 04 §2.2 arrive as nullable columns with their blocks (06 §3.11, BLK-F3-003). BLK-F1-032 part 32b-3 adds, nullable and
/// without backfill (S18: a row written before says "sin dato" until its next write), the manager, the schedule and the expected start of the date, the
/// standing before the agreement of register and the punches of the date by their status. Labour data of a person by association (R-LAB), without
/// name, coordinates, IP or free text (04 §2.2).
/// </summary>
internal sealed class DailyEmployeeFact : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    /// <summary>The date (<c>WorkdayDate</c>, RN-004).</summary>
    public DateOnly WorkdayDate { get; set; }

    /// <summary>How many times the row was written, from 1 (04 §2.7); the token of concurrency of its rewrites.</summary>
    public int FactVersion { get; set; }

    /// <summary>The version of the calculation that wrote the workdays of the date (RN-222); null without workdays.</summary>
    public int? CalculationVersion { get; set; }

    /// <summary>The set of rules in force of those workdays (RN-222); null without workdays.</summary>
    public string? RuleSetVersion { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>The employer of the labour relation in force on the date (RF-REP-011).</summary>
    public Guid EmployerId { get; set; }

    /// <summary>The work site of the adscription in force on the date.</summary>
    public Guid WorkSiteId { get; set; }

    /// <summary>The department of that adscription, if any.</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>The direct manager on the date (04 §2.2, D38); null when none is assigned, or on a row written before part 32b-3.</summary>
    public EmployeeId? ManagerEmployeeId { get; set; }

    /// <summary>The kind of the date (RN-041).</summary>
    public string DayKind { get; set; } = "";

    public bool IsHoliday { get; set; }

    public bool DesignatedToWork { get; set; }

    /// <summary>
    /// The kind of the schedule of the date (04 §2.2, RN-044): <c>Fixed</c>, <c>Rotating</c>, <c>Flexible</c> or <c>None</c>; null on a row written before
    /// part 32b-3.
    /// </summary>
    public string? ScheduleKind { get; set; }

    /// <summary>The template that governs the date (04 §2.2); null without an assignment.</summary>
    public Guid? ScheduleTemplateId { get; set; }

    /// <summary>The minute of the day, in the reference zone, at which the scheduled hours start (04 §2.2, 0 to 1439); null when it schedules none.</summary>
    public int? ShiftStartLocalMinute { get; set; }

    /// <summary>
    /// <c>ExpectedStart</c> (04 MET-005, RN-060): the instant the scheduled hours of the date start, what the dashboard of the day compares the first
    /// entry with; null when it schedules none.
    /// </summary>
    public DateTime? ExpectedStartUtc { get; set; }

    /// <summary>The minute of the day of <see cref="ExpectedStartUtc"/> in the reference zone (04 §2.2 <c>ExpectedStartLocalMinute</c>).</summary>
    public int? ExpectedStartLocalMinute { get; set; }

    /// <summary>
    /// How long after <see cref="ExpectedStartUtc"/> a worker without an entry is "sin registrar" (04 MET-005: <c>grace_in_minutes ?? reminder_in_minutes</c>);
    /// null when the date schedules no hours.
    /// </summary>
    public int? RegistrationGraceMinutes { get; set; }

    /// <summary>
    /// The standing of the worker before the agreement of register at the end of the date (04 §2.2, MET-045, RN-168): <c>Accepted</c>,
    /// <c>PendingReacceptance</c>, <c>WithoutAgreement</c> or <c>Declined</c>; null on a row written before part 32b-3.
    /// </summary>
    public string? AgreementStatus { get; set; }

    /// <summary>The number of the last version of that agreement the worker had accepted by then (04 §2.2); null when none.</summary>
    public int? AgreementVersion { get; set; }

    /// <summary>The classification that governs the workdays of the date (RN-045); null without workdays.</summary>
    public string? WorkdayType { get; set; }

    /// <summary>The real classification of their effective intervals (INV-07); null without workdays.</summary>
    public string? ActualWorkdayType { get; set; }

    /// <summary>The IANA zone of the day (RN-002, RN-003).</summary>
    public string ReferenceTimeZone { get; set; } = "";

    /// <summary>The work mode of the day (RN-140; never hybrid).</summary>
    public string EffectiveWorkMode { get; set; } = "";

    /// <summary><c>S_d</c> (RN-040); 0 when the day is not scheduled.</summary>
    public int ScheduledMinutes { get; set; }

    public int GrossMinutes { get; set; }

    public int ComputableBreakMinutes { get; set; }

    public int NonComputableBreakMinutes { get; set; }

    public int EarlyArrivalExcludedMinutes { get; set; }

    /// <summary><c>W_d</c> (RN-026).</summary>
    public int EffectiveMinutes { get; set; }

    public int ProvisionalMinutes { get; set; }

    public int DisputedMinutes { get; set; }

    /// <summary>The flags of RN-031, of any workday of the date.</summary>
    public bool IsOpen { get; set; }

    public bool IsIncomplete { get; set; }

    public bool IsProvisional { get; set; }

    public bool IsCorrected { get; set; }

    public bool IsDisputed { get; set; }

    public bool IsPostClose { get; set; }

    /// <summary>Whether some workday of the date carries <c>NoAgreement</c> (04 §2.2, RN-031, RN-168); null on a row written before part 32b-3.</summary>
    public bool? NoAgreement { get; set; }

    /// <summary>How many workdays the date has: 0, 1 or 2 (<c>DoubleShift</c>, RN-005).</summary>
    public int WorkdayCount { get; set; }

    /// <summary>How many missing punches of the date stand (RN-025).</summary>
    public int MissingPunchOpenCount { get; set; }

    /// <summary>
    /// The punches the calculation put on the date, in any status, the ones an accepted correction added included (04 §2.2, MET-041 <c>NM</c>). Null, with
    /// the five counts below, on a row written before part 32b-3.
    /// </summary>
    public int? PunchCount { get; set; }

    /// <summary>Of them, the ones whose status in force is <c>Valid</c> (RN-180).</summary>
    public int? PunchValidCount { get; set; }

    /// <summary>Of them, the ones whose status in force is <c>UnderReview</c> (RN-030).</summary>
    public int? PunchUnderReviewCount { get; set; }

    /// <summary>Of them, the ones that entered as <c>UnderReview</c> (RN-144), whatever they are now.</summary>
    public int? PunchInitialUnderReviewCount { get; set; }

    /// <summary>Of them, the ones whose status in force is <c>Invalidated</c> (RN-170).</summary>
    public int? PunchInvalidatedCount { get; set; }

    /// <summary>Of them, the ones an accepted <c>AddPunch</c> created (RN-160).</summary>
    public int? PunchByCorrectionCount { get; set; }
}
