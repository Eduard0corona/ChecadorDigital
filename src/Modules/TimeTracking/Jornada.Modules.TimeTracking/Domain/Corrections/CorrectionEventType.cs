namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>A step in the life of a correction (06 ENT-PunchCorrectionEvent <c>EventType</c>), recorded append-only with its actor and its evidence.</summary>
internal enum CorrectionEventType
{
    /// <summary>The employer proposed it (RN-187 "Proponer").</summary>
    Proposed,

    /// <summary>The worker requested it (RN-187 "Solicitar").</summary>
    Requested,

    /// <summary>The approver approved the request of the worker as it was: agreed (RN-161).</summary>
    ApprovedAsIs,

    /// <summary>The approver changed the request of the worker: it is withdrawn and a linked counterproposal waits for the worker (RN-187).</summary>
    ApprovedWithChanges,

    /// <summary>The worker accepted it, with the evidence of RN-161.</summary>
    Accepted,

    /// <summary>The worker rejected the proposal, or the approver the request, with a comment.</summary>
    Rejected,

    /// <summary>
    /// The first step of a linked counterproposal (06 <c>ParentCorrectionId</c>): of the approver who changed a request (it waits for the worker), or of the
    /// worker who rejected a proposal with another value (it waits for approval).
    /// </summary>
    CounterProposed,

    /// <summary>The time to answer ran out (RN-163); never an acceptance (D14).</summary>
    NoResponse,

    /// <summary>Withdrawn by its proposer or by HR, or because a new correction of the same punch took its place (RN-160).</summary>
    Withdrawn,

    /// <summary>HR resolved it without the agreement of the worker, with justification and evidence (RN-164).</summary>
    EmployerResolved,
}
