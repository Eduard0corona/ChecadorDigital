using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The check constraints of <c>att.AttendanceEvent</c> and <c>att.AttendanceNote</c> (06 ENT-AttendanceEvent, ENT-AttendanceNote; BLK-F1-028 part
/// 28f-1b-1, widened by part 28f-2a-2). The transitions of a case of objection are written from the pure core of part 28a (<see cref="TimesheetObjectionCases"/>), so an event the
/// core would not allow cannot be inserted either, whoever writes it.
/// </summary>
/// <remarks>
/// As <see cref="TimesheetChecks"/>, each check about a transition lets a value outside its vocabulary through, so the check of the vocabulary is the one
/// that refuses it, and the nullable columns are split before they are compared. The rows come first: a static initializer only reads what is above it.
/// </remarks>
internal static class AttendanceEventChecks
{
    /// <summary>
    /// The transitions of a case of objection, one row per event type and status it starts from, asked to <see cref="TimesheetObjectionCases"/> with HR as
    /// the actor: <see cref="AttendanceVocabulary.CaseAssigned"/> from every status <c>Assign</c> allows (<c>Open</c>, and <c>InProgress</c> to reassign) to
    /// <c>InProgress</c>, and each code of <see cref="TimesheetCaseResolution"/> from every status <c>Resolve</c> allows it (<c>InProgress</c>) to
    /// <c>Resolved</c>. <see cref="NeedsNote"/> says whether the event carries its explanation.
    /// </summary>
    public static IReadOnlyList<(string EventType, TimesheetObjectionCaseStatus From, TimesheetObjectionCaseStatus To, bool NeedsNote)> CaseRows { get; } =
    [
        .. Enum.GetValues<TimesheetObjectionCaseStatus>()
            .Where(static from => TimesheetObjectionCases.Assign(from, TimesheetCaseActors.Hr) == TimesheetCaseVerdict.Allowed)
            .Select(static from => (AttendanceVocabulary.CaseAssigned, from, TimesheetObjectionCaseStatus.InProgress, false)),
        .. Enum.GetValues<TimesheetCaseResolution>().SelectMany(static resolution => Enum.GetValues<TimesheetObjectionCaseStatus>()
            .Where(from => Resolves(from, resolution))
            .Select(from => (resolution.ToString(), from, TimesheetObjectionCaseStatus.Resolved, NeedsNote(resolution)))),
    ];

    /// <summary><c>CK_AttendanceEvent_SubjectType</c>.</summary>
    public static string SubjectTypeCheck { get; } = $"[SubjectType] IN ({Quoted(AttendanceVocabulary.AttendanceSubjectTypes)})";

    /// <summary><c>CK_AttendanceEvent_EventType</c>.</summary>
    public static string EventTypeCheck { get; } = $"[EventType] IN ({Quoted(AttendanceVocabulary.AttendanceEventTypes)})";

    /// <summary><c>CK_AttendanceEvent_FromStatus</c>: none, or a status of its subjects.</summary>
    public static string FromStatusCheck { get; } = $"[FromStatus] IS NULL OR [FromStatus] IN ({Quoted(AttendanceVocabulary.AttendanceEventStatuses)})";

    /// <summary><c>CK_AttendanceEvent_ToStatus</c>: none, or a status of its subjects.</summary>
    public static string ToStatusCheck { get; } = $"[ToStatus] IS NULL OR [ToStatus] IN ({Quoted(AttendanceVocabulary.AttendanceEventStatuses)})";

    /// <summary>
    /// <c>CK_AttendanceEvent_Transition</c>: an event of a case is one of <see cref="CaseRows"/>, with both statuses (a case always has one: it is born
    /// <c>Open</c> with the objection, which <c>att.TimesheetAcknowledgement</c> records). The <c>IS NOT NULL</c> come first, so a null status makes its row
    /// false, never unknown.
    /// </summary>
    public static string TransitionCheck { get; } =
        $"[SubjectType] NOT IN ({Quoted(AttendanceVocabulary.AttendanceSubjectTypes)}) "
        + $"OR [EventType] NOT IN ({Quoted(AttendanceVocabulary.AttendanceEventTypes)}) "
        + $"OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ({Quoted(AttendanceVocabulary.AttendanceEventStatuses)})) "
        + $"OR ([ToStatus] IS NOT NULL AND [ToStatus] NOT IN ({Quoted(AttendanceVocabulary.AttendanceEventStatuses)})) "
        + string.Join(
            " ",
            CaseRows.GroupBy(static row => (row.EventType, row.To)).Select(static group =>
                $"OR ([SubjectType] = '{AttendanceVocabulary.TimesheetObjectionCaseSubject}' AND [EventType] = '{group.Key.EventType}' "
                + $"AND [FromStatus] IS NOT NULL AND [FromStatus] IN ({Quoted(group.Select(static row => row.From.ToString()))}) "
                + $"AND [ToStatus] IS NOT NULL AND [ToStatus] = '{group.Key.To}')"));

    /// <summary><c>CK_AttendanceEvent_ActorKind</c>: a person (<see cref="AttendanceVocabulary.AttendanceEventActorKinds"/>).</summary>
    public static string ActorKindCheck { get; } = $"[ActorKind] IN ({Quoted(AttendanceVocabulary.AttendanceEventActorKinds)})";

    /// <summary>
    /// <c>CK_AttendanceEvent_Actor</c>: HR takes and closes a case with its user and in its own name (<see cref="TimesheetObjectionCases"/>: only HR, never
    /// the system), so the user is always there and <c>OnBehalfOfUserId</c> is always null. No case is taken or closed by silence (D14).
    /// </summary>
    public const string ActorCheck = "[ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL";

    /// <summary>
    /// The events of a case that may carry an explanation without needing one: the close as <c>CorrectionsResolved</c>, since BLK-F1-028 part 28f-2a-2
    /// (<c>PA-028-46</c>, 03 RN-188: every close of a case with a <c>ReferenceReview</c> link documents why its code proceeds). The database cannot see the
    /// links of the case, so it admits the note on that close and the command decides when it is required.
    /// </summary>
    public static IReadOnlyList<string> OptionalNoteEvents { get; } = [nameof(TimesheetCaseResolution.CorrectionsResolved)];

    /// <summary>
    /// <c>CK_AttendanceEvent_Note</c>: the event that closes a case as <c>NoChangeNeeded</c> carries its explanation (<c>PA-028-15</c>: "se exige la
    /// explicación"), the close as <c>CorrectionsResolved</c> may carry one (<see cref="OptionalNoteEvents"/>, <c>PA-028-46</c>), and no other event of a case
    /// carries a note (<c>PA-028-40</c>). Wider than the check of part 28f-1b-1: every row it admitted is still admitted.
    /// </summary>
    public static string NoteCheck { get; } =
        $"[SubjectType] NOT IN ({Quoted(AttendanceVocabulary.AttendanceSubjectTypes)}) "
        + $"OR [EventType] NOT IN ({Quoted(AttendanceVocabulary.AttendanceEventTypes)}) "
        + $"OR ([EventType] IN ({Quoted(NoteEvents)}) AND [NoteId] IS NOT NULL) "
        + $"OR [EventType] IN ({Quoted(OptionalNoteEvents)}) "
        + $"OR ([EventType] NOT IN ({Quoted([.. NoteEvents, .. OptionalNoteEvents])}) AND [NoteId] IS NULL)";

    /// <summary><c>CK_AttendanceNote_Kind</c>.</summary>
    public static string NoteKindCheck { get; } = $"[Kind] IN ({Quoted(AttendanceVocabulary.AttendanceNoteKinds)})";

    /// <summary>
    /// <c>CK_AttendanceNote_Suppression</c>, as <c>req.RequestNote</c>: a note keeps its text and its salt together until the retention suppresses both, and
    /// then says when; its commitment always stays.
    /// </summary>
    public const string NoteSuppressionCheck =
        "([Text] IS NOT NULL AND [Salt] IS NOT NULL AND [SuppressedAtUtc] IS NULL) OR ([Text] IS NULL AND [Salt] IS NULL AND [SuppressedAtUtc] IS NOT NULL)";

    /// <summary><c>CK_AttendanceNote_Text</c>: a text is never empty (an explanation is required, <c>PA-028-15</c>).</summary>
    public const string NoteTextCheck = "[Text] IS NULL OR DATALENGTH([Text]) > 0";

    private static IEnumerable<string> NoteEvents => CaseRows.Where(static row => row.NeedsNote).Select(static row => row.EventType).Distinct();

    // A resolution the core allows from the status, with the linked corrections it needs: one that changed the record for CorrectionsResolved, none (and the
    // explanation) for NoChangeNeeded.
    private static bool Resolves(TimesheetObjectionCaseStatus from, TimesheetCaseResolution resolution) =>
        TimesheetObjectionCases.Resolve(from, TimesheetCaseActors.Hr, resolution, Linked(resolution), explained: true) == TimesheetCaseVerdict.Allowed;

    // Whether the core refuses the resolution without its explanation, from the one status it closes from.
    private static bool NeedsNote(TimesheetCaseResolution resolution) =>
        TimesheetObjectionCases.Resolve(TimesheetObjectionCaseStatus.InProgress, TimesheetCaseActors.Hr, resolution, Linked(resolution), explained: false)
        == TimesheetCaseVerdict.ExplanationMissing;

    private static CorrectionStatusCode[] Linked(TimesheetCaseResolution resolution) =>
        resolution == TimesheetCaseResolution.CorrectionsResolved ? [CorrectionStatusCode.Accepted] : [];

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
