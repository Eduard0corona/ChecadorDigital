using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Reporting.Domain.Metrics;

/// <summary>The kind of a date (RN-041, 04 §2.2 <c>DayKind</c>).</summary>
internal enum DayKind
{
    /// <summary>A working day of the schedule.</summary>
    Workday,

    /// <summary>A day the schedule does not work that is not the weekly rest.</summary>
    NonWorkingDay,

    /// <summary>The weekly rest (art. 69).</summary>
    RestDay,

    /// <summary>A mandatory rest day (art. 74).</summary>
    Holiday,
}

/// <summary>The kind of the schedule of a date (RN-040…044, 04 §2.2 <c>ScheduleKind</c>).</summary>
internal enum ScheduleKind
{
    /// <summary>The same hours each week.</summary>
    Fixed,

    /// <summary>A cycle of shifts (RN-042).</summary>
    Rotating,

    /// <summary>A band with a target (RN-043).</summary>
    Flexible,

    /// <summary>"Sin horario" (RN-044, G1): never scheduled, never late, never absent.</summary>
    None,
}

/// <summary>The work mode of a date (RN-140, 04 §2.2 <c>EffectiveWorkMode</c>; never hybrid).</summary>
internal enum WorkMode
{
    /// <summary>At the work site.</summary>
    OnSite,

    /// <summary>Telework (art. 330-A).</summary>
    Remote,

    /// <summary>In the field or on a business trip (04 S-11).</summary>
    Field,
}

/// <summary>Where a worker stands with the agreement of register on a date (RN-168, 04 §2.2 <c>AgreementStatus</c>).</summary>
internal enum AgreementStatus
{
    /// <summary>They accepted the version in force.</summary>
    Accepted,

    /// <summary>A new version waits for their acceptance; they stay tied to the previous one (RN-168): not "sin convenio".</summary>
    PendingReacceptance,

    /// <summary>They never accepted one.</summary>
    WithoutAgreement,

    /// <summary>They declined it.</summary>
    Declined,
}

/// <summary>
/// A row of the daily fact as the metrics <c>met/v1</c> read it (04 §2.2, §3.0): the day of a worker on a date of a labour relation in force. A record of
/// its own, not the entity of EF (<c>Persistence/DailyEmployeeFact</c>): the metrics name the columns of 04 before every one of them exists in
/// <c>rep.DailyEmployeeFact</c> (BLK-F1-032 parts 32b-1…3), and the reader that fills this record decides how a column the row lacks arrives.
/// </summary>
/// <remarks>
/// A column whose source does not exist yet, or that an older row does not have, is null, never 0 (S2, S18): a metric that needs it is
/// <see cref="MetricValue.Unavailable"/>. Identifiers and minutes only: no name, time of a punch, place or free text (04 §2.2).
/// </remarks>
internal sealed record FactRow
{
    /// <summary>The worker.</summary>
    public required EmployeeId Employee { get; init; }

    /// <summary>The date (<c>WorkdayDate</c>, RN-004).</summary>
    public required LocalDate Date { get; init; }

    /// <summary>The IANA zone that governs the date (RN-002), already resolved.</summary>
    public required DateTimeZone ReferenceZone { get; init; }

    /// <summary>The employer of the labour relation in force on the date (RF-REP-011).</summary>
    public required Guid EmployerId { get; init; }

    /// <summary>The work site of the adscription in force on the date.</summary>
    public required Guid WorkSiteId { get; init; }

    /// <summary>The department of that adscription; null without one.</summary>
    public Guid? DepartmentId { get; init; }

    /// <summary>The direct manager on the date (D38); null until part 32b-1 brings it.</summary>
    public EmployeeId? ManagerEmployeeId { get; init; }

    /// <summary>Whether the labour relation is in force on the date (<c>E</c>); a dense row always is (04 S-01).</summary>
    public bool EmploymentActive { get; init; } = true;

    /// <summary>Whether the worker is subject to the register on the date (RN-241).</summary>
    public bool SubjectToRegistration { get; init; } = true;

    /// <summary>Whether a total exemption applies on the date (RN-241); always false until its block (S4).</summary>
    public bool IsExempt { get; init; }

    /// <summary>The kind of the date (RN-041).</summary>
    public required DayKind DayKind { get; init; }

    /// <summary>Whether the worker is designated to work on that holiday (art. 75).</summary>
    public bool DesignatedToWork { get; init; }

    /// <summary>The kind of the schedule of the date; null on a row written before part 32b-3 (see <see cref="MetricSets.InProg"/>).</summary>
    public ScheduleKind? ScheduleKind { get; init; }

    /// <summary>The work mode of the date (RN-140).</summary>
    public WorkMode WorkMode { get; init; }

    /// <summary><c>S_d</c> (RN-040): the scheduled minutes; 0 when the date is not scheduled.</summary>
    public int ScheduledMinutes { get; init; }

    /// <summary><c>W_d</c> (RN-026, RN-027): the effective minutes of the closed segments of the date.</summary>
    public int EffectiveMinutes { get; init; }

    /// <summary>The part of <c>W_d</c> that rests on punches "en revisión" (RN-030).</summary>
    public int ProvisionalMinutes { get; init; }

    /// <summary>The part of <c>W_d</c> resolved by the employer (RN-162).</summary>
    public int DisputedMinutes { get; init; }

    /// <summary>Some workday of the date has a missing punch open (RN-031 <c>Incomplete</c>).</summary>
    public bool IsIncomplete { get; init; }

    /// <summary>Some workday of the date rests on a punch "en revisión" (RN-031 <c>Provisional</c>).</summary>
    public bool IsProvisional { get; init; }

    /// <summary>Some value of the date was corrected (RN-031 <c>Corrected</c>).</summary>
    public bool IsCorrected { get; init; }

    /// <summary>Some value of the date was resolved by the employer (RN-031 <c>Disputed</c>, D14).</summary>
    public bool IsDisputed { get; init; }

    /// <summary>How many missing punches of the date stand (RN-025).</summary>
    public int MissingPunchOpenCount { get; init; }

    /// <summary>Some workday of the date carries <c>NoAgreement</c> (RN-031, RN-168); null until part 32b-3.</summary>
    public bool? NoAgreement { get; init; }

    /// <summary>Where the worker stands with the agreement on the date (RN-168); null until part 32b-3.</summary>
    public AgreementStatus? AgreementStatus { get; init; }

    /// <summary>The punches of the date in any status, including the ones added by correction (MET-041 <c>NM</c>); null until part 32b-3.</summary>
    public int? PunchCount { get; init; }

    /// <summary>The punches of the date that are <c>Valid</c> now; null until part 32b-3.</summary>
    public int? PunchValidCount { get; init; }

    /// <summary>The punches of the date that are <c>UnderReview</c> now (RN-030); null until part 32b-3.</summary>
    public int? PunchUnderReviewCount { get; init; }

    /// <summary>The punches of the date that entered as <c>UnderReview</c> (RN-144); null until part 32b-3.</summary>
    public int? PunchInitialUnderReviewCount { get; init; }

    /// <summary>The punches of the date that are <c>Invalidated</c> now (RN-170); null until part 32b-3.</summary>
    public int? PunchInvalidatedCount { get; init; }

    /// <summary>The punches of the date added by an accepted correction (RN-160); null until part 32b-3.</summary>
    public int? PunchByCorrectionCount { get; init; }
}
