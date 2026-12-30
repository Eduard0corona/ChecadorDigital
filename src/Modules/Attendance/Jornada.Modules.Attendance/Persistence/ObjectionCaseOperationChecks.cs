namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// The check constraints of <c>att.TimesheetObjectionCaseOperation</c> and <c>att.TimesheetObjectionCaseLink</c> (06 ENT-TimesheetObjectionCaseOperation,
/// ENT-TimesheetObjectionCaseLink; ADR-IMP-014 step 6 and point 7; BLK-F1-028 part 28f-2a-2), written from <see cref="AttendanceVocabulary"/>.
/// </summary>
/// <remarks>
/// As <see cref="TimesheetChecks"/>, each check of a rule lets a value outside its vocabulary through, so the check of the vocabulary is the one that refuses
/// it, and the nullable columns are split before they are compared. The rows come first: a static initializer only reads what is above it.
/// </remarks>
internal static class ObjectionCaseOperationChecks
{
    /// <summary>
    /// The shape of each kind of link (06: "con <c>PriorCase</c>", "con <c>Correction</c>", "con <c>Origin</c>", "con <c>Reference</c> y
    /// <c>ReferenceReview</c>"): its kind, its role, and the columns it must have (<c>true</c>) or must not have (<c>false</c>), in the order of
    /// <see cref="LinkColumns"/>.
    /// </summary>
    public static IReadOnlyList<(string Kind, string? Role, bool[] Has)> LinkShapes { get; } =
    [
        (AttendanceVocabulary.PriorCaseLink, null, [true, false, false, false, false, false, false]),
        (AttendanceVocabulary.CorrectionLink, AttendanceVocabulary.OriginRole, [false, true, true, true, false, false, false]),
        (AttendanceVocabulary.CorrectionLink, AttendanceVocabulary.ReferenceRole, [false, true, true, false, true, true, false]),
        (AttendanceVocabulary.ReferenceReviewLink, null, [false, true, true, false, true, true, true]),
    ];

    /// <summary>The nullable columns whose presence the kind of a link decides.</summary>
    public static IReadOnlyList<string> LinkColumns { get; } =
        ["PriorCaseId", "CorrectionId", "WorkdayDate", "OperationId", "SourceCaseId", "Provenance", "ReviewReasonCode"];

    /// <summary><c>CK_TimesheetObjectionCaseOperation_Status</c>.</summary>
    public static string StatusCheck { get; } = $"[Status] IN ({Quoted(AttendanceVocabulary.OperationStatuses)})";

    /// <summary><c>CK_TimesheetObjectionCaseOperation_Correction</c> (06): <c>Confirmed</c> ⇔ <c>CorrectionId</c> not null.</summary>
    public static string CorrectionCheck { get; } =
        $"([Status] = '{AttendanceVocabulary.OperationConfirmed}' AND [CorrectionId] IS NOT NULL) "
        + $"OR ([Status] <> '{AttendanceVocabulary.OperationConfirmed}' AND [CorrectionId] IS NULL)";

    /// <summary><c>CK_TimesheetObjectionCaseOperation_OutcomeCode</c> (06): <c>Rejected</c> ⇒ <c>OutcomeCode</c> not null.</summary>
    public static string OutcomeCodeCheck { get; } = $"[Status] <> '{AttendanceVocabulary.OperationRejected}' OR [OutcomeCode] IS NOT NULL";

    /// <summary><c>CK_TimesheetObjectionCaseOperation_Propagated</c> (06): <c>ReferencePropagatedAtUtc</c> not null ⇒ <c>Confirmed</c>.</summary>
    public static string PropagatedCheck { get; } = $"[ReferencePropagatedAtUtc] IS NULL OR [Status] = '{AttendanceVocabulary.OperationConfirmed}'";

    /// <summary><c>CK_TimesheetObjectionCaseOperation_RequestJson</c> (06 §1.3: JSON with <c>ISJSON</c>): the proposal is an object.</summary>
    public const string RequestJsonCheck = "ISJSON([RequestJson], OBJECT) = 1";

    /// <summary>The filter of <c>IX_TimesheetObjectionCaseOperation_Unsettled</c>: what the close and the reconciliation look for.</summary>
    public static string UnsettledFilter { get; } =
        $"[Status] IN ('{AttendanceVocabulary.OperationPending}', '{AttendanceVocabulary.OperationUncertain}')";

