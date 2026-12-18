using Jornada.Modules.Requests.Domain.Requests;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// The check constraints of <c>req.Request</c> and <c>req.RequestEvent</c> (06 ENT-Request, ENT-RequestEvent; BLK-F2-004 part 4e-1), written from the
/// common machine (<see cref="RequestMachine"/>), so a row the machine would not write cannot be inserted either, whoever writes it.
/// </summary>
/// <remarks>
/// Each check about a type, a status or an event lets a value outside its vocabulary through (<c>[Status] NOT IN (…) OR …</c>), so the check of the
/// vocabulary is the one that refuses it: every check refuses exactly the rows that break its own rule (as <c>Compliance.Persistence.ArcoVocabulary</c>).
/// A comparison with a null is unknown, which a check lets through, so the nullable columns are split before they are compared. The rows come first: a
/// static initializer only reads what is above it.
/// </remarks>
internal static class RequestChecks
{
    /// <summary>
    /// The events a request may record: its submission (from nothing to each status of <see cref="RequestMachine.Openings"/>) and each row of
    /// <see cref="RequestMachine.Transitions"/>, whatever its type.
    /// </summary>
    public static IReadOnlyList<(RequestEventType Event, RequestStatus? From, RequestStatus To)> EventRows { get; } =
    [
        .. RequestMachine.Openings.Select(static opening => opening.Status).Distinct().Order()
            .Select(static status => (RequestEventType.Submitted, (RequestStatus?)null, status)),
        .. RequestMachine.Transitions.Select(static row => (row.Event, (RequestStatus?)row.From, row.To)).Distinct(),
    ];

    /// <summary>
    /// The events an approver records, each with the status it comes from (the rows of <see cref="RequestRole.Approver"/>): the only ones with a level or a
    /// delegation. By the pair and not by the event, because an event may also be another role's: <see cref="RequestEventType.Rejected"/> from
    /// <see cref="RequestStatus.PendingValidation"/> is HR's, which decides no level and acts by no delegation (MINOR of the review of #477).
    /// </summary>
    public static IReadOnlyList<(RequestEventType Event, RequestStatus From)> ApproverRows { get; } =
        [.. RequestMachine.Transitions.Where(static row => row.Role == RequestRole.Approver).Select(static row => (row.Event, row.From)).Distinct().Order()];

    /// <summary>The events the system records (the rows of <see cref="RequestRole.System"/>): the expiry.</summary>
    public static IReadOnlyList<RequestEventType> SystemEvents { get; } = EventsOf(RequestRole.System);

    /// <summary><c>CK_Request_RequestType</c>.</summary>
    public static string RequestTypeCheck { get; } = $"[RequestType] IN ({Quoted(RequestsVocabulary.RequestTypes)})";

    /// <summary><c>CK_Request_Origin</c>.</summary>
    public static string OriginCheck { get; } = $"[Origin] IN ({Quoted(RequestsVocabulary.RequestOrigins)})";

    /// <summary><c>CK_Request_Status</c>.</summary>
    public static string StatusCheck { get; } = $"[Status] IN ({Quoted(RequestsVocabulary.RequestStatuses)})";

    /// <summary>
    /// <c>CK_Request_StatusOfType</c>: a status its type may have (<see cref="RequestMachine.StatusesOf"/>): a permission is never validated, a medical leave
    /// is never pending, only a vacation is counter-proposed, and only a vacation or a leave asks for its cancellation.
    /// </summary>
    public static string StatusOfTypeCheck { get; } =
        $"[RequestType] NOT IN ({Quoted(RequestsVocabulary.RequestTypes)}) OR [Status] NOT IN ({Quoted(RequestsVocabulary.RequestStatuses)}) OR "
        + string.Join(
            " OR ",
            Enum.GetValues<RequestType>()
                .GroupBy(static type => string.Join(",", RequestMachine.StatusesOf(type).Order()))
                .Select(static group =>
                    $"([RequestType] IN ({Quoted(group.Select(static type => type.ToString()))}) "
                    + $"AND [Status] IN ({Quoted(RequestMachine.StatusesOf(group.First()).Order().Select(static status => status.ToString()))}))"));

    /// <summary><c>CK_Request_EffectiveDates</c>: both days are included (SUPUESTO 58), so a request of one day has the same two.</summary>
    public const string EffectiveDatesCheck = "[EffectiveTo] >= [EffectiveFrom]";

    /// <summary>
    /// <c>CK_Request_Resolution</c>: a request that had its resolution says when (<see cref="RequestMachine.IsResolved"/>), and one that waits for it does
    /// not.
    /// </summary>
    public static string ResolutionCheck { get; } =
        $"[Status] NOT IN ({Quoted(RequestsVocabulary.RequestStatuses)}) "
        + $"OR ([Status] IN ({Quoted(Statuses(RequestMachine.IsResolved))}) AND [ResolvedAtUtc] IS NOT NULL) "
        + $"OR ([Status] IN ({Quoted(Statuses(static status => !RequestMachine.IsResolved(status)))}) AND [ResolvedAtUtc] IS NULL)";

    /// <summary><c>CK_Request_CurrentLevel</c>: a pending request waits at a level of its route, from 1 (RN-204).</summary>
    public static string CurrentLevelCheck { get; } = $"[Status] <> '{nameof(RequestStatus.Pending)}' OR [CurrentLevel] >= 1";

    /// <summary><c>CK_Request_RouteSnapshotJson</c> (06 §1.3: JSON with <c>ISJSON</c>).</summary>
    public const string RouteSnapshotJsonCheck = "ISJSON([RouteSnapshotJson]) = 1";

