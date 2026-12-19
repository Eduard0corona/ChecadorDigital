using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using NodaTime;

namespace Jornada.Modules.Attendance.Domain.Timesheets;

/// <summary>Where a case of objection stands (06 ENT-TimesheetObjectionCase <c>Status</c>, RN-188).</summary>
internal enum TimesheetObjectionCaseStatus
{
    /// <summary>Opened by the objection, waiting for HR.</summary>
    Open,

    /// <summary>HR took it (07 <c>/assign</c>) and resolves it with corrections or closes it with an explanation.</summary>
    InProgress,

    /// <summary>Closed (07 <c>/resolve</c>).</summary>
    Resolved,
}

/// <summary>How a case was closed (06 <c>ResolutionCode</c>).</summary>
internal enum TimesheetCaseResolution
{
    /// <summary>The corrections linked to the case (<c>ObjectionCaseId</c>) are resolved and at least one changed the record.</summary>
    CorrectionsResolved,

    /// <summary>Nothing to correct, with an explanation (07 <c>resolutionCode = NoChangeNeeded</c>).</summary>
    NoChangeNeeded,
}

/// <summary>The parts someone plays towards one case.</summary>
[Flags]
internal enum TimesheetCaseActors
{
    /// <summary>No part.</summary>
    None = 0,

    /// <summary>The worker who objected.</summary>
    AffectedEmployee = 1,

    /// <summary>HR with the worker in its scope (07: HR, ADM).</summary>
    Hr = 2,
}

/// <summary>Why an act on a case may or may not be done.</summary>
internal enum TimesheetCaseVerdict
{
    /// <summary>Allowed.</summary>
    Allowed,

    /// <summary>The case is not in a status the act starts from (07 <c>InvalidStateTransition</c>).</summary>
    InvalidStateTransition,

    /// <summary>Who acts is not HR of the worker (07 <c>Forbidden</c>).</summary>
    Forbidden,

    /// <summary>HR who acts is the worker who objected (07 <c>ConflictOfInterest</c>; as RN-164 for corrections).</summary>
    ConflictOfInterest,

    /// <summary>A linked correction still waits for the worker or the approver, or was rejected or not answered and waits for HR (RN-164, RN-187).</summary>
    CorrectionsNotFinal,

    /// <summary><c>CorrectionsResolved</c> without any linked correction that changed the record: the case closes as <c>NoChangeNeeded</c>.</summary>
    NoCorrectionApplied,

    /// <summary><c>NoChangeNeeded</c> when a linked correction changed the record: the case closes as <c>CorrectionsResolved</c>.</summary>
    CorrectionsApplied,

    /// <summary><c>NoChangeNeeded</c> without its explanation (07: "con explicación").</summary>
    ExplanationMissing,
}

/// <summary>
/// D29 and RN-188: the one case for HR that an objection opens, with every date objected, pure. The objection never creates corrections (06
/// ENT-TimesheetObjectionCase): HR resolves the case by proposing corrections linked to it (<c>ObjectionCaseId</c>, origin <c>Objection</c>, which start
/// <c>PendingEmployee</c> and the worker accepts or rejects, D14), or closes it with an explanation when there is nothing to correct.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO:</c> one case per objected version (04 MET-046 "uno por resumen objetado"; 09 N-35 "un caso por resumen"): the dates of one objection
/// accumulate in its case, each once and in order, and a case never gains dates after it opens. A worker who objects to a newer version of the same week
/// opens its own case, even while the case of the version superseded is open (<c>PREGUNTA ABIERTA</c>: whether it should join that one).
/// </para>
/// <para>
/// <c>SUPUESTO:</c> RN-188 moves the case <c>Open</c> → <c>InProgress</c> → <c>Resolved</c>, so HR takes it before closing it, and may take it again to
/// reassign it. A linked correction is final when it is <c>Accepted</c>, <c>EmployerResolved</c> or <c>Withdrawn</c>: one <c>Rejected</c> or
/// <c>NoResponse</c> still waits for HR (RN-164: resolve, withdraw or propose again), and the case does not close over it. The code says what happened:
/// <c>CorrectionsResolved</c> when at least one linked correction changed the record (<c>Accepted</c> or <c>EmployerResolved</c>), <c>NoChangeNeeded</c>
/// with its explanation when none did.
/// </para>
/// </remarks>
internal static class TimesheetObjectionCases
{
    /// <summary>The case an objection allowed opens (RN-188): <c>Open</c>, with its dates.</summary>
    /// <param name="objection">The decision of <see cref="TimesheetMachine.Object"/>.</param>
    /// <exception cref="ArgumentException">The decision is not an objection allowed.</exception>
    public static (TimesheetObjectionCaseStatus Status, IReadOnlyList<LocalDate> ObjectedDates) Open(TimesheetDecision objection)
    {
        ArgumentNullException.ThrowIfNull(objection);
        return objection is { Verdict: TimesheetVerdict.Allowed, Transition.Act: TimesheetAct.Object, ObjectedDates.Count: > 0 }
            ? (TimesheetObjectionCaseStatus.Open, objection.ObjectedDates)
            : throw new ArgumentException("Only an objection allowed opens a case.", nameof(objection));
    }

