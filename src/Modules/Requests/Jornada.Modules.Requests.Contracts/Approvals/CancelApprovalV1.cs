namespace Jornada.Modules.Requests.Contracts.Approvals;

/// <summary>Why the module of a subject cancels its approval (ADR-020 <c>CancelApprovalV1</c> <c>reason</c>).</summary>
public enum ApprovalCancelReason
{
    /// <summary>Another subject took its place: a new request or a proposal of the employer of the same record (RN-160).</summary>
    Superseded,
}

/// <summary>
/// The command of the approvals port that cancels the pending approval of a subject that no longer waits for it (ADR-020 <c>CancelApprovalV1</c>; BLK-F1-019
/// part 19h-2): the module that owns the subject writes it in the same transaction that takes the subject out of its pending status, and Requests cancels
/// its pending steps. It travels through the outbox, at least once: a subject without a pending step cancels nothing. Only ids and enumerations.
/// </summary>
/// <param name="SubjectType">The type of the subject.</param>
/// <param name="SubjectId">The subject (for a correction, <c>time.PunchCorrection.Id</c>).</param>
/// <param name="Reason">Why it is cancelled.</param>
public sealed record CancelApprovalV1(ApprovalSubjectType SubjectType, Guid SubjectId, ApprovalCancelReason Reason);
