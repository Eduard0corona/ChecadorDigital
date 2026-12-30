using Jornada.Modules.TimeTracking.Domain.Corrections;
using Jornada.Modules.TimeTracking.Punches;

namespace Jornada.Modules.TimeTracking.Corrections;

/// <summary>
/// The check constraints of <c>time.PunchCorrection</c>, <c>time.PunchCorrectionEvent</c> and <c>time.PunchCorrectionOperationOutcome</c>, written from
/// the domain (<see cref="CorrectionShape"/>, <see cref="CorrectionMachine"/>), so the database and the domain keep the same RN-160 and RN-187: a row the
/// domain refuses cannot be inserted either, whoever writes it.
/// </summary>
internal static class CorrectionVocabulary
{
    /// <summary>06 ENT-PunchCorrection <c>Kind</c>.</summary>
    public static IReadOnlyList<string> Kinds { get; } = Enum.GetNames<CorrectionKind>();

    /// <summary>06 ENT-PunchCorrection <c>Origin</c>.</summary>
    public static IReadOnlyList<string> Origins { get; } = Enum.GetNames<CorrectionOrigin>();

    /// <summary>06 ENT-PunchCorrection <c>Status</c>.</summary>
    public static IReadOnlyList<string> Statuses { get; } = Enum.GetNames<CorrectionStatus>();

    /// <summary>The open statuses (<see cref="CorrectionStatuses.IsOpen"/>): the filter of <c>UQ_PunchCorrection_OpenPerPunch</c>, one open correction per punch (RN-160).</summary>
    public static IReadOnlyList<string> OpenStatuses { get; } = [.. Where(CorrectionStatuses.IsOpen)];

    /// <summary>06 ENT-PunchCorrectionEvent <c>EventType</c>.</summary>
    public static IReadOnlyList<string> EventTypes { get; } = Enum.GetNames<CorrectionEventType>();

    /// <summary>The parts of <see cref="CorrectionActors"/> one actor plays in an event (06 ENT-PunchCorrectionEvent <c>ActorRole</c>).</summary>
    public static IReadOnlyList<string> ActorRoles { get; } =
        [.. Enum.GetValues<CorrectionActors>().Where(static part => part != CorrectionActors.None).Select(static part => part.ToString())];

    /// <summary>The part of the one who proposes, requests or counterproposes: the first event of a correction.</summary>
    public const string ProposerRole = nameof(CorrectionActors.Proposer);

    /// <summary>The part of the system (<c>CorrectionDeadlineJob</c>).</summary>
    public const string SystemRole = nameof(CorrectionActors.System);

    /// <summary>06 §1.4, block <c>[E]</c>: the system acted.</summary>
    public const string SystemActor = "System";

    /// <summary>
    /// <c>CK_PunchCorrection_Shape</c>: each kind with exactly its values (<see cref="CorrectionShape.Uses"/>), and a reassignment to the day before or after
    /// (RN-160). 06 asks each kind for the values it needs; the domain also refuses the ones it does not use, and so does this.
    /// </summary>
    public static string ShapeCheck { get; } = string.Join(" OR ", Enum.GetValues<CorrectionKind>().Select(static kind =>
    {
        var (target, type, time, date) = CorrectionShape.Uses(kind);
        var shape = $"([Kind] = '{kind}' AND {Present("TargetPunchId", target)} AND {Present("ProposedPunchType", type)} AND "
            + $"{Present("ProposedOccurredAtUtc", time)} AND {Present("ProposedWorkdayDate", date)}";
        return date ? $"{shape} AND ABS(DATEDIFF(day, [WorkdayDate], [ProposedWorkdayDate])) = 1)" : $"{shape})";
    }));

    /// <summary><c>CK_PunchCorrection_ProposedPunchType</c>: a type of 06 ENT-Punch.</summary>
    public static string ProposedTypeCheck { get; } = $"[ProposedPunchType] IS NULL OR [ProposedPunchType] IN ({Quoted(PunchVocabulary.PunchTypes)})";

    /// <summary>06 <c>CK_PunchCorrection_Applied</c>: <c>AppliedAtUtc</c> exactly when the status changes the value in force (RN-162).</summary>
    public static string AppliedCheck { get; } =
        $"([Status] IN ({Quoted(Where(CorrectionStatuses.IsApplied))}) AND [AppliedAtUtc] IS NOT NULL) OR "
        + $"([Status] NOT IN ({Quoted(Where(CorrectionStatuses.IsApplied))}) AND [AppliedAtUtc] IS NULL)";

