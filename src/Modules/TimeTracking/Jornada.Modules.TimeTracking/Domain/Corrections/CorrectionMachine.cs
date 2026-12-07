namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>What a person or the system does to a correction already proposed (the events of RN-187 after the first one).</summary>
internal enum CorrectionAction
{
    /// <summary>The approver approves the request of the worker as it was (RN-187 "Aprobar sin cambios").</summary>
    ApproveAsIs,

    /// <summary>The approver changes the request of the worker: a linked counterproposal takes its place (RN-187 "Aprobar con cambios").</summary>
    ApproveWithChanges,

    /// <summary>The approver rejects the request of the worker, with a comment (RN-187 "Rechazar" from <c>PendingApproval</c>).</summary>
    RejectRequest,

    /// <summary>The worker accepts the proposal, with the evidence of RN-161.</summary>
    Accept,

    /// <summary>The worker rejects the proposal, with a comment and maybe another value (RN-187 "Rechazar" from <c>PendingEmployee</c>).</summary>
    Reject,

    /// <summary>The time to answer runs out (RN-163).</summary>
    Expire,

    /// <summary>Its proposer, or HR after a rejection or no response, withdraws it (RN-187 "Retirar").</summary>
    Withdraw,

    /// <summary>A new correction of the same punch takes its place (RN-160: "una nueva propuesta pasa la anterior a <c>Withdrawn</c>").</summary>
    Supersede,

    /// <summary>HR resolves it without the agreement of the worker (RN-164).</summary>
    Resolve,
}

/// <summary>
/// The parts someone plays towards one correction (RN-161, RN-164, RN-187). A person may play several (HR who proposed it is <see cref="Proposer"/> and
/// <see cref="Hr"/>); whoever decides gives them all, and the machine picks the part its row asks for.
/// </summary>
[Flags]
internal enum CorrectionActors
{
    /// <summary>No part.</summary>
    None = 0,

    /// <summary>The worker whose record it corrects.</summary>
    AffectedEmployee = 1,

    /// <summary>The user who proposed or requested it (06 <c>ProposedByUserId</c>).</summary>
    Proposer = 2,

    /// <summary>The approver of a request of the worker (RN-161: <c>P.Correction.employee_request_approver</c>).</summary>
    Approver = 4,

    /// <summary>HR with the worker in its scope.</summary>
    Hr = 8,

    /// <summary>The system (<c>CorrectionDeadlineJob</c>).</summary>
    System = 16,
}

/// <summary>One row of RN-187: from a status, an action of an actor leaves another status and records an event.</summary>
/// <param name="From">The status in force.</param>
/// <param name="Action">What is done.</param>
/// <param name="Actor">The one part that may do it.</param>
/// <param name="To">The status it leaves.</param>
/// <param name="Event">The event it records (06 ENT-PunchCorrectionEvent <c>EventType</c>).</param>
/// <param name="EmployerOriginOnly">Whether the row is only for a correction the employer proposed (RN-164).</param>
internal sealed record CorrectionTransition(
    CorrectionStatus From,
    CorrectionAction Action,
    CorrectionActors Actor,
    CorrectionStatus To,
    CorrectionEventType Event,
    bool EmployerOriginOnly = false);

/// <summary>Why an action may or may not be done.</summary>
internal enum CorrectionVerdict
{
    /// <summary>RN-187 has the row and the actor plays its part.</summary>
    Allowed,

    /// <summary>RN-187 has no such action from the status (07 <c>InvalidStateTransition</c>, 409).</summary>
    InvalidStateTransition,

    /// <summary>The action exists but the actor does not play the part it asks for (07 <c>Forbidden</c>, 403).</summary>
    Forbidden,

    /// <summary>
    /// The actor plays the part, but about their own record (07 <c>ConflictOfInterest</c>, 403): nobody approves their own request nor accepts their own
    /// proposal (RN-201) and HR who resolves cannot be the worker (RN-164).
    /// </summary>
    ConflictOfInterest,
}

