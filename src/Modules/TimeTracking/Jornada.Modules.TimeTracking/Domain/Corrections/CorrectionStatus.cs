namespace Jornada.Modules.TimeTracking.Domain.Corrections;

/// <summary>Where a correction stands in its life (RN-187, 06 ENT-PunchCorrection <c>Status</c>).</summary>
internal enum CorrectionStatus
{
    /// <summary>Proposed by the employer (or counterproposed by an approver): waits for the worker (RN-161, RN-163).</summary>
    PendingEmployee,

    /// <summary>Requested by the worker (or counterproposed by the worker): waits for its approver (RN-161).</summary>
    PendingApproval,

    /// <summary>Agreed: accepted by the worker or approved without changes. It changes the value in force (RN-162, RN-165).</summary>
    Accepted,

    /// <summary>Rejected by the worker or by the approver.</summary>
    Rejected,

    /// <summary>The worker did not answer in time; never an acceptance (D14).</summary>
    NoResponse,

    /// <summary>Resolved by HR without the agreement of the worker, with justification and evidence (RN-164): it changes the value in force, disputed.</summary>
    EmployerResolved,

    /// <summary>Withdrawn: by its proposer, by HR, or because a new correction took its place (RN-160).</summary>
    Withdrawn,
}

/// <summary>What the statuses of RN-187 mean for the rest of the module.</summary>
internal static class CorrectionStatuses
{
    /// <summary>
    /// Whether the correction is open: it waits for an answer, and at most one per punch is (RN-160, 06 <c>UQ_PunchCorrection_OpenPerPunch</c>). An open
    /// correction changes nothing (RN-165, INV-05).
    /// </summary>
    public static bool IsOpen(CorrectionStatus status) => status is CorrectionStatus.PendingEmployee or CorrectionStatus.PendingApproval;

    /// <summary>Whether the correction changes the value in force (RN-162) and has its <c>AppliedAtUtc</c> (06 <c>CK_PunchCorrection_Applied</c>).</summary>
    public static bool IsApplied(CorrectionStatus status) => status is CorrectionStatus.Accepted or CorrectionStatus.EmployerResolved;
}
