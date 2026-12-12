using Jornada.Modules.TimeTracking.Domain;

namespace Jornada.Modules.TimeTracking.Punches;

/// <summary>
/// The check constraints of <c>time.PunchStatusChange</c>, written from <see cref="PunchStatusMachine"/>, so the database and the domain keep the same
/// RN-180: a change the machine refuses cannot be inserted either, whoever writes it.
/// </summary>
internal static class PunchStatusChangeVocabulary
{
    /// <summary>06 ENT-PunchStatusChange <c>Reason</c>.</summary>
    public static IReadOnlyList<string> Reasons { get; } = Enum.GetNames<PunchStatusChangeReason>();

    /// <summary>Only the transitions of RN-180: each one is a status in force, a reason and the status it leaves.</summary>
    public static string TransitionCheck { get; } = string.Join(
        " OR ",
        PunchStatusMachine.Transitions.Select(static transition =>
            $"([FromStatus] = '{transition.From}' AND [Reason] = '{transition.Reason}' AND [ToStatus] = '{transition.To}')"));

    /// <summary>Each reason by its kind of actor (RN-180): a person (<c>User</c>) or the system (<c>System</c>).</summary>
    public static string ActorKindCheck { get; } =
        $"([Reason] IN ({Quoted(Where(PunchStatusMachine.ByPerson))}) AND [ActorKind] = '{PunchVocabulary.UserActor}') OR "
        + $"([Reason] IN ({Quoted(Where(static reason => !PunchStatusMachine.ByPerson(reason)))}) AND [ActorKind] = '{SystemActor}')";

    /// <summary>A revalidation refers to its approval and an invalidation to its correction.</summary>
    public static string ReferenceCheck { get; } =
        $"[Reason] NOT IN ({Quoted(Where(PunchStatusMachine.ReferenceRequired))}) OR [ReferenceId] IS NOT NULL";

    /// <summary>Reopening a review carries its reason.</summary>
    public static string NoteCheck { get; } = $"[Reason] NOT IN ({Quoted(Where(PunchStatusMachine.NoteRequired))}) OR [NoteId] IS NOT NULL";

    /// <summary>06 §1.4, block <c>[E]</c>: the system acted.</summary>
    public const string SystemActor = "System";

    private static IEnumerable<string> Where(Func<PunchStatusChangeReason, bool> predicate) =>
        Enum.GetValues<PunchStatusChangeReason>().Where(predicate).Select(static reason => reason.ToString());

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
