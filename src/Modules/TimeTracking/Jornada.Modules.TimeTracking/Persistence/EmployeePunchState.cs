using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.EmployeePunchState</c> (06 ENT-EmployeePunchState, 05 §13.4): one row per worker for the hot path, so the sequence and the detectors
/// read one row instead of the history. Suppressible (06 §5.1): the application inserts it and updates its state columns; only the retention role deletes
/// it, with the dissociation of the worker. The location cell (<c>ImpossibleTravel</c>) comes with its block (BLK-F1-010).
/// </summary>
internal sealed class EmployeePunchState : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    /// <summary>The last punch of the worker in the order of RN-021.</summary>
    public Guid LastPunchId { get; set; }

    /// <summary>Its type (<c>NearDuplicate</c>, RN-023).</summary>
    public string LastPunchType { get; set; } = string.Empty;

    /// <summary>Its trusted time (RN-007).</summary>
    public DateTime LastTrustedOccurredAtUtc { get; set; }

    /// <summary>
    /// <c>Off</c>, <c>Working</c> or <c>OnBreak</c>: where the sequence of RN-022 stands after the last punch, which gives the expected punches. <c>SUPUESTO:</c>
    /// 06 does not list it; the type of the last punch alone does not give it, because a punch out of sequence leaves the state as it was (a <c>ClockIn</c>
    /// during a break leaves the worker on the break).
    /// </summary>
    public string WorkState { get; set; } = string.Empty;

    /// <summary>
    /// When the open workday closes without its exit (RN-005): <c>min(fin programado + missing_clockout_grace_hours, ClockIn + open_workday_max_hours)</c>,
    /// fixed by the <c>ClockIn</c> that opened it; null when <see cref="WorkState"/> is <c>Off</c>. From then on the next punch reads the worker as out of
    /// any workday, so the entry of the next day after a forgotten exit is not out of sequence (RN-022 runs per workday). <c>SUPUESTO:</c> 06 has
    /// <c>OpenWorkdayDate</c>, whose date RN-004 assigns in the calculation; the punch path needs the instant instead.
    /// </summary>
    public DateTime? OpenWorkdayExpiresAtUtc { get; set; }

    /// <summary>The last change of the row.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