    /// <summary>The filter of <c>IX_TimesheetObjectionCaseOperation_Unpropagated</c>: a confirmation whose propagation has not ended (<c>PA-028-41</c>).</summary>
    public static string UnpropagatedFilter { get; } =
        $"[Status] = '{AttendanceVocabulary.OperationConfirmed}' AND [ReferencePropagatedAtUtc] IS NULL";

    /// <summary><c>CK_TimesheetObjectionCaseLink_LinkKind</c>.</summary>
    public static string LinkKindCheck { get; } = $"[LinkKind] IN ({Quoted(AttendanceVocabulary.LinkKinds)})";

    /// <summary><c>CK_TimesheetObjectionCaseLink_Role</c>.</summary>
    public static string RoleCheck { get; } = $"[Role] IS NULL OR [Role] IN ({Quoted(AttendanceVocabulary.LinkRoles)})";

    /// <summary><c>CK_TimesheetObjectionCaseLink_Provenance</c>.</summary>
    public static string ProvenanceCheck { get; } = $"[Provenance] IS NULL OR [Provenance] IN ({Quoted(AttendanceVocabulary.LinkProvenances)})";

    /// <summary><c>CK_TimesheetObjectionCaseLink_ReviewReasonCode</c>.</summary>
    public static string ReviewReasonCheck { get; } =
        $"[ReviewReasonCode] IS NULL OR [ReviewReasonCode] IN ({Quoted(AttendanceVocabulary.LinkReviewReasons)})";

    /// <summary>
    /// <c>CK_TimesheetObjectionCaseLink_Shape</c> (06: "CK de forma por <c>LinkKind</c> y <c>Role</c>"): one of <see cref="LinkShapes"/>, each column there
    /// or not as its row says. A kind or a role outside its vocabulary goes through, for its own check to refuse it.
    /// </summary>
    public static string LinkShapeCheck { get; } =
        $"[LinkKind] NOT IN ({Quoted(AttendanceVocabulary.LinkKinds)}) OR ([Role] IS NOT NULL AND [Role] NOT IN ({Quoted(AttendanceVocabulary.LinkRoles)})) "
        + string.Join(" ", LinkShapes.Select(static shape =>
            $"OR ([LinkKind] = '{shape.Kind}' AND {(shape.Role is null ? "[Role] IS NULL" : $"[Role] IS NOT NULL AND [Role] = '{shape.Role}'")} AND "
            + string.Join(" AND ", LinkColumns.Select((column, index) => $"[{column}] IS {(shape.Has[index] ? "NOT NULL" : "NULL")}"))
            + ")"));

    /// <summary><c>CK_TimesheetObjectionCaseLink_PriorCase</c> (06): a case is never its own earlier case.</summary>
    public const string PriorCaseCheck = "[PriorCaseId] IS NULL OR [PriorCaseId] <> [CaseId]";

    /// <summary><c>CK_TimesheetObjectionCaseLink_SourceCase</c> (06): the case where the correction has its <c>Origin</c> is another one.</summary>
    public const string SourceCaseCheck = "[SourceCaseId] IS NULL OR [SourceCaseId] <> [CaseId]";

    /// <summary>
    /// <c>CK_TimesheetObjectionCaseLink_Actor</c>, the block <c>[E]</c> of 06 §1.4 as in <c>time.PunchCorrectionOperationOutcome</c>: a person (the
    /// confirmation at the call of HR) always with their user, or the system (the job of the references, a reconciliation) only as the system.
    /// </summary>
    public static string LinkActorCheck { get; } =
        $"([ActorKind] = '{AttendanceVocabulary.SystemActor}' AND [ActorUserId] IS NULL AND [OnBehalfOfUserId] IS NULL) OR "
        + $"([ActorKind] = '{AttendanceVocabulary.UserActor}' AND [ActorUserId] IS NOT NULL)";

    /// <summary>The filter of <c>UQ_TimesheetObjectionCaseLink_Origin</c>: one originating case per correction and tenant.</summary>
    public static string OriginFilter { get; } = $"[Role] = '{AttendanceVocabulary.OriginRole}'";

    private static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));
}