/// <summary>The verdict of the machine and, when allowed, the row it follows.</summary>
/// <param name="Verdict">Whether the action may be done.</param>
/// <param name="Transition">The row of RN-187; null unless <see cref="CorrectionVerdict.Allowed"/>.</param>
internal sealed record CorrectionDecision(CorrectionVerdict Verdict, CorrectionTransition? Transition);

/// <summary>
/// RN-187 (D14): the life of a correction, pure. Each step is an append-only <c>time.PunchCorrectionEvent</c> and the row keeps only its projection
/// (<c>Status</c>, 06 §3.6). Nothing here is a tacit acceptance: the time running out leaves <c>NoResponse</c>, never <c>Accepted</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> RN-160 says a new correction of a punch withdraws the open one, and 07 has <c>CorrectionAlreadyOpen</c> for the punch that already has
/// one. The new one takes the place of the old only when its author could withdraw the old one: its proposer, or HR; anyone else gets
/// <c>CorrectionAlreadyOpen</c>. The worker answers a proposal by rejecting it, with another value if they want (RN-187), and the approver answers a request
/// by approving it with changes; neither withdraws the correction of the other. From <c>Rejected</c> or <c>NoResponse</c>, RN-187 gives the new proposal to
/// HR alone.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> RN-187 lets the proposer withdraw a correction <c>PendingEmployee</c>, and HR one <c>Rejected</c> or <c>NoResponse</c>; it has no
/// withdrawal of a request <c>PendingApproval</c>. A worker who wants another value requests it again, and the new request takes the place of the old one.
/// </para>
/// </remarks>
internal static class CorrectionMachine
{
    /// <summary>The rows of RN-187 after the first event, in its order, with the new correction that takes the place of an earlier one (RN-160).</summary>
    public static IReadOnlyList<CorrectionTransition> Transitions { get; } =
    [
        new(CorrectionStatus.PendingApproval, CorrectionAction.ApproveAsIs, CorrectionActors.Approver, CorrectionStatus.Accepted, CorrectionEventType.ApprovedAsIs),
        new(CorrectionStatus.PendingApproval, CorrectionAction.ApproveWithChanges, CorrectionActors.Approver, CorrectionStatus.Withdrawn, CorrectionEventType.ApprovedWithChanges),
        new(CorrectionStatus.PendingApproval, CorrectionAction.RejectRequest, CorrectionActors.Approver, CorrectionStatus.Rejected, CorrectionEventType.Rejected),
        new(CorrectionStatus.PendingEmployee, CorrectionAction.Accept, CorrectionActors.AffectedEmployee, CorrectionStatus.Accepted, CorrectionEventType.Accepted),
        new(CorrectionStatus.PendingEmployee, CorrectionAction.Reject, CorrectionActors.AffectedEmployee, CorrectionStatus.Rejected, CorrectionEventType.Rejected),
        new(CorrectionStatus.PendingEmployee, CorrectionAction.Expire, CorrectionActors.System, CorrectionStatus.NoResponse, CorrectionEventType.NoResponse),
        new(CorrectionStatus.PendingEmployee, CorrectionAction.Withdraw, CorrectionActors.Proposer, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.Rejected, CorrectionAction.Resolve, CorrectionActors.Hr, CorrectionStatus.EmployerResolved, CorrectionEventType.EmployerResolved, EmployerOriginOnly: true),
        new(CorrectionStatus.NoResponse, CorrectionAction.Resolve, CorrectionActors.Hr, CorrectionStatus.EmployerResolved, CorrectionEventType.EmployerResolved, EmployerOriginOnly: true),
        new(CorrectionStatus.Rejected, CorrectionAction.Withdraw, CorrectionActors.Hr, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.NoResponse, CorrectionAction.Withdraw, CorrectionActors.Hr, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.Rejected, CorrectionAction.Supersede, CorrectionActors.Hr, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.NoResponse, CorrectionAction.Supersede, CorrectionActors.Hr, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.PendingEmployee, CorrectionAction.Supersede, CorrectionActors.Proposer, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.PendingEmployee, CorrectionAction.Supersede, CorrectionActors.Hr, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.PendingApproval, CorrectionAction.Supersede, CorrectionActors.Proposer, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
        new(CorrectionStatus.PendingApproval, CorrectionAction.Supersede, CorrectionActors.Hr, CorrectionStatus.Withdrawn, CorrectionEventType.Withdrawn),
    ];

    /// <summary>
    /// The first status and event of a correction (RN-161, RN-187): a request of the worker waits for approval and a proposal of the employer for the
    /// worker. A linked counterproposal records <c>CounterProposed</c>: of the approver it waits for the worker, of the worker it waits for approval.
    /// </summary>
    /// <param name="origin">Who proposes it.</param>
    /// <param name="counterProposal">Whether it is the counterproposal of an approver who changed a request, or of a worker who rejected a proposal.</param>
    public static (CorrectionStatus Status, CorrectionEventType Event) Start(CorrectionOrigin origin, bool counterProposal = false)
    {
        var employer = CorrectionOrigins.IsEmployer(origin);
        var status = employer ? CorrectionStatus.PendingEmployee : CorrectionStatus.PendingApproval;
        var first = employer ? CorrectionEventType.Proposed : CorrectionEventType.Requested;
        return (status, counterProposal ? CorrectionEventType.CounterProposed : first);
    }

    /// <summary>Whether <paramref name="actors"/> may do <paramref name="action"/> to a correction of <paramref name="origin"/> in <paramref name="from"/>.</summary>
    /// <param name="from">The status in force.</param>
    /// <param name="origin">Who proposed it.</param>
    /// <param name="action">What is done.</param>
    /// <param name="actors">Every part the one who acts plays towards this correction.</param>
    public static CorrectionDecision Decide(CorrectionStatus from, CorrectionOrigin origin, CorrectionAction action, CorrectionActors actors)
    {
        var employer = CorrectionOrigins.IsEmployer(origin);
        var rows = Transitions.Where(row => row.From == from && row.Action == action && (!row.EmployerOriginOnly || employer)).ToList();
        if (rows.Count == 0)
        {
            return new(CorrectionVerdict.InvalidStateTransition, null);
        }

        var played = rows.Where(row => (actors & row.Actor) != CorrectionActors.None).ToList();
        if (played.Count == 0)
        {
            return new(CorrectionVerdict.Forbidden, null);
        }

        var allowed = played.FirstOrDefault(row => !Conflicts(row, actors));
        return allowed is null ? new(CorrectionVerdict.ConflictOfInterest, null) : new(CorrectionVerdict.Allowed, allowed);
    }

    /// <summary>
    /// Whether whoever plays <paramref name="actors"/> may not follow <paramref name="row"/> because of who they are towards the correction (RN-201 (1)):
    /// the worker never plays a part that <see cref="ExcludesTheWorker"/>, and nobody accepts what they proposed themselves, so a proposal of HR or a
    /// manager about their own record never agrees without someone else (RN-161).
    /// </summary>
    public static bool Conflicts(CorrectionTransition row, CorrectionActors actors) =>
        (ExcludesTheWorker(row.Actor) && actors.HasFlag(CorrectionActors.AffectedEmployee))
        || (row.Action == CorrectionAction.Accept && actors.HasFlag(CorrectionActors.Proposer));

    /// <summary>
    /// Whether the part can never be played by the worker whose record it is: the approver (RN-201, 02 A-1: nobody approves their own request) and HR
    /// (RN-164: "el usuario que resuelve no puede ser el trabajador afectado"; it decides about a rejection of that same worker).
    /// </summary>
    public static bool ExcludesTheWorker(CorrectionActors part) => part is CorrectionActors.Approver or CorrectionActors.Hr;
}
