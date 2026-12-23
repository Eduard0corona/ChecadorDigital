using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Arco;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// The values the columns of the ARCO requests, their events, their resolutions and the runs of the administrative tool admit, their lengths and their
/// check constraints (06 ENT-ArcoRequest; BLK-F1-033 part 33b-2), written from the domain of part 33a-2 (<see cref="ArcoMachine"/>,
/// <see cref="ArcoRequests"/>, <see cref="ArcoFolio"/>, <see cref="ArcoResolutions"/>, <see cref="ArcoMatrix"/>), so a row the domain would not write cannot
/// be inserted either, whoever writes it.
/// </summary>
/// <remarks>
/// <para>
/// Each check about a status or a kind lets through a value outside its vocabulary (<c>[Status] NOT IN (…) OR …</c>), so that the check of the vocabulary is
/// the one that refuses it: every check refuses exactly the rows that break its own rule (as in <see cref="RetentionVocabulary"/>, part 33b-1).
/// </para>
/// <para>
/// <c>SUPUESTO</c> (owner's question 4 of the note of BLK-F1-033 §8, still open): the tables hold only the requests about the data of an employer
/// (<see cref="Controllers"/>); where the requests about the own purposes of Jornada live is not decided, so the schema refuses them rather than mixing them
/// with the employer's in its tenant. Widening <see cref="ControllerValues"/> widens every check derived from it.
/// </para>
/// </remarks>
internal static class ArcoVocabulary
{
    /// <summary>06 ENT-ArcoRequest <c>Folio</c> vc(16), the length of <see cref="ArcoFolio.MaxLength"/>.</summary>
    public const int FolioLength = ArcoFolio.MaxLength;

    /// <summary>06 ENT-ArcoRequest <c>Kind</c> vc(16): the right exercised.</summary>
    public const int KindLength = 16;

    /// <summary>Whose data the request is about (<see cref="ArcoController"/>), vc(16).</summary>
    public const int ControllerLength = 16;

    /// <summary>Who received the request (<see cref="ArcoIntake"/>), vc(24).</summary>
    public const int IntakeLength = 24;

    /// <summary>06 ENT-ArcoRequest <c>Channel</c> vc(16).</summary>
    public const int ChannelLength = 16;

    /// <summary>06 ENT-ArcoRequest <c>Status</c> vc(24), also the <c>FromStatus</c> and <c>ToStatus</c> of its events.</summary>
    public const int StatusLength = 24;

    /// <summary>06 ENT-ArcoRequest <c>OutcomeCode</c> vc(32), also the code of the reason of a rejection.</summary>
    public const int CodeLength = 32;

    /// <summary>The reason of the one extension, nvc(1000): the length the domain checks (<see cref="ArcoRequests.CommentMaxLength"/>).</summary>
    public const int ExtensionReasonLength = ArcoRequests.CommentMaxLength;

    /// <summary>06 ENT-ArcoRequest <c>RequestNoteText</c> nvc(1000).</summary>
    public const int RequestNoteTextLength = 1000;

    /// <summary>The act of an event (<see cref="ArcoAct"/>), vc(16).</summary>
    public const int ActLength = 16;

    /// <summary>The part the one who acted played (<see cref="ArcoParts"/>), vc(24).</summary>
    public const int PartLength = 24;

    /// <summary>06 §1.4 <c>[E]</c> <c>ActorKind</c> vc(16).</summary>
    public const int ActorKindLength = 16;

    /// <summary>The measure a run of the tool executes (<see cref="ArcoMeasure"/>), vc(32).</summary>
    public const int MeasureLength = 32;

    /// <summary>The controllers whose requests the tables hold: only the employer (owner's question 4, still open).</summary>
    public static IReadOnlyList<ArcoController> ControllerValues { get; } = [ArcoController.Employer];

    /// <summary>06 ENT-ArcoRequest <c>Kind</c> (<see cref="ArcoRight"/>).</summary>
    public static IReadOnlyList<string> Kinds { get; } = Enum.GetNames<ArcoRight>();