    /// <summary><c>CK_RequestEvent_EventType</c>.</summary>
    public static string EventTypeCheck { get; } = $"[EventType] IN ({Quoted(RequestsVocabulary.RequestEventTypes)})";

    /// <summary><c>CK_RequestEvent_FromStatus</c>: null only for the submission (<see cref="TransitionCheck"/>).</summary>
    public static string FromStatusCheck { get; } = $"[FromStatus] IS NULL OR [FromStatus] IN ({Quoted(RequestsVocabulary.RequestStatuses)})";

    /// <summary><c>CK_RequestEvent_ToStatus</c>.</summary>
    public static string ToStatusCheck { get; } = $"[ToStatus] IN ({Quoted(RequestsVocabulary.RequestStatuses)})";

    /// <summary>
    /// <c>CK_RequestEvent_Transition</c>: the event is one of <see cref="EventRows"/>: the submission, from nothing to a status a request is born in, or a
    /// row of the machine with its two statuses. The submission and the other events are apart, so a null <c>FromStatus</c> is never compared.
    /// </summary>
    public static string TransitionCheck { get; } =
        $"[EventType] NOT IN ({Quoted(RequestsVocabulary.RequestEventTypes)}) "
        + $"OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ({Quoted(RequestsVocabulary.RequestStatuses)})) "
        + $"OR [ToStatus] NOT IN ({Quoted(RequestsVocabulary.RequestStatuses)}) "
        + $"OR ([FromStatus] IS NULL AND ({TransitionRows(EventRows.Where(static row => row.From is null))})) "
        + $"OR ([FromStatus] IS NOT NULL AND ({TransitionRows(EventRows.Where(static row => row.From is not null))}))";

    /// <summary><c>CK_RequestEvent_ActorKind</c>: a person or the system (<see cref="RequestsVocabulary.RequestActorKinds"/>).</summary>
    public static string ActorKindCheck { get; } = $"[ActorKind] IN ({Quoted(RequestsVocabulary.RequestActorKinds)})";

    /// <summary>
    /// <c>CK_RequestEvent_Actor</c>: the system records only the events of its rows (<see cref="SystemEvents"/>: the expiry), for no user and on behalf
    /// of nobody, so no request is approved, rejected or validated by silence (D14); a person, with their user, records every other one.
    /// </summary>
    public static string ActorCheck { get; } =
        $"[ActorKind] NOT IN ({Quoted(RequestsVocabulary.RequestActorKinds)}) OR [EventType] NOT IN ({Quoted(RequestsVocabulary.RequestEventTypes)}) "
        + $"OR ([ActorKind] = '{RequestsVocabulary.UserActor}' AND [ActorUserId] IS NOT NULL "
        + $"AND [EventType] NOT IN ({Quoted(SystemEvents.Select(static type => type.ToString()))})) "
        + $"OR ([ActorKind] = '{RequestsVocabulary.SystemActor}' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL "
        + $"AND [EventType] IN ({Quoted(SystemEvents.Select(static type => type.ToString()))}))";

    /// <summary>
    /// <c>CK_RequestEvent_Level</c>: only an approver decides a level (<see cref="ApproverRows"/>, by its event and the status it comes from), from 1.
    /// </summary>
    public static string LevelCheck { get; } =
        $"[Level] IS NULL OR {OutsideVocabulary} OR ([Level] >= 1 AND {ApproverRow})";

    /// <summary><c>CK_RequestEvent_DelegatedFrom</c>: only an approver acts by delegation (RN-202, <see cref="ApproverRows"/>).</summary>
    public static string DelegatedFromCheck { get; } = $"[DelegatedFromEmployeeId] IS NULL OR {OutsideVocabulary} OR {ApproverRow}";

    /// <summary><c>CK_RequestEvent_PayloadJson</c> (06 §1.3).</summary>
    public const string PayloadJsonCheck = "[PayloadJson] IS NULL OR ISJSON([PayloadJson]) = 1";

    // An event or a status before it outside its vocabulary, which the check of the vocabulary refuses.
    private static string OutsideVocabulary =>
        $"[EventType] NOT IN ({Quoted(RequestsVocabulary.RequestEventTypes)}) "
        + $"OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ({Quoted(RequestsVocabulary.RequestStatuses)}))";

    // One of the approver rows: its event from one of its statuses, never from nothing (a null is split first, so it is never compared).
    private static string ApproverRow =>
        "([FromStatus] IS NOT NULL AND ("
        + string.Join(
            " OR ",
            ApproverRows.GroupBy(static row => row.Event)
                .Select(static group => $"([EventType] = '{group.Key}' AND [FromStatus] IN ({Quoted(group.Select(static row => row.From.ToString()))}))"))
        + "))";

    private static IReadOnlyList<RequestEventType> EventsOf(RequestRole role) =>
        [.. RequestMachine.Transitions.Where(row => row.Role == role).Select(static row => row.Event).Distinct().Order()];

    private static IEnumerable<string> Statuses(Func<RequestStatus, bool> which) =>
        Enum.GetValues<RequestStatus>().Where(which).Select(static status => status.ToString());

    // One condition per event: its pairs of statuses (or, for the submission, the statuses after).
    private static string TransitionRows(IEnumerable<(RequestEventType Event, RequestStatus? From, RequestStatus To)> rows) =>
        string.Join(
            " OR ",
            rows.GroupBy(static row => row.Event)
                .Select(static group =>
                    $"([EventType] = '{group.Key}' AND ("
                    + string.Join(
                        " OR ",
                        group.Select(static row => row.From is { } from
                            ? $"([FromStatus] = '{from}' AND [ToStatus] = '{row.To}')"
                            : $"[ToStatus] = '{row.To}'"))
                    + "))"));

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
