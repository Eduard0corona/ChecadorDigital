using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Contracts.Approvals;

/// <summary>The module that owns the subject of an approval (06 ENT-ApprovalStep <c>SubjectModule</c>).</summary>
public enum ApprovalSubjectModule
{
    /// <summary>TimeTracking: punches and their corrections.</summary>
    TimeTracking,
}

/// <summary>
/// The type of the subject of an approval (06 ENT-ApprovalStep <c>SubjectType</c>): which record of its module the step decides. One provider of each
/// (<see cref="IApprovalSubjectProvider"/>) gives its summary.
/// </summary>
public enum ApprovalSubjectType
{
    /// <summary>A correction a worker asked for (<c>time.PunchCorrection</c> with origin <c>Employee</c>, RN-161).</summary>
    PunchCorrection,
}

/// <summary>
/// The kind of the subject for its route (06 ENT-ApprovalRoute <c>SubjectKind</c>: the types of a request, <c>PunchCorrection</c>, <c>OvertimeRatification</c>,
/// <c>Justification</c>, <c>WorkModeException</c>, <c>BusinessTrip</c>). Only the one this block needs for now.
/// </summary>
public enum ApprovalSubjectKind
{
    /// <summary>A correction a worker asked for (02 §5.3: "Corrección solicitada por el trabajador").</summary>
    PunchCorrection,
}

/// <summary>
/// The command of the approvals port that opens the approval of a subject of another module (ADR-020, 07 §5.2 <c>OpenApprovalV1</c> <i>(cmd)</i>): the
/// module that owns the subject writes it in the same transaction that creates the subject, and Requests freezes the route and opens its first step. It
/// travels through the outbox, at least once: Requests opens one step for each subject however many times it arrives. Only ids, enumerations and dates.
/// </summary>
/// <param name="SubjectModule">The module that owns the subject.</param>
/// <param name="SubjectType">The type of the subject.</param>
/// <param name="SubjectId">The subject (for a correction, <c>time.PunchCorrection.Id</c>).</param>
/// <param name="SubjectEmployeeId">The worker the subject is about: the beneficiary, whom nobody approves for themselves (RN-201).</param>
/// <param name="SubjectKind">The kind of the subject, which chooses its route.</param>
/// <param name="RequesterUserId">Who asked for it.</param>
/// <param name="EffectiveFrom">The first date the subject concerns (for a correction, the date of its workday), whose policies apply; null without one.</param>
/// <param name="EffectiveTo">The last date the subject concerns; null without one.</param>
public sealed record OpenApprovalV1(
    ApprovalSubjectModule SubjectModule,
    ApprovalSubjectType SubjectType,
    Guid SubjectId,
    EmployeeId SubjectEmployeeId,
    ApprovalSubjectKind SubjectKind,
    UserId RequesterUserId,
    LocalDate? EffectiveFrom,
    LocalDate? EffectiveTo);