    /// <summary>The controllers, by their names (<see cref="ControllerValues"/>).</summary>
    public static IReadOnlyList<string> Controllers { get; } = [.. ControllerValues.Select(static controller => controller.ToString())];

    /// <summary>Who received the request (<see cref="ArcoIntake"/>).</summary>
    public static IReadOnlyList<string> Intakes { get; } = Enum.GetNames<ArcoIntake>();

    /// <summary>06 ENT-ArcoRequest <c>Channel</c> (<see cref="ArcoChannel"/>).</summary>
    public static IReadOnlyList<string> Channels { get; } = Enum.GetNames<ArcoChannel>();

    /// <summary>06 ENT-ArcoRequest <c>Status</c>, the eight values in their order (<see cref="ArcoRequestStatus"/>).</summary>
    public static IReadOnlyList<string> Statuses { get; } = Enum.GetNames<ArcoRequestStatus>();

    /// <summary>06 ENT-ArcoRequest <c>OutcomeCode</c> (<see cref="ArcoOutcome"/>), also of the resolution.</summary>
    public static IReadOnlyList<string> Outcomes { get; } = Enum.GetNames<ArcoOutcome>();

    /// <summary>Why a request is not admitted (<see cref="ArcoRejectionReason"/>).</summary>
    public static IReadOnlyList<string> RejectionReasons { get; } = Enum.GetNames<ArcoRejectionReason>();

    /// <summary>The acts of the events (<see cref="ArcoAct"/>).</summary>
    public static IReadOnlyList<string> Acts { get; } = Enum.GetNames<ArcoAct>();

    /// <summary>06 §1.4 <c>[E]</c> <c>ActorKind</c>.</summary>
    public static IReadOnlyList<string> ActorKinds { get; } = [ComplianceVocabulary.UserActor, "System", ComplianceVocabulary.KioskActor, SupportActor];

    /// <summary>The kinds of actor that act on a request: a person with their user. The system never moves a request (D56) and a kiosk has nothing to do with one.</summary>
    public static IReadOnlyList<string> ActingActorKinds { get; } = [ComplianceVocabulary.UserActor, SupportActor];

    /// <summary>The measures a run of the tool executes (<see cref="ArcoMeasure"/>): every one but <see cref="ArcoMeasure.None"/>, where nothing runs.</summary>
    public static IReadOnlyList<string> Measures { get; } =
        [.. Enum.GetValues<ArcoMeasure>().Where(static measure => measure != ArcoMeasure.None).Select(static measure => measure.ToString())];

    /// <summary>
    /// The statuses a request Jornada received for an employer can have before Jornada forwards it: its first one, and the withdrawal of the person, the only
    /// act that does not wait for the forward (<see cref="ArcoRefusal.NotForwardedYet"/>).
    /// </summary>
    public static IReadOnlyList<string> UnforwardedStatuses { get; } = [nameof(ArcoRequestStatus.Received), nameof(ArcoRequestStatus.Withdrawn)];

    /// <summary>
    /// What a request in each status has: its extension (<c>true</c> always, <c>false</c> never, <c>null</c> either), its answer, its rejection and its
    /// closing, as the acts of <see cref="ArcoMachine"/> leave them (<see cref="ArcoRequests"/>).
    /// </summary>
    public static IReadOnlyList<(ArcoRequestStatus Status, bool? Extended, bool Answered, bool Rejected, bool Closed)> StatusShapes { get; } =
    [
        (ArcoRequestStatus.Received, false, false, false, false),
        (ArcoRequestStatus.IdentityVerified, false, false, false, false),
        (ArcoRequestStatus.InProgress, false, false, false, false),
        (ArcoRequestStatus.Extended, true, false, false, false),
        (ArcoRequestStatus.Answered, null, true, false, false),
        (ArcoRequestStatus.Effected, null, true, false, true),
        (ArcoRequestStatus.Rejected, null, false, true, true),
        (ArcoRequestStatus.Withdrawn, null, false, false, true),
    ];

