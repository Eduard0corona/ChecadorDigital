using Jornada.Modules.Requests.Contracts.Approvals;
using NodaTime;

namespace Jornada.Modules.Requests.Domain.Approvals;

/// <summary>The status of a step (06 ENT-ApprovalStep <c>Status</c>); the names are the values of the column (<c>RequestsVocabulary.StepStatuses</c>).</summary>
internal enum StepStatus
{
    /// <summary>Waiting for its decision.</summary>
    Pending,

    /// <summary>Approved, with or without changes.</summary>
    Approved,

    /// <summary>Rejected.</summary>
    Rejected,

    /// <summary>Left out of the chain (06); nothing leaves a step so yet.</summary>
    Skipped,

    /// <summary>Its subject no longer waits for it: nobody decided it.</summary>
    Cancelled,

    /// <summary>Another step of the same level took its place (a reassignment, RN-205, A-4).</summary>
    Superseded,
}

/// <summary>Who moves a step.</summary>
internal enum StepActor
{
    /// <summary>A person who may decide it (<see cref="ApprovalAuthority"/>).</summary>
    Approver,

    /// <summary>The system: the subject no longer waits (<c>CancelApprovalV1</c>, a cancelled or expired request) or the step is reassigned.</summary>
    System,
}

/// <summary>What a decision of a step does to its chain (RN-204).</summary>
/// <param name="Result">The decision that ends the chain; null when it goes on.</param>
/// <param name="NextLevel">The level that opens; null when the chain ends.</param>
/// <param name="ClosedByCounterproposal">
/// Whether an approval with changes (a counterproposal) ended the chain before its last level (part 4i-3b-2, <c>PA-F2-004-67</c> option (A)): the levels after
/// it never open.
/// </param>
internal sealed record ChainOutcome(ApprovalDecision? Result, byte? NextLevel, bool ClosedByCounterproposal = false)
{
    /// <summary>
    /// Whether the decision ends the chain (<c>ApprovalDecidedV1.Final</c>): a rejection at any level, the approval of the last one or an approval with
    /// changes at any level.
    /// </summary>
    public bool Final => Result is not null;
}

/// <summary>
/// The chain of the steps of a route (RN-204, RN-203, D14). Pure: the step and its route come from the caller.
/// </summary>
internal static class ApprovalChain
{
    /// <summary>
    /// Whether <paramref name="actor"/> may move a step from <paramref name="from"/> to <paramref name="to"/>. Only a pending step moves. A person approves
    /// or rejects it; the system cancels it or supersedes it, and never approves nor rejects it: no time running out decides for anybody (D14, RN-203).
    /// </summary>
    public static bool Allows(StepStatus from, StepStatus to, StepActor actor) =>
        from == StepStatus.Pending && (actor, to) is (StepActor.Approver, StepStatus.Approved or StepStatus.Rejected)
            or (StepActor.System, StepStatus.Cancelled or StepStatus.Superseded);

    /// <summary>
    /// What the decision of <paramref name="level"/> of a route of <paramref name="levelCount"/> levels does (RN-204): a rejection ends the chain rejected;
    /// the approval of the last level ends it approved and produces the effects; an approval with changes (a counterproposal) at any level ends it approved
    /// too, and the module of the subject takes the changes to the worker (part 4i-3b-2, <c>PA-F2-004-67</c> option (A): if another approval is needed
    /// later, the module opens a new round with <c>OpenApprovalV1</c>, another instance); any other approval opens the next level.
    /// </summary>
    /// <param name="level">The level decided.</param>
    /// <param name="levelCount">The levels of the route.</param>
    /// <param name="decision">The decision.</param>
    /// <param name="withChanges">Whether it approves with changes; a rejection never carries them, so it is ignored there.</param>
    /// <exception cref="ArgumentOutOfRangeException">A level outside the route.</exception>
    public static ChainOutcome AfterDecision(byte level, int levelCount, ApprovalDecision decision, bool withChanges = false)
    {
        if (level < 1 || level > levelCount)
        {
            throw new ArgumentOutOfRangeException(nameof(level), level, "A level of the route.");
        }

        return decision switch
        {
            ApprovalDecision.Rejected => new ChainOutcome(ApprovalDecision.Rejected, null),
            ApprovalDecision.Approved when level == levelCount => new ChainOutcome(ApprovalDecision.Approved, null),
            ApprovalDecision.Approved when withChanges => new ChainOutcome(ApprovalDecision.Approved, null, ClosedByCounterproposal: true),
            ApprovalDecision.Approved => new ChainOutcome(null, (byte)(level + 1)),
            _ => throw new ArgumentOutOfRangeException(nameof(decision), decision, "A decision of the port."),
        };
    }
}

/// <summary>Why a person may decide a step, or why not.</summary>
internal enum Authority
{
    /// <summary>The step is not theirs to decide.</summary>
    NotAssigned,

    /// <summary>It is, but it is about them, they asked for it or they decided an earlier level (RN-201): 403 <c>ConflictOfInterest</c>.</summary>
    ConflictOfInterest,

    /// <summary>They are its approver.</summary>
    Assignee,

