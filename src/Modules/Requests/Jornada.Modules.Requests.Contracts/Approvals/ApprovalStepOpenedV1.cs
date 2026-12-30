using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Contracts.Approvals;

/// <summary>
/// The event of the approvals port that says a step opened and waits for its approver (ADR-020 §3 and 07 §5.2 <c>ApprovalStepOpenedV1</c>: <c>stepId</c>,
/// <c>subjectType</c>, <c>subjectId</c>, <c>assigneeUserId</c>, <c>level</c>; consumer: Notifications). Requests writes it in the transaction that opens the
/// step. Only ids, an enumeration and the level (D26, PRV-002): who the step waits for is read from the step by its id.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 211 of the note (BLK-F2-004 part 4i-3a): <paramref name="AssigneeUserId"/> is the user the step names, which only a step of a specific
/// user has (06 ENT-ApprovalStep <c>AssigneeUserId</c>); a step of a manager (by their employee record) or of HR of the scope (a pool) carries null, and
/// the consumer resolves its recipients from the step. Since part 4i-3a it is written when a level after the first one opens; the first level and the
/// replacements of RN-205 do not write it yet.
/// </remarks>
/// <param name="StepId">The step that opened.</param>
/// <param name="SubjectType">The type of its subject.</param>
/// <param name="SubjectId">Its subject.</param>
/// <param name="AssigneeUserId">The user it waits for, when it names one; null for a manager or HR of the scope.</param>
/// <param name="Level">Its level in the route, from 1.</param>
public sealed record ApprovalStepOpenedV1(Guid StepId, ApprovalSubjectType SubjectType, Guid SubjectId, UserId? AssigneeUserId, byte Level);