    /// <summary>
    /// The parts that act on a request of the <see cref="ControllerValues"/>, in the order of <see cref="ArcoParts"/>: whoever registers it
    /// (<see cref="ArcoRequests.RegistrarOf"/>) and whoever plays a row of the machine. Never <see cref="ArcoParts.System"/>.
    /// </summary>
    public static IReadOnlyList<ArcoParts> EventPartValues { get; } =
        [.. EventRowsOf(ControllerValues).Select(static row => row.Part).Distinct().Order()];

    /// <summary>The parts, by their names (<see cref="EventPartValues"/>).</summary>
    public static IReadOnlyList<string> EventParts { get; } = [.. EventPartValues.Select(static part => part.ToString())];

    /// <summary>
    /// The events a request of the <see cref="ControllerValues"/> may record: its receipt (from nothing to the state it is born in, by whoever registers it)
    /// and each row of <see cref="ArcoMachine.Transitions"/>, with the part it asks for.
    /// </summary>
    public static IReadOnlyList<(ArcoAct Act, ArcoRequestStatus? From, ArcoRequestStatus To, ArcoParts Part)> EventRows { get; } = EventRowsOf(ControllerValues);

    /// <summary>The measures a run may execute on each category (<see cref="ArcoMatrix.MeasuresOf"/>), in the order of <see cref="DataCategory"/>.</summary>
    public static IReadOnlyList<(DataCategory Category, IReadOnlyList<ArcoMeasure> Measures)> CategoryMeasures { get; } =
    [
        .. Enum.GetValues<DataCategory>()
            .Select(static category => (category, (IReadOnlyList<ArcoMeasure>)[.. ArcoMatrix.MeasuresOf(category).Order()])),
    ];

    /// <summary><c>CK_ArcoRequest_FolioNumber</c>: the number of the request in its tenant, from 1 to what a folio holds (<see cref="ArcoFolio.MaxNumber"/>).</summary>
    public static string FolioNumberCheck { get; } = $"[FolioNumber] BETWEEN 1 AND {ArcoFolio.MaxNumber}";

    /// <summary>
    /// <c>CK_ArcoRequest_Folio</c>: the folio is the one of its number as <see cref="ArcoFolio.Format"/> writes it (<c>A-</c> and at least four digits), with no
    /// trailing blank (an equality in SQL ignores them, so the length of the bytes is compared too).
    /// </summary>
    public static string FolioCheck { get; } =
        "[Folio] = 'A-' + CASE WHEN [FolioNumber] < 10000 THEN RIGHT('000' + CAST([FolioNumber] AS varchar(14)), 4) "
        + "ELSE CAST([FolioNumber] AS varchar(14)) END AND DATALENGTH([Folio]) = LEN([Folio])";

    /// <summary><c>CK_ArcoRequest_Kind</c>.</summary>
    public static string KindCheck { get; } = $"[Kind] IN ({Quoted(Kinds)})";

    /// <summary><c>CK_ArcoRequest_Controller</c>: only the employer (owner's question 4, still open).</summary>
    public static string ControllerCheck { get; } = $"[Controller] IN ({Quoted(Controllers)})";

    /// <summary><c>CK_ArcoRequest_Intake</c>.</summary>
    public static string IntakeCheck { get; } = $"[Intake] IN ({Quoted(Intakes)})";

    /// <summary><c>CK_ArcoRequest_Channel</c>.</summary>
    public static string ChannelCheck { get; } = $"[Channel] IN ({Quoted(Channels)})";

    /// <summary>
    /// <c>CK_ArcoRequest_ChannelOfIntake</c>: the portal is the app or the web; HR and Jornada register a mail or a paper (<see cref="ArcoRequests.ChannelsOf"/>,
    /// <see cref="ArcoIntakeProblem.ChannelNotOfIntake"/>).
    /// </summary>
    public static string ChannelOfIntakeCheck { get; } =
        $"[Intake] NOT IN ({Quoted(Intakes)}) OR [Channel] NOT IN ({Quoted(Channels)}) OR "
        + string.Join(
            " OR ",
            Enum.GetValues<ArcoIntake>().Select(static intake =>
                $"([Intake] = '{intake}' AND [Channel] IN ({Quoted(ArcoRequests.ChannelsOf(intake).Select(static channel => channel.ToString()))}))"));