    /// <summary>HR takes the case, or reassigns it (07 <c>POST /timesheet-objection-cases/{caseId}/assign</c>): it leaves it <c>InProgress</c>.</summary>
    /// <param name="from">The status of the case.</param>
    /// <param name="actors">The parts who acts plays towards it.</param>
    public static TimesheetCaseVerdict Assign(TimesheetObjectionCaseStatus from, TimesheetCaseActors actors) =>
        ActorRefusal(actors) ?? (from is TimesheetObjectionCaseStatus.Open or TimesheetObjectionCaseStatus.InProgress
            ? TimesheetCaseVerdict.Allowed
            : TimesheetCaseVerdict.InvalidStateTransition);

    /// <summary>HR closes the case (07 <c>/resolve</c>): it leaves it <c>Resolved</c>, with its code.</summary>
    /// <param name="from">The status of the case.</param>
    /// <param name="actors">The parts who acts plays towards it.</param>
    /// <param name="resolution">How it closes.</param>
    /// <param name="linkedCorrections">The status of every correction linked to the case.</param>
    /// <param name="explained">Whether HR gave the explanation (a note).</param>
    public static TimesheetCaseVerdict Resolve(
        TimesheetObjectionCaseStatus from,
        TimesheetCaseActors actors,
        TimesheetCaseResolution resolution,
        IReadOnlyCollection<CorrectionStatusCode> linkedCorrections,
        bool explained)
    {
        ArgumentNullException.ThrowIfNull(linkedCorrections);
        if (ActorRefusal(actors) is { } refusal)
        {
            return refusal;
        }

        if (from != TimesheetObjectionCaseStatus.InProgress)
        {
            return TimesheetCaseVerdict.InvalidStateTransition;
        }

        if (!linkedCorrections.All(IsFinal))
        {
            return TimesheetCaseVerdict.CorrectionsNotFinal;
        }

        var applied = linkedCorrections.Any(IsApplied);
        return resolution switch
        {
            TimesheetCaseResolution.CorrectionsResolved => applied ? TimesheetCaseVerdict.Allowed : TimesheetCaseVerdict.NoCorrectionApplied,
            TimesheetCaseResolution.NoChangeNeeded when applied => TimesheetCaseVerdict.CorrectionsApplied,
            TimesheetCaseResolution.NoChangeNeeded => explained ? TimesheetCaseVerdict.Allowed : TimesheetCaseVerdict.ExplanationMissing,
            _ => throw new ArgumentOutOfRangeException(nameof(resolution), resolution, "A code of 06 ResolutionCode."),
        };
    }

    /// <summary>Whether a linked correction is final: <c>Accepted</c>, <c>EmployerResolved</c> or <c>Withdrawn</c> (RN-187). A status not known is not.</summary>
    /// <param name="status">The status of the correction.</param>
    public static bool IsFinal(CorrectionStatusCode status) =>
        status is CorrectionStatusCode.Accepted or CorrectionStatusCode.EmployerResolved or CorrectionStatusCode.Withdrawn;

    /// <summary>Whether a linked correction changed the record: <c>Accepted</c> or <c>EmployerResolved</c> (RN-162).</summary>
    /// <param name="status">The status of the correction.</param>
    public static bool IsApplied(CorrectionStatusCode status) => status is CorrectionStatusCode.Accepted or CorrectionStatusCode.EmployerResolved;

    private static TimesheetCaseVerdict? ActorRefusal(TimesheetCaseActors actors) =>
        !actors.HasFlag(TimesheetCaseActors.Hr) ? TimesheetCaseVerdict.Forbidden
        : actors.HasFlag(TimesheetCaseActors.AffectedEmployee) ? TimesheetCaseVerdict.ConflictOfInterest
        : null;
}