    /// <summary>
    /// <c>CK_PunchCorrection_OriginStatus</c>: only the statuses RN-187 reaches from the first status of the origin. A request of the worker never waits for
    /// the worker nor is resolved by the employer; a proposal of the employer never waits for approval.
    /// </summary>
    public static string OriginStatusCheck { get; } = string.Join(" OR ", Enum.GetValues<CorrectionOrigin>()
        .Select(static origin => $"([Origin] = '{origin}' AND [Status] IN ({Quoted(Reachable(origin).Select(static status => status.ToString()))}))"));

    /// <summary><c>CK_PunchCorrection_CreatedPunch</c>: only an applied <c>AddPunch</c> creates a punch.</summary>
    public static string CreatedPunchCheck { get; } =
        $"[CreatedPunchId] IS NULL OR ([Kind] = '{CorrectionKind.AddPunch}' AND [Status] IN ({Quoted(Where(CorrectionStatuses.IsApplied))}))";

    /// <summary><c>CK_PunchCorrection_Objection</c>: the corrections of an objection, and only they, carry its case (RN-169, D29).</summary>
    public static string ObjectionCheck { get; } =
        $"([Origin] = '{CorrectionOrigin.Objection}' AND [ObjectionCaseId] IS NOT NULL) OR ([Origin] <> '{CorrectionOrigin.Objection}' AND [ObjectionCaseId] IS NULL)";

    /// <summary>
    /// <c>CK_PunchCorrection_ObjectionOperation</c> (ADR-IMP-014): the operation of the port of the objection only with its case, and every correction of an
    /// objection enters through the port with its operation. Beside <see cref="ObjectionCheck"/>, so the operation is also only of an objection.
    /// </summary>
    public static string ObjectionOperationCheck { get; } =
        $"([ObjectionOperationId] IS NULL OR [ObjectionCaseId] IS NOT NULL) AND ([Origin] <> '{CorrectionOrigin.Objection}' OR [ObjectionOperationId] IS NOT NULL)";

    /// <summary>06 ENT-PunchCorrectionOperationOutcome <c>Outcome</c>: the port created the correction.</summary>
    public const string CreatedOutcome = "Created";

    /// <summary>06 ENT-PunchCorrectionOperationOutcome <c>Outcome</c>: the port refused it by a rule of RN-160…RN-166.</summary>
    public const string RejectedOutcome = "Rejected";

    /// <summary>06 ENT-PunchCorrectionOperationOutcome <c>Outcome</c>.</summary>
    public static IReadOnlyList<string> OperationOutcomes { get; } = [CreatedOutcome, RejectedOutcome];

    /// <summary>The length of 06 ENT-PunchCorrectionOperationOutcome <c>Outcome</c>.</summary>
    public const int OperationOutcomeMaxLength = 16;

    /// <summary>The length of 06 ENT-PunchCorrectionOperationOutcome <c>RejectionCode</c>: a code of 07 §1.3, with no check of the catalogue.</summary>
    public const int RejectionCodeMaxLength = 48;

    /// <summary>
    /// <c>CK_PunchCorrectionOperationOutcome_Outcome</c> (06): a created correction names its correction and no code; a rejection names its code and no
    /// correction. Nothing else is an outcome.
    /// </summary>
    public static string OperationOutcomeCheck { get; } =
        $"([Outcome] = '{CreatedOutcome}' AND [CorrectionId] IS NOT NULL AND [RejectionCode] IS NULL) OR "
        + $"([Outcome] = '{RejectedOutcome}' AND [CorrectionId] IS NULL AND [RejectionCode] IS NOT NULL)";

    /// <summary>
    /// <c>CK_PunchCorrectionOperationOutcome_Actor</c>, the block <c>[E]</c> of 06 §1.4: the port decides for a person (their call through Attendance) or
    /// for the system (a reconciliation), the system only as the system and a person always with their user.
    /// </summary>
    public static string OperationOutcomeActorCheck { get; } =
        $"([ActorKind] = '{SystemActor}' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL) OR "
        + $"([ActorKind] = '{PunchVocabulary.UserActor}' AND [ActorUserId] IS NOT NULL)";