    /// <summary>
    /// <c>CK_ArcoRequest_Portal</c>: a request from the portal names the worker, is filed by the person (<see cref="ArcoIntakeProblem.PortalSubjectMissing"/>,
    /// <see cref="ArcoIntakeProblem.PortalRequesterNotSubject"/>) and is born with its identity verified, so it is never <c>Received</c>
    /// (<see cref="ArcoMachine.Start"/>; no row of the machine goes back to it).
    /// </summary>
    public static string PortalCheck { get; } =
        $"[Intake] <> '{nameof(ArcoIntake.SubjectPortal)}' OR ([SubjectEmployeeId] IS NOT NULL AND [RequesterIsSubject] = 1 AND [Status] <> '{nameof(ArcoRequestStatus.Received)}')";

    /// <summary><c>CK_ArcoRequest_Status</c>.</summary>
    public static string StatusCheck { get; } = $"[Status] IN ({Quoted(Statuses)})";

    /// <summary>
    /// <c>CK_ArcoRequest_ReceivedDate</c>: the date of receipt in the zone of the tenant is the one of the instant of receipt, give or take the day the
    /// offset of an IANA zone moves it (from UTC−12 to UTC+14).
    /// </summary>
    public static string ReceivedDateCheck { get; } =
        "[ReceivedDate] BETWEEN DATEADD(day, -1, CAST([ReceivedAtUtc] AS date)) AND DATEADD(day, 1, CAST([ReceivedAtUtc] AS date))";

    /// <summary>
    /// <c>CK_ArcoRequest_Deadlines</c>: every deadline counts business days from a date that never counts (<see cref="ArcoTimers"/>), so each is after the
    /// receipt; the preventive alert comes before the end of the term to answer, and the forward within it (<see cref="ArcoTerms"/>), also once extended.
    /// </summary>
    public static string DeadlinesCheck { get; } =
        "[PreventiveAlertDate] > [ReceivedDate] AND [ResponseDueDate] > [PreventiveAlertDate] "
        + "AND ([ForwardDueDate] IS NULL OR ([ForwardDueDate] > [ReceivedDate] AND [ForwardDueDate] < [ResponseDueDate])) "
        + "AND ([EffectDueDate] IS NULL OR [EffectDueDate] > [ReceivedDate])";

    /// <summary>
    /// <c>CK_ArcoRequest_Forward</c>: a request Jornada received for an employer (<see cref="ArcoRequest.NeedsForward"/>) has a day to forward it, and is
    /// forwarded before any act of the responsible (<see cref="UnforwardedStatuses"/>); any other request has neither (<see cref="ArcoRefusal.ForwardNotNeeded"/>).
    /// </summary>
    public static string ForwardCheck { get; } =
        $"[Intake] NOT IN ({Quoted(Intakes)}) OR [Controller] NOT IN ({Quoted(Controllers)}) OR [Status] NOT IN ({Quoted(Statuses)}) "
        + $"OR ({NeedsForward} AND [ForwardDueDate] IS NOT NULL AND ([ForwardedAtUtc] IS NOT NULL OR [Status] IN ({Quoted(UnforwardedStatuses)}))) "
        + $"OR (NOT {NeedsForward} AND [ForwardDueDate] IS NULL AND [ForwardedAtUtc] IS NULL)";

    /// <summary>
    /// <c>CK_ArcoRequest_Order</c>: the acts happen in order (<see cref="ArcoRefusal.BeforeLastAct"/>): receipt, forward, extension, answer and closing, each
    /// never before the ones before it that happened. A comparison with a null is unknown, which a check lets through, and never hides a false one in a
    /// conjunction.
    /// </summary>
    public static string OrderCheck { get; } = InOrder("ReceivedAtUtc", "ForwardedAtUtc", "ExtendedAtUtc", "AnsweredAtUtc", "ClosedAtUtc");

