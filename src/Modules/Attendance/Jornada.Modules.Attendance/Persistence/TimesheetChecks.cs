using Jornada.Modules.Attendance.Domain.Timesheets;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The check constraints of <c>att.Timesheet</c>, <c>att.TimesheetAcknowledgement</c> and <c>att.TimesheetObjectionCase</c> (06 ENT-Timesheet,
/// ENT-TimesheetAcknowledgement, ENT-TimesheetObjectionCase; BLK-F1-028 part 28b), written from the pure core of part 28a (<see cref="TimesheetMachine"/>,
/// <see cref="TimesheetObjectionCases"/>), so a row the core would not leave cannot be inserted either, whoever writes it.
/// </summary>
/// <remarks>
/// Each check about a status or an answer lets a value outside its vocabulary through (<c>[Status] NOT IN (…) OR …</c>), so the check of the vocabulary is
/// the one that refuses it: every check refuses exactly the rows that break its own rule (as <c>RequestChecks</c> of Requests). A comparison with a null is
/// unknown, which a check lets through, so the nullable columns are split before they are compared. The rows come first: a static initializer only reads
/// what is above it.
/// </remarks>
internal static class TimesheetChecks
{
    /// <summary>
    /// The answers each kind of actor appends (the rows of <see cref="TimesheetMachine.Transitions"/> with an answer): the worker, with their user,
    /// <c>Acknowledged</c> and <c>Objected</c>; the system only <c>NoResponse</c> (D14).
    /// </summary>
    public static IReadOnlyList<(string ActorKind, TimesheetResponse Response)> AnswerRows { get; } =
    [
        .. TimesheetMachine.Transitions.Where(static row => row.Response is not null)
            .Select(static row => (ActorKind: ActorKindOf(row.Actor), Response: row.Response!.Value))
            .Distinct()
            .OrderBy(static row => row.ActorKind, StringComparer.Ordinal)
            .ThenBy(static row => row.Response),
    ];

    /// <summary>The status a version takes when a newer one takes its place (the rows of <see cref="TimesheetAct.Supersede"/>).</summary>
    public static TimesheetStatus Superseded { get; } =
        TimesheetMachine.Transitions.Where(static row => row.Act == TimesheetAct.Supersede).Select(static row => row.To).Distinct().Single();

    /// <summary>The answer of an objection (the row of <see cref="TimesheetAct.Object"/>): the only one with dates.</summary>
    public static TimesheetResponse Objection { get; } =
        TimesheetMachine.Transitions.Where(static row => row.Act == TimesheetAct.Object).Select(static row => row.Response!.Value).Distinct().Single();

    /// <summary><c>CK_Timesheet_Status</c>.</summary>
    public static string StatusCheck { get; } = $"[Status] IN ({Quoted(AttendanceVocabulary.TimesheetStatuses)})";

    /// <summary><c>CK_Timesheet_Version</c>: the versions of a week are numbered from 1 (<see cref="TimesheetVersions"/>).</summary>
    public const string VersionCheck = "[Version] >= 1";

    /// <summary>
    /// <c>CK_Timesheet_ContentJson</c>: <c>ContentJson</c> is the <c>COMPRESS</c> of the exact canonical bytes (UTF-8 of the JCS of
    /// <see cref="TimesheetCanonical.Document"/>) whose SHA-256 is <c>ContentSha256</c> (RN-169, NRM-016): what is kept is what was hashed. Bytes that are
    /// not a <c>COMPRESS</c> fail in <c>DECOMPRESS</c> (9826) and an empty content is refused (<c>SUPUESTO</c> of the note, §2).
    /// </summary>
    public const string ContentCheck = "DATALENGTH([ContentJson]) > 0 AND HASHBYTES('SHA2_256', DECOMPRESS([ContentJson])) = [ContentSha256]";

    /// <summary><c>CK_Timesheet_ChainHeadsJson</c> (06 §1.3: JSON with <c>ISJSON</c>).</summary>
    public const string ChainHeadsJsonCheck = "ISJSON([ChainHeadsJson]) = 1";

    /// <summary>
    /// <c>CK_Timesheet_Times</c>: a version is delivered at or after its generation, and its term ends after its delivery (<see cref="TimesheetDeadline"/>:
    /// the end of the last of at least one natural day).
    /// </summary>
    public const string TimesCheck = "[DeliveredAtUtc] >= [GeneratedAtUtc] AND [ResponseDueAtUtc] > [DeliveredAtUtc]";

    /// <summary>
    /// <c>CK_Timesheet_Superseded</c>: a version superseded names the version that took its place, never itself (<see cref="TimesheetVersions"/>: "its
    /// <c>SupersededById</c> is the new one"), and one in any other status names none.
    /// </summary>
    public static string SupersededCheck { get; } =
        $"[Status] NOT IN ({Quoted(AttendanceVocabulary.TimesheetStatuses)}) "
        + $"OR ([Status] = '{Superseded}' AND [SupersededById] IS NOT NULL AND [SupersededById] <> [Id]) "
        + $"OR ([Status] <> '{Superseded}' AND [SupersededById] IS NULL)";

    /// <summary><c>CK_TimesheetAcknowledgement_Response</c>.</summary>
    public static string ResponseCheck { get; } = $"[Response] IN ({Quoted(AttendanceVocabulary.TimesheetResponses)})";

    /// <summary><c>CK_TimesheetAcknowledgement_ActorKind</c>: the worker or the system (<see cref="AttendanceVocabulary.TimesheetActorKinds"/>).</summary>
    public static string ActorKindCheck { get; } = $"[ActorKind] IN ({Quoted(AttendanceVocabulary.TimesheetActorKinds)})";

    /// <summary>
    /// <c>CK_TimesheetAcknowledgement_Actor</c>: each kind of actor appends only its answers (<see cref="AnswerRows"/>): the worker agrees or objects with
    /// their user, and the system only writes <c>NoResponse</c>, for no user, so no version is acknowledged by silence (D14). Nobody answers on behalf of
    /// the worker (the <c>SUPUESTO</c> of <see cref="TimesheetMachine"/>), so <c>OnBehalfOfUserId</c> is always null.
    /// </summary>
    public static string ActorCheck { get; } =
        $"[ActorKind] NOT IN ({Quoted(AttendanceVocabulary.TimesheetActorKinds)}) OR [Response] NOT IN ({Quoted(AttendanceVocabulary.TimesheetResponses)}) OR "
        + string.Join(
            " OR ",
            AnswerRows.GroupBy(static row => row.ActorKind)
                .Select(static group =>
                    $"([ActorKind] = '{group.Key}' AND [ActorUserId] IS {(group.Key == AttendanceVocabulary.SystemActor ? string.Empty : "NOT ")}NULL "
                    + $"AND [OnBehalfOfUserId] IS NULL AND [Response] IN ({Quoted(group.Select(static row => row.Response.ToString()))}))"));

    /// <summary><c>CK_TimesheetAcknowledgement_Objection</c>: an objection carries its dates (UX-024: at least one), and no other answer carries any.</summary>
    public static string ObjectionCheck { get; } =
        $"[Response] NOT IN ({Quoted(AttendanceVocabulary.TimesheetResponses)}) "
        + $"OR ([Response] = '{Objection}' AND [ObjectedDatesJson] IS NOT NULL) "
        + $"OR ([Response] <> '{Objection}' AND [ObjectedDatesJson] IS NULL)";

    /// <summary><c>CK_TimesheetAcknowledgement_ObjectedDatesJson</c> (06 §1.3).</summary>
    public const string AnswerObjectedDatesJsonCheck = "[ObjectedDatesJson] IS NULL OR ISJSON([ObjectedDatesJson]) = 1";

    /// <summary><c>CK_TimesheetAcknowledgement_LedgerSeq</c>: the <c>seq</c> of its entry <c>TimesheetAcknowledged</c>, from 1.</summary>
    public const string LedgerSeqCheck = "[LedgerSeq] >= 1";

    /// <summary><c>CK_TimesheetObjectionCase_Status</c>.</summary>
    public static string CaseStatusCheck { get; } = $"[Status] IN ({Quoted(AttendanceVocabulary.TimesheetCaseStatuses)})";

    /// <summary><c>CK_TimesheetObjectionCase_ResolutionCode</c>: null until it is resolved, then one of <see cref="TimesheetCaseResolution"/>.</summary>
    public static string ResolutionCodeCheck { get; } = $"[ResolutionCode] IS NULL OR [ResolutionCode] IN ({Quoted(AttendanceVocabulary.TimesheetCaseResolutions)})";

    /// <summary>
    /// <c>CK_TimesheetObjectionCase_Resolution</c>: a resolved case says when and how it closed (<see cref="TimesheetObjectionCases.Resolve"/>), and an open
    /// one or one in progress says neither.
    /// </summary>
    public static string ResolutionCheck { get; } =
        $"[Status] NOT IN ({Quoted(AttendanceVocabulary.TimesheetCaseStatuses)}) "
        + $"OR ([Status] = '{TimesheetObjectionCaseStatus.Resolved}' AND [ResolvedAtUtc] IS NOT NULL AND [ResolutionCode] IS NOT NULL) "
        + $"OR ([Status] <> '{TimesheetObjectionCaseStatus.Resolved}' AND [ResolvedAtUtc] IS NULL AND [ResolutionCode] IS NULL)";

    /// <summary>
    /// <c>CK_TimesheetObjectionCase_Assigned</c>: the objection opens the case without anyone (<see cref="TimesheetObjectionCases.Open"/>), and only HR taking
    /// it moves it on (<see cref="TimesheetObjectionCases.Assign"/>: <c>Open</c> → <c>InProgress</c>; <c>Resolve</c> only from <c>InProgress</c>), so a case
    /// in progress or resolved names who took it.
    /// </summary>
    public static string AssignedCheck { get; } =
        $"[Status] NOT IN ({Quoted(AttendanceVocabulary.TimesheetCaseStatuses)}) "
        + $"OR ([Status] = '{TimesheetObjectionCaseStatus.Open}' AND [AssignedToUserId] IS NULL) "
        + $"OR ([Status] <> '{TimesheetObjectionCaseStatus.Open}' AND [AssignedToUserId] IS NOT NULL)";

    /// <summary><c>CK_TimesheetObjectionCase_ObjectedDatesJson</c> (06 §1.3).</summary>
    public const string CaseObjectedDatesJsonCheck = "ISJSON([ObjectedDatesJson]) = 1";

    private static string ActorKindOf(TimesheetActors actor) => actor switch
    {
        TimesheetActors.Employee => AttendanceVocabulary.UserActor,
        TimesheetActors.System => AttendanceVocabulary.SystemActor,
        _ => throw new InvalidOperationException($"A row of RN-188 with an answer has one part, the worker or the system, not {actor}."),
    };

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