    /// <summary>
    /// <c>CK_PunchCorrectionEvent_Transition</c>: the first event of each origin (<see cref="CorrectionMachine.Start"/>, by its proposer) or a row of RN-187
    /// with the part that row asks for.
    /// </summary>
    public static string TransitionCheck { get; } = string.Join(" OR ", FirstEvents().Concat(Rows()));

    /// <summary><c>CK_PunchCorrectionEvent_Actor</c>: the system only as the system, and a person always with their user.</summary>
    public static string ActorCheck { get; } =
        $"([ActorRole] = '{SystemRole}' AND [ActorKind] = '{SystemActor}' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL) OR "
        + $"([ActorRole] <> '{SystemRole}' AND [ActorKind] = '{PunchVocabulary.UserActor}' AND [ActorUserId] IS NOT NULL)";

    /// <summary>
    /// <c>CK_PunchCorrectionEvent_Note</c>: a rejection carries its comment (RN-187 "comentario") and a resolution by the employer its justification
    /// (RN-164). The rejection of a request by its approver keeps its comment with its step in Requests (<c>req.RequestNote</c>, BLK-F1-019 part 19h-3a),
    /// since the port carries no free text (ADR-020), so its event has no note here.
    /// </summary>
    public static string NoteCheck { get; } =
        $"[EventType] NOT IN ('{CorrectionEventType.Rejected}', '{CorrectionEventType.EmployerResolved}') OR [NoteId] IS NOT NULL OR "
        + $"([EventType] = '{CorrectionEventType.Rejected}' AND [ActorRole] = '{CorrectionActors.Approver}')";

    /// <summary>
    /// <c>CK_PunchCorrectionEvent_Evidence</c>: a resolution by the employer carries its evidence (06: "obligatorio en <c>EmployerResolved</c>", RN-164), an
    /// attachment or, until the attachments exist, its description in a note (part 19g).
    /// </summary>
    public static string EvidenceCheck { get; } =
        $"[EventType] <> '{CorrectionEventType.EmployerResolved}' OR [EvidenceAttachmentId] IS NOT NULL OR [EvidenceNoteId] IS NOT NULL";

    /// <summary>The statuses RN-187 reaches from the first status of <paramref name="origin"/>.</summary>
    public static IReadOnlySet<CorrectionStatus> Reachable(CorrectionOrigin origin)
    {
        var employer = CorrectionOrigins.IsEmployer(origin);
        var reached = new HashSet<CorrectionStatus> { CorrectionMachine.Start(origin).Status };
        var pending = new Queue<CorrectionStatus>(reached);
        while (pending.TryDequeue(out var from))
        {
            foreach (var row in CorrectionMachine.Transitions.Where(row => row.From == from && (!row.EmployerOriginOnly || employer)))
            {
                if (reached.Add(row.To))
                {
                    pending.Enqueue(row.To);
                }
            }
        }

        return reached;
    }

    private static IEnumerable<string> FirstEvents() =>
        Enum.GetValues<CorrectionOrigin>()
            .SelectMany(static origin => new[] { CorrectionMachine.Start(origin), CorrectionMachine.Start(origin, counterProposal: true) })
            .Distinct()
            .Select(static first => $"([FromStatus] IS NULL AND [EventType] = '{first.Event}' AND [ToStatus] = '{first.Status}' AND [ActorRole] = '{ProposerRole}')");

    private static IEnumerable<string> Rows() =>
        CorrectionMachine.Transitions
            .Select(static row => (row.From, row.Event, row.To, row.Actor))
            .Distinct()
            .Select(static row => $"([FromStatus] = '{row.From}' AND [EventType] = '{row.Event}' AND [ToStatus] = '{row.To}' AND [ActorRole] = '{row.Actor}')");

    private static string Present(string column, bool used) => used ? $"[{column}] IS NOT NULL" : $"[{column}] IS NULL";

    private static IEnumerable<string> Where(Func<CorrectionStatus, bool> predicate) =>
        Enum.GetValues<CorrectionStatus>().Where(predicate).Select(static status => status.ToString());

    /// <summary>The values quoted for an <c>IN</c> list.</summary>
    public static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