    /// <summary>
    /// <c>CK_ArcoRequest_Extension</c>: the extension of each status (<see cref="StatusShapes"/>): one only from <c>InProgress</c>, so a request that was not
    /// analysed yet has none and an extended one has it.
    /// </summary>
    public static string ExtensionCheck { get; } =
        ShapeCheck(static shape => shape.Extended, "[ExtendedAtUtc] IS NOT NULL", "[ExtendedAtUtc] IS NULL");

    /// <summary>
    /// <c>CK_ArcoRequest_ExtensionReason</c>: the reason goes only with an extension and is not blank (<see cref="ArcoRefusal.ReasonMissing"/>); it may be
    /// dissociated (06 §5.4: free text is suppressed), so an extension without its reason is admitted.
    /// </summary>
    public static string ExtensionReasonCheck { get; } = "[ExtensionReason] IS NULL OR ([ExtendedAtUtc] IS NOT NULL AND LEN([ExtensionReason]) > 0)";

    /// <summary>
    /// <c>CK_ArcoRequest_Answer</c>: an answered request (answered or effected) has its determination, its outcome and the day to execute it
    /// (<see cref="ArcoTimers.Determine"/>); any other has none of them.
    /// </summary>
    public static string AnswerCheck { get; } = ShapeCheck(
        static shape => shape.Answered,
        "[AnsweredAtUtc] IS NOT NULL AND [OutcomeCode] IS NOT NULL AND [EffectDueDate] IS NOT NULL",
        "[AnsweredAtUtc] IS NULL AND [OutcomeCode] IS NULL AND [EffectDueDate] IS NULL");

    /// <summary><c>CK_ArcoRequest_OutcomeCode</c>.</summary>
    public static string OutcomeCodeCheck { get; } = $"[OutcomeCode] IS NULL OR [OutcomeCode] IN ({Quoted(Outcomes)})";

    /// <summary><c>CK_ArcoRequest_Rejection</c>: a rejected request says why; any other does not.</summary>
    public static string RejectionCheck { get; } =
        ShapeCheck(static shape => shape.Rejected, "[RejectionReasonCode] IS NOT NULL", "[RejectionReasonCode] IS NULL");

    /// <summary><c>CK_ArcoRequest_RejectionReasonCode</c>.</summary>
    public static string RejectionReasonCodeCheck { get; } = $"[RejectionReasonCode] IS NULL OR [RejectionReasonCode] IN ({Quoted(RejectionReasons)})";

    /// <summary><c>CK_ArcoRequest_Closed</c>: an effected, rejected or withdrawn request has its closing (<see cref="ArcoMachine.IsTerminal"/>); an open one has none.</summary>
    public static string ClosedCheck { get; } = ShapeCheck(static shape => shape.Closed, "[ClosedAtUtc] IS NOT NULL", "[ClosedAtUtc] IS NULL");

    /// <summary><c>CK_ArcoRequest_RequestNoteText</c>: a note that is kept is not blank; it is suppressed by clearing it (06 §5.4).</summary>
    public static string RequestNoteTextCheck { get; } = "[RequestNoteText] IS NULL OR LEN([RequestNoteText]) > 0";

    /// <summary><c>CK_ArcoRequestEvent_Act</c>.</summary>
    public static string ActCheck { get; } = $"[Act] IN ({Quoted(Acts)})";

    /// <summary><c>CK_ArcoRequestEvent_FromStatus</c>: null only for the receipt.</summary>
    public static string FromStatusCheck { get; } = $"[FromStatus] IS NULL OR [FromStatus] IN ({Quoted(Statuses)})";

    /// <summary><c>CK_ArcoRequestEvent_ToStatus</c>.</summary>
    public static string ToStatusCheck { get; } = $"[ToStatus] IN ({Quoted(Statuses)})";

    /// <summary><c>CK_ArcoRequestEvent_ActedAs</c>: one of the <see cref="EventParts"/>.</summary>
    public static string ActedAsCheck { get; } = $"[ActedAs] IN ({Quoted(EventParts)})";

