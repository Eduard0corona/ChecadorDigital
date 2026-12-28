using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.WorkdayRecord</c> (06 ENT-WorkdayRecord, glossary <c>WorkdayRecord</c>): a workday of a worker as the calculation of BLK-F1-016 gives it.
/// A projection (06 §5.1, RN-223): rebuildable from the punches in force, the schedule and the values of its date, so the recalculation (BLK-F1-017 part
/// 17c) replaces it whole; <see cref="CalculationVersion"/> and <see cref="RuleSetVersion"/> say what calculated it (RN-222). Labour data of a person by
/// association (R-LAB): they are dissociated with the worker.
/// </summary>
internal sealed class WorkdayRecord : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    /// <summary>The date of the workday (RN-004).</summary>
    public DateOnly WorkdayDate { get; set; }

    /// <summary>Its place among the workdays of its date, from 1; above 1, <c>DoubleShift</c> (RN-005).</summary>
    public int Ordinal { get; set; }

    /// <summary>The employer of the worker on the date.</summary>
    public Guid EmployerId { get; set; }

    /// <summary>The work site of the worker on the date.</summary>
    public Guid WorkSiteId { get; set; }

    /// <summary>The department of the worker on the date, if any.</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>The pay period of the date, once BLK-F3-001 keeps them.</summary>
    public Guid? PayPeriodId { get; set; }

    /// <summary>The IANA zone of the workday, fixed by its first entry (RN-003).</summary>
    public string ReferenceTimeZone { get; set; } = "";

    /// <summary>The work mode of the date (RN-140).</summary>
    public string WorkMode { get; set; } = "";

    /// <summary>The kind of the date (RN-041).</summary>
    public string DayKind { get; set; } = "";

    public bool IsHoliday { get; set; }

    public bool IsDesignatedToWork { get; set; }

    /// <summary>The classification that governs (RN-045).</summary>
    public string WorkdayType { get; set; } = "";

    /// <summary>The real classification of the effective intervals (INV-07).</summary>
    public string ActualWorkdayType { get; set; } = "";

    public Guid? ScheduleVersionId { get; set; }

    public DateTime? ExpectedStartUtc { get; set; }

    public DateTime? ExpectedEndOrdinaryUtc { get; set; }

    public DateTime? FirstClockInUtc { get; set; }

    public DateTime? LastClockOutUtc { get; set; }

    /// <summary><c>S_d</c>.</summary>
    public int ScheduledMinutes { get; set; }

    public int GrossMinutes { get; set; }

    public int ComputableBreakMinutes { get; set; }

    public int NonComputableBreakMinutes { get; set; }

    public int EarlyArrivalExcludedMinutes { get; set; }

    /// <summary><c>W_d</c>.</summary>
    public int EffectiveMinutes { get; set; }

    public int ProvisionalMinutes { get; set; }

    public int DisputedMinutes { get; set; }

    /// <summary>
    /// The minutes of the breaks taken without their type (RN-026 "Pausa sin clasificar"): their real closed time inside closed segments, the floor of the
    /// total once (since <c>CalculationVersion</c> 5, part 16b of the alignment of BLK-F1-016). Null is unknown: a row of an older version, or one written
    /// by the code of the previous version while both run (expand); 0 only when version 5 says there is none. Read it with
    /// <c>WorkdayRecords.UnclassifiedBreakMinutesOf</c>, which answers null for an older version whatever the column keeps.
    /// </summary>
    public int? UnclassifiedBreakMinutes { get; set; }

    /// <summary>
    /// Zero until the block that calculates it, like the minutes of early departure and of permissions (BLK-F2-005), of absence (BLK-F2-010) and the
    /// ordinary, excess and emergency minutes (BLK-F2-011).
    /// </summary>
    public int LateMinutes { get; set; }

    public int EarlyDepartureMinutes { get; set; }

    public int PermissionMinutes { get; set; }

    public int AbsenceMinutes { get; set; }

    public int OrdinaryMinutes { get; set; }

    public int ExcessOverAgreedMinutes { get; set; }

    public int ExcessOverLegalMinutes { get; set; }

    public int EmergencyMinutes { get; set; }

    /// <summary><c>min(W_d, L_d)</c> on a <c>RestDay</c> (RN-049; since BLK-F2-003 part 3j); zero on any other kind and in a row of an older version.</summary>
    public int RestDayWorkMinutes { get; set; }

    /// <summary><c>min(W_d, L_d)</c> on a <c>Holiday</c> (RN-049; since BLK-F2-003 part 3j); zero on any other kind and in a row of an older version.</summary>
    public int HolidayWorkMinutes { get; set; }

    /// <summary><c>SundayWork</c>: <c>W_d &gt; 0</c> and the date is a Sunday (RN-049; since BLK-F2-003 part 3j); false in a row of an older version.</summary>
    public bool IsSundayWork { get; set; }

    /// <summary>The flags of RN-031.</summary>
    public bool IsOpen { get; set; }

    /// <summary>
    /// While the workday is open, its deadline (RN-005); null otherwise. <c>SUPUESTO:</c> not a column of 06 ENT-WorkdayRecord: <c>MissingPunchDetectionJob</c>
    /// finds with it the open workdays whose deadline passed, which no change of their inputs would recalculate (BLK-F1-017 part 17d-2).
    /// </summary>
    public DateTime? OpenUntilUtc { get; set; }

    public bool IsIncomplete { get; set; }

    public bool IsProvisional { get; set; }

    public bool IsCorrected { get; set; }

    public bool IsDisputed { get; set; }

    public bool IsPostClose { get; set; }

    public bool HasNoAgreement { get; set; }

    public bool IsExempt { get; set; }

    /// <summary>
    /// The cause <c>UnclassifiedBreakPending</c> of <see cref="IsProvisional"/> (RN-026, RN-031; since <c>CalculationVersion</c> 5, part 16b): false in a row
    /// of an older version, and <c>WorkdayRecords.StatusOf</c> never reads it there.
    /// </summary>
    public bool IsUnclassifiedBreakPending { get; set; }

    public Guid? AgreementVersionId { get; set; }

    public Guid? LateArrivalNoticeId { get; set; }

    /// <summary>The segments, breaks and anomalies of the workday (JSON).</summary>
    public string SegmentsJson { get; set; } = "";

    /// <summary>The minutes by calendar date (RN-049; JSON).</summary>
    public string CalendarSplitJson { get; set; } = "";

    /// <summary>The policies and legal values the calculation used (RN-222; JSON).</summary>
    public string PolicyVersionsJson { get; set; } = "";

    /// <summary>The version of the calculation (the engine) that wrote the row.</summary>
    public int CalculationVersion { get; set; }

    /// <summary>The set of rules in force that the row was calculated with (RN-222).</summary>
    public string RuleSetVersion { get; set; } = "";

    /// <summary>How many times the row was calculated, from 1.</summary>
    public int Revision { get; set; }

    /// <summary>What made the last calculation (the reason of the queue).</summary>
    public string LastRecalcReason { get; set; } = "";

    public DateTime CalculatedAtUtc { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