    /// <summary>They are the delegate of its approver, while the delegation is in force; recorded "por delegación de X" (RN-202).</summary>
    Delegate,

    /// <summary>They delegated it, and keep the power to decide it (RN-202).</summary>
    Delegator,

    /// <summary>An escalation added them (RN-203).</summary>
    EscalationTarget,

    /// <summary>HR whose scope reaches the worker, who may resolve any request of it, on the record (A-4).</summary>
    HrOfScope,
}

/// <summary>A pending step as the check of who decides it sees it.</summary>
/// <param name="Kind">The kind of its subject.</param>
/// <param name="Assignment">Who it waits for.</param>
/// <param name="EscalatedTo">Who its escalations added.</param>
/// <param name="Conflicts">The worker and the requester of its subject.</param>
/// <param name="EarlierDeciders">Who decided the earlier levels of its route.</param>
/// <param name="RequireDistinctApprovers"><c>P.Approval.require_distinct_approvers</c>.</param>
internal sealed record DecisionStep(
    RouteSubjectKind Kind,
    Assignment Assignment,
    IReadOnlyList<Assignment> EscalatedTo,
    ConflictSet Conflicts,
    IReadOnlyList<Party> EarlierDeciders,
    bool RequireDistinctApprovers);

/// <summary>
/// Who may decide a step (RN-201, RN-202, RN-203, A-4): its approver, the delegate while the delegation is in force, the delegator, whoever an escalation
/// added and HR of the scope; never the worker, the requester or, with <c>require_distinct_approvers</c>, the decider of an earlier level, whatever part
/// they play: a delegation, an escalation or the power of HR never skips a conflict.
/// </summary>
internal static class ApprovalAuthority
{
    /// <summary>The part <paramref name="person"/> plays in <paramref name="step"/>, or why they may not decide it.</summary>
    /// <param name="step">The step.</param>
    /// <param name="person">Who wants to decide.</param>
    /// <param name="hrOfScope">Whether they are HR with the worker in their scope (<c>Approval.Decide</c> O or A).</param>
    /// <param name="on">Today, in the zone of the delegator.</param>
    /// <param name="delegations">The delegations of the tenant.</param>
    public static Authority Check(DecisionStep step, Party person, bool hrOfScope, LocalDate on, IEnumerable<ApprovalDelegation> delegations)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(delegations);
        var part = Part(step, person, hrOfScope, on, delegations);
        if (part == Authority.NotAssigned)
        {
            return part;
        }

        var conflict = step.Conflicts.Includes(person) || (step.RequireDistinctApprovers && step.EarlierDeciders.Any(earlier => earlier.IsSameAs(person)));
        return conflict ? Authority.ConflictOfInterest : part;
    }

    private static Authority Part(DecisionStep step, Party person, bool hrOfScope, LocalDate on, IEnumerable<ApprovalDelegation> delegations)
    {
        var assignment = step.Assignment;
        if (assignment.Approver is { } approver && approver.IsSameAs(person))
        {
            if (assignment.DelegatedFrom is not { } delegator)
            {
                return Authority.Assignee;
            }

            if (person.Employee is { } @delegate && delegations.Any(delegation => delegation.Delegate == @delegate && delegation.Covers(delegator, step.Kind, on)))
            {
                return Authority.Delegate;
            }
        }

        if (assignment.DelegatedFrom is { } from && person.Employee == from)
        {
            return Authority.Delegator;
        }

        if (step.EscalatedTo.Any(escalation => escalation.Approver is { } added && added.IsSameAs(person)))
        {
            return Authority.EscalationTarget;
        }

        return hrOfScope ? Authority.HrOfScope : Authority.NotAssigned;
    }
}

/// <summary>Which steps may go in a batch approval (RN-206, RF-INC-012; 07 API-Approvals <c>POST /approvals/batch-approve</c>).</summary>
internal static class BatchApproval
{
    /// <summary>
    /// Whether a step of <paramref name="kind"/> may be approved in a batch: permissions, vacations without a conflict and overtime; never a correction
    /// (its acceptance, approval or resolution) nor a justification.
    /// </summary>
    /// <remarks>
    /// <c>SUPUESTO:</c> 07 says "solo permisos, vacaciones sin conflicto y extra", narrower than RN-206: a <c>Leave</c> (which also holds legal licenses and
    /// disciplinary suspensions), a medical leave, a justification with or without a medical attachment, an exception of work mode and a trip go one by one.
    /// </remarks>
    /// <param name="kind">The kind of the subject.</param>
    /// <param name="vacationConflict">For a vacation, whether it has a conflict (an overlap or the limit of the team, RN-107).</param>
    public static bool Admits(RouteSubjectKind kind, bool vacationConflict) => kind switch
    {
        RouteSubjectKind.LateArrivalPermission or RouteSubjectKind.EarlyDeparture or RouteSubjectKind.HourlyLeave => true,
        RouteSubjectKind.Overtime or RouteSubjectKind.OvertimeRatification => true,
        RouteSubjectKind.Vacation => !vacationConflict,
        _ => false,
    };
}
