using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Requests.Contracts.Approvals;

/// <summary>What the approver decided about a step (ADR-020 <c>ApprovalDecidedV1</c> <c>decision</c>).</summary>
public enum ApprovalDecision
{
    /// <summary>Approved, as it was or with the <c>changes</c> of the approver (07 API-Approvals <c>POST /approvals/{stepId}/approve</c>).</summary>
    Approved,

    /// <summary>Rejected, with a comment (07 API-Approvals <c>POST /approvals/{stepId}/reject</c>).</summary>
    Rejected,
}

/// <summary>
/// The event of the approvals port that tells the module that owns a subject what was decided about it (ADR-020, 07 §5.2 <c>ApprovalDecidedV1</c>; BLK-F1-019
/// part 19h-3): Requests writes it in the same transaction that decides the step, and the module applies the decision to its aggregate, once per step
/// however many times it arrives. Only ids, enumerations, instants and the typed <c>changes</c> of 07 API-Approvals; never the comment of the approver,
/// which stays in <c>req.RequestNote</c>.
/// </summary>
/// <param name="StepId">The step decided.</param>
/// <param name="SubjectType">The type of its subject.</param>
/// <param name="SubjectId">Its subject.</param>
/// <param name="Decision">What was decided.</param>
/// <param name="Final">Whether the decision ends the route (always true for the route of one level of part 19h-3; BLK-F2-004 adds the others).</param>
/// <param name="DecisionPayloadJson">
/// The canonical <c>changes</c> of an approval with changes, as the module of the subject validated them (<see cref="ApprovalSubjectVerdict.Changes"/>),
/// never the body as it was sent; null without changes.
/// </param>
/// <param name="DecidedByUserId">Who decided, so the module records its actor.</param>
/// <param name="DecidedByEmployeeId">
/// The employee record of who decided, null for a person without one (BLK-F1-019 part 19h-3b): the module of the subject checks RN-201 and the relation of
/// the approver with the worker without reading the identities of the tenant, which the worker host does not read.
/// </param>
/// <param name="DecidedAt">When, by the trusted clock of the server.</param>
public sealed record ApprovalDecidedV1(
    Guid StepId,
    ApprovalSubjectType SubjectType,
    Guid SubjectId,
    ApprovalDecision Decision,
    bool Final,
    string? DecisionPayloadJson,
    UserId DecidedByUserId,
    EmployeeId? DecidedByEmployeeId,
    Instant DecidedAt);
