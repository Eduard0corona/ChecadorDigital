using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

/// <summary>What changed among the inputs of a workday (07 §5.2 <c>reason</c>). The numbers are the wire format of the events: a new reason takes a new number.</summary>
public enum WorkdayInputsChange
{
    /// <summary>A punch was recorded.</summary>
    PunchRecorded = 0,

    /// <summary>The status of a punch changed after it was recorded (RN-180): a punch "en revisión" counts provisionally (RN-030).</summary>
    PunchStatusChanged = 1,

    /// <summary>A correction was applied (RN-164): the effective time, type or status of a punch changed, and so may the days of its old and new times.</summary>
    CorrectionApplied = 2,
}

/// <summary>
/// The inputs of the workdays of a worker from <paramref name="From"/> to <paramref name="To"/> changed (07 §5.2 <c>WorkdayInputsChangedV1</c>, 05 §11.2):
/// Attendance queues their recalculation (<c>att.RecalcQueue</c>, which coalesces bursts by worker and day). Only the worker, the days and the reason.
/// </summary>
/// <param name="EmployeeId">The worker.</param>
/// <param name="From">The first day whose workday may change.</param>
/// <param name="To">The last one; the same day when only one may change.</param>
/// <param name="Reason">What changed.</param>
public sealed record WorkdayInputsChangedV1(EmployeeId EmployeeId, LocalDate From, LocalDate To, WorkdayInputsChange Reason);
