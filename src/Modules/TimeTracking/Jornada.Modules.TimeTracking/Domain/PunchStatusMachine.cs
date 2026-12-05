namespace Jornada.Modules.TimeTracking.Domain;

/// <summary>Why the status of a punch changed after it was recorded (06 ENT-PunchStatusChange <c>Reason</c>, RN-180).</summary>
internal enum PunchStatusChangeReason
{
    /// <summary>A manager or HR in scope, never the worker (RN-170), validated a punch "en revisión" after reviewing its evidence.</summary>
    ReviewValidated,

    /// <summary>The system validated a punch "en revisión" when what kept it there was approved (RN-145), with a reference to the approval.</summary>
    AutoRevalidated,

    /// <summary>HR reopened the review of a valid punch, with its reason.</summary>
    ReviewReopened,

    /// <summary>A correction <c>InvalidatePunch</c>, accepted by the worker or resolved by the employer (RN-164), invalidated it, with a reference to it.</summary>
    InvalidatedByCorrection,

    /// <summary>A signal that an asynchronous detector added sent a valid punch to review (05 §7.1 step 9).</summary>
    AsyncSignalEscalation,
}

/// <summary>One transition of RN-180: from a status, for a reason, to another status.</summary>
/// <param name="From">The status in force.</param>
/// <param name="Reason">The event.</param>
/// <param name="To">The status it leaves.</param>
internal sealed record PunchStatusTransition(PunchStatus From, PunchStatusChangeReason Reason, PunchStatus To);

/// <summary>
/// RN-180 (D18): the machine of the status of a punch after its receipt, pure. The receipt itself is not a transition: it gives the initial status
/// (<see cref="InitialStatus"/>, RN-144), which the punch keeps. Every change after it is an append-only event (03 §10) with its actor, its trusted time
/// and its reason: <c>time.PunchStatusChange</c> and the entry <c>PunchStatusChanged</c> of the chain of the worker. <c>Invalidated</c> is terminal: a
/// missing punch is proposed again as a correction <c>AddPunch</c>.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> RN-180 has no row for <see cref="PunchStatusChangeReason.AsyncSignalEscalation"/>; 05 §7.1 step 9 says an asynchronous signal that
/// changes the status emits <c>PunchStatusChanged</c>, and the only status a signal can change is a valid one, which it sends to review (RN-144). A signal on
/// a punch already "en revisión" changes no status, so it records no change.
/// </remarks>
internal static class PunchStatusMachine
{
    /// <summary>The transitions of RN-180, in its order.</summary>
    public static IReadOnlyList<PunchStatusTransition> Transitions { get; } =
    [
        new(PunchStatus.UnderReview, PunchStatusChangeReason.ReviewValidated, PunchStatus.Valid),
        new(PunchStatus.UnderReview, PunchStatusChangeReason.AutoRevalidated, PunchStatus.Valid),
        new(PunchStatus.UnderReview, PunchStatusChangeReason.InvalidatedByCorrection, PunchStatus.Invalidated),
        new(PunchStatus.Valid, PunchStatusChangeReason.InvalidatedByCorrection, PunchStatus.Invalidated),
        new(PunchStatus.Valid, PunchStatusChangeReason.ReviewReopened, PunchStatus.UnderReview),
        new(PunchStatus.Valid, PunchStatusChangeReason.AsyncSignalEscalation, PunchStatus.UnderReview),
    ];

    /// <summary>The status a punch leaves for <paramref name="reason"/>; null when RN-180 has no such transition from <paramref name="from"/>.</summary>
    public static PunchStatus? Next(PunchStatus from, PunchStatusChangeReason reason) =>
        Transitions.Where(transition => transition.From == from && transition.Reason == reason).Select(static transition => (PunchStatus?)transition.To)
            .SingleOrDefault();

    /// <summary>
    /// Whether a person makes the change (block <c>[E]</c> of 06 §1.4: <c>ActorKind</c> <c>User</c>) or the system (<c>System</c>): RN-180 gives the
    /// validation and the reopening to a manager or HR, and the invalidation to the worker or HR who closes the correction; the revalidation and the
    /// escalation are of the system.
    /// </summary>
    public static bool ByPerson(PunchStatusChangeReason reason) => reason switch
    {
        PunchStatusChangeReason.ReviewValidated or PunchStatusChangeReason.ReviewReopened or PunchStatusChangeReason.InvalidatedByCorrection => true,
        PunchStatusChangeReason.AutoRevalidated or PunchStatusChangeReason.AsyncSignalEscalation => false,
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "A reason of 06 ENT-PunchStatusChange."),
    };

    /// <summary>Whether the person who makes the change can never be the worker of the punch (RN-170: "el revisor no puede ser el propio trabajador").</summary>
    public static bool ByReviewer(PunchStatusChangeReason reason) =>
        reason is PunchStatusChangeReason.ReviewValidated or PunchStatusChangeReason.ReviewReopened;

    /// <summary>Whether the change carries its note (RN-180: reopening a review takes a "motivo obligatorio").</summary>
    public static bool NoteRequired(PunchStatusChangeReason reason) => reason == PunchStatusChangeReason.ReviewReopened;

    /// <summary>
    /// Whether the change refers to what caused it (06 <c>ReferenceId</c>): the approval of a revalidation (RN-180: "referencia a la aprobación") or the
    /// correction of an invalidation.
    /// </summary>
    public static bool ReferenceRequired(PunchStatusChangeReason reason) =>
        reason is PunchStatusChangeReason.AutoRevalidated or PunchStatusChangeReason.InvalidatedByCorrection;
}
