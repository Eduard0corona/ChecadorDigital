using Jornada.SharedKernel;

namespace Jornada.Modules.Reporting.Persistence;

/// <summary>
/// A row of <c>rep.DailyEmployeeFact</c> (06 ENT-DailyEmployeeFact, 04 §2.2, 05 §11.1): the day of a worker on a date of a labour relation in force,
/// dense (04 S-01): a rest day, a holiday or a day without punches has its row too. A projection (06 §5.1): the attendance of the date rebuilds it
/// whole, and <see cref="FactVersion"/> grows with each rewrite (04 §2.7). Since BLK-F1-017 part 17f-1 only the measures of the core (10 BLK-F1-017):
/// the key and its versions, the structure in force, the calendar and the mode of the day, the scheduled and worked minutes and the flags of the
/// workdays; the other groups of 04 §2.2 arrive as nullable columns with their blocks (06 §3.11, BLK-F3-003). Labour data of a person by association
/// (R-LAB), without name, coordinates, IP or free text (04 §2.2).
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

    /// <summary>The kind of the date (RN-041).</summary>
    public string DayKind { get; set; } = "";

    public bool IsHoliday { get; set; }

    public bool DesignatedToWork { get; set; }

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

    /// <summary>How many workdays the date has: 0, 1 or 2 (<c>DoubleShift</c>, RN-005).</summary>
    public int WorkdayCount { get; set; }

    /// <summary>How many missing punches of the date stand (RN-025).</summary>
    public int MissingPunchOpenCount { get; set; }
}