    /// <summary>
    /// <c>CK_ArcoRequestEvent_Transition</c>: the event is one of <see cref="EventRows"/>: its act, the state before and after and the part that acted. The
    /// receipt and the other acts are apart, so a null <c>FromStatus</c> never leaves the condition unknown (which a check would let through).
    /// </summary>
    public static string TransitionCheck { get; } =
        $"[Act] NOT IN ({Quoted(Acts)}) OR ([FromStatus] IS NOT NULL AND [FromStatus] NOT IN ({Quoted(Statuses)})) OR [ToStatus] NOT IN ({Quoted(Statuses)}) "
        + $"OR [ActedAs] NOT IN ({Quoted(EventParts)}) "
        + $"OR ([FromStatus] IS NULL AND ({TransitionRows(EventRows.Where(static row => row.From is null))})) "
        + $"OR ([FromStatus] IS NOT NULL AND ({TransitionRows(EventRows.Where(static row => row.From is not null))}))";

    /// <summary><c>CK_ArcoRequestEvent_ActorKind</c>: the <c>[E]</c> vocabulary of 06 §1.4.</summary>
    public static string ActorKindCheck { get; } = $"[ActorKind] IN ({Quoted(ActorKinds)})";

    /// <summary>
    /// <c>CK_ArcoRequestEvent_Actor</c>: a person acts, with their user (<see cref="ActingActorKinds"/>; every act of <see cref="ArcoRequests"/> asks for
    /// one); never the system nor a kiosk. A person acts in their own name, and support always says on whose behalf (<c>OnBehalfOfUserId</c>): an
    /// append-only event that cannot say who support acted for would stay that way forever.
    /// </summary>
    public static string ActorCheck { get; } =
        $"[ActorKind] NOT IN ({Quoted(ActorKinds)}) "
        + $"OR ([ActorKind] = '{ComplianceVocabulary.UserActor}' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NULL) "
        + $"OR ([ActorKind] = '{SupportActor}' AND [ActorUserId] IS NOT NULL AND [OnBehalfOfUserId] IS NOT NULL)";

    /// <summary><c>CK_ArcoResolution_CanonicalVersion</c>: a version of the canonical form this code knows (<see cref="ArcoResolutions.CanonicalVersion"/>).</summary>
    public static string CanonicalVersionCheck { get; } = $"[CanonicalVersion] BETWEEN 1 AND {ArcoResolutions.CanonicalVersion}";

    /// <summary><c>CK_ArcoResolution_OutcomeCode</c>: what it amounts to (<see cref="ArcoResolution.Outcome"/>).</summary>
    public static string ResolutionOutcomeCheck { get; } = $"[OutcomeCode] IN ({Quoted(Outcomes)})";

    /// <summary><c>CK_ArcoResolution_CanonicalJson</c>: the canonical content is a JSON object (<see cref="ArcoResolutions.Canonical"/>; 06 §1.3).</summary>
    public static string CanonicalJsonCheck { get; } = "ISJSON([CanonicalJson], OBJECT) = 1";

    /// <summary><c>CK_ArcoCommandRun_Measure</c>.</summary>
    public static string MeasureCheck { get; } = $"[Measure] IN ({Quoted(Measures)})";

    /// <summary>
    /// <c>CK_ArcoCommandRun_MeasureOfCategory</c>: a measure the execution offers for the category (<see cref="CategoryMeasures"/>); a decision with another
    /// one could not be executed (<see cref="ArcoResolutionProblem.MeasureNotAvailable"/>).
    /// </summary>
    public static string MeasureOfCategoryCheck { get; } =
        $"[Measure] NOT IN ({Quoted(Measures)}) OR [DataCategory] NOT IN ({Quoted(RetentionVocabulary.DataCategories)}) OR "
        + string.Join(
            " OR ",
            CategoryMeasures
                .GroupBy(static entry => string.Join(",", entry.Measures))
                .Select(static group =>
                    $"([DataCategory] IN ({Quoted(group.Select(static entry => entry.Category.ToString()))}) "
                    + $"AND [Measure] IN ({Quoted(group.First().Measures.Select(static measure => measure.ToString()))}))"));

    /// <summary><c>CK_ArcoCommandRun_Completed</c>: a run is written when it ends, never before it started.</summary>
    public static string RunCompletedCheck { get; } = "[CompletedAtUtc] >= [StartedAtUtc]";

