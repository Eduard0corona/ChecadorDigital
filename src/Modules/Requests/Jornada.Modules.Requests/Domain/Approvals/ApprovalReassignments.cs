namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>Why a reassignment of a step is refused (07 API-Approvals <c>POST /approvals/{stepId}/reassign</c>; A-4, RN-205, RN-201, D14).</summary>
internal enum ReassignmentRefusal
{
    /// <summary>It is admitted.</summary>
    None,

    /// <summary>Who reassigns is the worker or the requester of the subject (RN-201): 403 <c>ConflictOfInterest</c>.</summary>
    ReassignerInConflict,

    /// <summary>The step no longer waits for a decision: decided, cancelled or already superseded (409 <c>InvalidStateTransition</c>).</summary>
    NotPending,

    /// <summary>The new approver is the worker or the requester of the subject (RN-201, A-1): 403 <c>ConflictOfInterest</c>.</summary>
    TargetInConflict,

    /// <summary>The step already waits for that person, or for HR of the scope (409 <c>InvalidStateTransition</c>).</summary>
    SameApprover,

    /// <summary>
    /// The new approver does not hold <c>Approval.Decide</c> over the worker of the step (SEC-028: their scope does not reach them), so the step is never
    /// theirs (409 <c>InvalidStateTransition</c>).
    /// </summary>
    TargetMayNotDecide,
}

/// <summary>
/// The reassignment of a pending step by HR of its scope or an administrator (A-4, RN-205; BLK-F2-004 part 4d-2), pure: the step, who it waits for, who
/// reassigns and the new approver come from the caller. Reassigning never decides (D14): the step is superseded, as the system does after a change of
/// manager (part 4d-1), and a new pending step of the same level waits for the new approver.
/// </summary>
internal static class ApprovalReassignments
{
    /// <summary>
    /// Whether <paramref name="reassigner"/> may give the step to <paramref name="target"/>, or why not, in this order: the reassigner in conflict, the
    /// step no longer pending, the target in conflict, the same approver as now, and a target who may not decide.
    /// </summary>
    /// <param name="status">The status of the step.</param>
    /// <param name="current">Who the step waits for now.</param>
    /// <param name="target">Who it would wait for: HR of the scope or a specific user, without a delegation.</param>
    /// <param name="conflicts">The worker and the requester of its subject.</param>
    /// <param name="reassigner">Who reassigns.</param>
    /// <param name="targetMayDecide">Whether the specific user holds <c>Approval.Decide</c> with a scope that reaches the worker; true for HR of the scope.</param>
    /// <exception cref="ArgumentException">A target that is a manager of the chain, a specific user without a person, or a delegation.</exception>
    public static ReassignmentRefusal Check(
        StepStatus status, Assignment current, Assignment target, ConflictSet conflicts, Party reassigner, bool targetMayDecide)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(conflicts);
        if (target is not { Kind: ApproverKind.HrOfScope, Approver: null } and not { Kind: ApproverKind.SpecificUser, Approver: not null }
            || target.DelegatedFrom is not null)
        {
            throw new ArgumentException("A step is reassigned to HR of the scope or to one user, never to a manager of the chain nor by delegation.", nameof(target));
        }

        if (conflicts.Includes(reassigner))
        {
            return ReassignmentRefusal.ReassignerInConflict;
        }

        // D14: only the system supersedes a step, and only a pending one; a person approves or rejects it. HR asks for it, and nobody decides it.
        if (!ApprovalChain.Allows(status, StepStatus.Superseded, StepActor.System))
        {
            return ReassignmentRefusal.NotPending;
        }

        if (target.Approver is { } person && conflicts.Includes(person))
        {
            return ReassignmentRefusal.TargetInConflict;
        }

        // A delegated step waits for its delegate on behalf of the delegator; giving it to the delegate again moves nothing (SUPUESTO 43).
        if (target.IsSameAs(current))
        {
            return ReassignmentRefusal.SameApprover;
        }

        return target.Kind == ApproverKind.SpecificUser && !targetMayDecide ? ReassignmentRefusal.TargetMayNotDecide : ReassignmentRefusal.None;
    }
}

/// <summary>
/// Why a step is reassigned (07 <c>reassign</c>: "con motivo"): a closed catalog, never free text, kept in the <c>Reason</c> of its entry of the audit log
/// (<c>PA-F2-004-15</c>, option (b); <c>SUPUESTO</c> 47 of the note of BLK-F2-004).
/// </summary>
internal static class ApprovalReassignmentReasons
{
    /// <summary>The name of the field of the body.</summary>
    public const string Property = "reasonCode";

    /// <summary>The approver is not available: an absence, a leave, they left the company or they have no access.</summary>
    public const string ApproverUnavailable = "ApproverUnavailable";

    /// <summary>The step reached someone it should not have (a chart out of date, a route that changed).</summary>
    public const string WrongApprover = "WrongApprover";

    /// <summary>The approver has an interest in the subject the system cannot see (a relative, someone involved).</summary>
    public const string ApproverConflict = "ApproverConflict";

    /// <summary>Another reason of the catalog of the company, without free text.</summary>
    public const string Other = "Other";

    /// <summary>The codes of the catalog, in the order the contract lists them.</summary>
    public static IReadOnlyList<string> Codes { get; } = [ApproverUnavailable, WrongApprover, ApproverConflict, Other];

    /// <summary>Whether <paramref name="code"/> is a code of the catalog (case and spelling as written here).</summary>
    /// <param name="code">The code, or null.</param>
    public static bool IsCode(string? code) => code is not null && Codes.Contains(code, StringComparer.Ordinal);
}
