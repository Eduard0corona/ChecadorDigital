using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

/// <summary>Where a correction stands (06 ENT-PunchCorrection <c>Status</c>, RN-187). The numbers are the wire format of the events: a new status takes a new number.</summary>
public enum CorrectionStatusCode
{
    /// <summary>Proposed by the employer: waits for the worker (RN-161, RN-163).</summary>
    PendingEmployee = 0,

    /// <summary>Requested by the worker: waits for its approver (RN-161).</summary>
    PendingApproval = 1,

    /// <summary>Agreed: it changes the value in force (RN-162, RN-165).</summary>
    Accepted = 2,

    /// <summary>Rejected by the worker or by the approver.</summary>
    Rejected = 3,

    /// <summary>The worker did not answer in time; never an acceptance (D14).</summary>
    NoResponse = 4,

    /// <summary>Resolved by HR without the agreement of the worker (RN-164): it changes the value in force, disputed.</summary>
    EmployerResolved = 5,

    /// <summary>Withdrawn, or replaced by a new correction of the same punch (RN-160).</summary>
    Withdrawn = 6,
}

/// <summary>
/// A correction was proposed or requested (07 §5.2 <c>CorrectionProposedV1</c>): its fact <c>CorrectionProposed</c> is in the chain of the worker.
/// Notifications tells the worker (RF-COR-002 CA1, D26: a generic text); Attendance may show the workday with a correction pending, which changes nothing
/// until it is applied (RN-165). Only ids, a day and an enumeration (05 §3.5).
/// </summary>
/// <param name="CorrectionId">The correction (06 ENT-PunchCorrection).</param>
/// <param name="EmployeeId">The worker whose record it corrects.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="Status">Its first status: <c>PendingEmployee</c> for a proposal of the employer.</param>
public sealed record CorrectionProposedV1(Guid CorrectionId, EmployeeId EmployeeId, LocalDate WorkdayDate, CorrectionStatusCode Status);

/// <summary>
/// The status of a correction changed by an answer (07 §5.2 <c>CorrectionRespondedV1</c>): accepted, rejected, approved, withdrawn, replaced or out of time.
/// Its fact <c>CorrectionResponded</c> is in the chain of the worker. Only ids, a day and an enumeration (05 §3.5).
/// </summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="EmployeeId">The worker whose record it corrects.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="Status">Its status after the answer.</param>
public sealed record CorrectionRespondedV1(Guid CorrectionId, EmployeeId EmployeeId, LocalDate WorkdayDate, CorrectionStatusCode Status);

/// <summary>
/// HR resolved a correction the worker rejected or did not answer (07 §5.2 <c>CorrectionResolvedV1</c>; RN-164, D14): it is <c>EmployerResolved</c>, applied
/// and in dispute, and its fact <c>CorrectionResolved</c> is in the chain of the worker. Notifications tells the worker (RN-164: "notificación al trabajador
/// con la justificación", which the worker reads in the detail; D26: a generic text); the workdays it changes are recalculated by the events of the change
/// itself (<see cref="WorkdayInputsChangedV1"/>, <see cref="PunchRecordedV1"/> or those of a change of status). Only ids, a day and an enumeration (05 §3.5).
/// </summary>
/// <param name="CorrectionId">The correction.</param>
/// <param name="EmployeeId">The worker whose record it corrects.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="Status">Its status after the resolution: <c>EmployerResolved</c>.</param>
public sealed record CorrectionResolvedV1(Guid CorrectionId, EmployeeId EmployeeId, LocalDate WorkdayDate, CorrectionStatusCode Status);

/// <summary>
/// A proposal still waits for the worker and its reminder is due (RN-163 <c>reminders_days_before</c>; 05 §9.2 <c>CorrectionDeadlineJob</c>):
/// Notifications reminds the worker (D26: a generic text), in their work window (RN-150). Only ids, a day, a number and the deadline (05 §3.5).
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> 07 §5.2 has no event for the reminders of <c>CorrectionDeadlineJob</c>; this one is proposed in the note of BLK-F1-019 (part 19f). A
/// job is delivered at least once, so its consumer keeps one reminder per <see cref="CorrectionId"/>, <see cref="ResponseDueAt"/> and
/// <see cref="DaysBefore"/>.
/// </remarks>
/// <param name="CorrectionId">The correction.</param>
/// <param name="EmployeeId">The worker whose record it corrects, who is reminded.</param>
/// <param name="WorkdayDate">The workday it corrects.</param>
/// <param name="DaysBefore">The days before the last day the worker may answer (RN-163: 3 and 1 by default).</param>
/// <param name="ResponseDueAt">The last instant the worker may answer.</param>
public sealed record CorrectionReminderDueV1(Guid CorrectionId, EmployeeId EmployeeId, LocalDate WorkdayDate, int DaysBefore, Instant ResponseDueAt);