    /// <summary><c>CK_ArcoCommandRun_Counts</c>: how many items it touched and how many a legal hold kept (D28); a run with nothing to do counts zero.</summary>
    public static string CountsCheck { get; } = "[ItemCount] >= 0 AND [HeldCount] >= 0";

    /// <summary>The values as a list of SQL literals.</summary>
    public static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));

    // The kind of actor of a person of support acting in the tenant (06 §1.4 [E]).
    private const string SupportActor = "Support";

    // A request Jornada received for an employer (ArcoRequest.NeedsForward).
    private const string NeedsForward =
        $"([Intake] = '{nameof(ArcoIntake.ReceivedByJornada)}' AND [Controller] = '{nameof(ArcoController.Employer)}')";

    // Each instant is never before any of the ones listed before it.
    private static string InOrder(params string[] instants) =>
        string.Join(" AND ", instants.SelectMany((later, index) => instants.Take(index).Select(earlier => $"[{later}] >= [{earlier}]")));

    // A check over the shapes of the statuses: a value outside the vocabulary passes (its own check refuses it), a status where the column may be either way
    // passes, and the others have it or not.
    private static string ShapeCheck(
        Func<(ArcoRequestStatus Status, bool? Extended, bool Answered, bool Rejected, bool Closed), bool?> has,
        string present,
        string absent)
    {
        var parts = new List<string> { $"[Status] NOT IN ({Quoted(Statuses)})" };
        var either = StatusShapes.Where(shape => has(shape) is null).Select(static shape => shape.Status.ToString()).ToList();
        var with = StatusShapes.Where(shape => has(shape) is true).Select(static shape => shape.Status.ToString()).ToList();
        var without = StatusShapes.Where(shape => has(shape) is false).Select(static shape => shape.Status.ToString()).ToList();
        if (either.Count > 0)
        {
            parts.Add($"[Status] IN ({Quoted(either)})");
        }

        if (with.Count > 0)
        {
            parts.Add($"([Status] IN ({Quoted(with)}) AND {present})");
        }

        if (without.Count > 0)
        {
            parts.Add($"([Status] IN ({Quoted(without)}) AND {absent})");
        }

        return string.Join(" OR ", parts);
    }

    // The rows of the events, one per act and pair of states, with the parts that may do it.
    private static string TransitionRows(IEnumerable<(ArcoAct Act, ArcoRequestStatus? From, ArcoRequestStatus To, ArcoParts Part)> rows) =>
        string.Join(
            " OR ",
            rows.GroupBy(static row => (row.Act, row.From, row.To))
                .Select(static group =>
                    $"([Act] = '{group.Key.Act}'"
                    + (group.Key.From is { } from ? $" AND [FromStatus] = '{from}'" : string.Empty)
                    + $" AND [ToStatus] = '{group.Key.To}' AND [ActedAs] IN ({Quoted(group.Select(static row => row.Part.ToString()))}))"));

    private static (ArcoAct Act, ArcoRequestStatus? From, ArcoRequestStatus To, ArcoParts Part)[] EventRowsOf(IReadOnlyList<ArcoController> controllers)
    {
        var receipts = controllers.SelectMany(static controller => Enum.GetValues<ArcoIntake>()
            .Where(intake => controller != ArcoController.Jornada || intake == ArcoIntake.ReceivedByJornada)
            .Select(intake => (ArcoAct.Receive, (ArcoRequestStatus?)null, ArcoMachine.Start(intake), ArcoRequests.RegistrarOf(intake, controller))));
        var acts = controllers.SelectMany(static controller => ArcoMachine.Transitions.Select(row =>
            (row.Act, (ArcoRequestStatus?)row.From, row.To, row.Role switch
            {
                ArcoRole.Subject => ArcoParts.Subject,
                ArcoRole.Responsible => ArcoMachine.ResponsibleOf(controller),
                _ => ArcoParts.JornadaProcessor,
            })));
        return [.. receipts.Concat(acts).Distinct()];
    }
}
