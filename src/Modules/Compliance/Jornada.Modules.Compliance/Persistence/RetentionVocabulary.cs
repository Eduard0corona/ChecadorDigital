using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Domain.Retention;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// The values the columns of the legal holds, the retention runs and the purge log admit, their lengths and their check constraints (06 ENT-LegalHold,
/// ENT-RetentionRun, ENT-PurgeLogEntry; BLK-F1-033 part 33b-1), written from the domain of part 33a-1 (<see cref="LegalHolds"/>, <see cref="DataCategory"/>)
/// and the vocabulary of 06 in <see cref="RetentionRunStatus"/>, <see cref="PurgeLogStore"/> and <see cref="PurgeLogAction"/>, so a row the domain would not
/// write cannot be inserted either, whoever writes it.
/// </summary>
/// <remarks>
/// Each check about a status or a kind lets through a value outside its vocabulary (<c>[Status] NOT IN (…) OR …</c>), so that the check of the vocabulary is
/// the one that refuses it: every check refuses exactly the rows that break its own rule (as in <c>notif</c>, BLK-F1-021 part 21b).
/// </remarks>
internal static class RetentionVocabulary
{
    /// <summary>06 ENT-LegalHold <c>ScopeType</c> vc(16).</summary>
    public const int ScopeTypeLength = 16;

    /// <summary>06 ENT-LegalHold and ENT-RetentionRun <c>Status</c> vc(16).</summary>
    public const int StatusLength = 16;

    /// <summary>06 <c>DataCategory</c> vc(32), the same in <c>compl.RetentionPolicy</c>, <c>compl.PurgeLogEntry</c> and the categories of a hold.</summary>
    public const int DataCategoryLength = 32;

    /// <summary>06 ENT-PurgeLogEntry <c>Store</c> vc(8).</summary>
    public const int StoreLength = 8;

    /// <summary>06 ENT-PurgeLogEntry <c>Action</c> vc(16).</summary>
    public const int ActionLength = 16;

    /// <summary>06 ENT-LegalHold <c>CaseReference</c> nvc(120), the length the domain checks (<see cref="LegalHolds.CaseReferenceMaxLength"/>).</summary>
    public const int CaseReferenceLength = LegalHolds.CaseReferenceMaxLength;

    /// <summary>06 ENT-LegalHold <c>Reason</c> and <c>ReleaseReason</c> nvc(400), the length the domain checks (<see cref="LegalHolds.ReasonMaxLength"/>).</summary>
    public const int ReasonLength = LegalHolds.ReasonMaxLength;

    /// <summary>06 ENT-LegalHold <c>ScopeType</c> (<see cref="LegalHoldScopeType"/>).</summary>
    public static IReadOnlyList<string> ScopeTypes { get; } = Enum.GetNames<LegalHoldScopeType>();

    /// <summary>06 ENT-LegalHold <c>Status</c> (<see cref="LegalHoldStatus"/>).</summary>
    public static IReadOnlyList<string> HoldStatuses { get; } = Enum.GetNames<LegalHoldStatus>();

    /// <summary>The categories a hold names and a purge logs (<see cref="DataCategory"/>, 06 ENT-RetentionPolicy).</summary>
    public static IReadOnlyList<string> DataCategories { get; } = Enum.GetNames<DataCategory>();

    /// <summary>06 ENT-RetentionRun <c>Status</c> (<see cref="RetentionRunStatus"/>).</summary>
    public static IReadOnlyList<string> RunStatuses { get; } = Enum.GetNames<RetentionRunStatus>();

    /// <summary>The statuses of a run that has not ended, so it has no <c>CompletedAtUtc</c>.</summary>
    public static IReadOnlyList<string> OpenRunStatuses { get; } = [nameof(RetentionRunStatus.Running)];

    /// <summary>06 ENT-PurgeLogEntry <c>Store</c> (<see cref="PurgeLogStore"/>).</summary>
    public static IReadOnlyList<string> Stores { get; } = Enum.GetNames<PurgeLogStore>();

    /// <summary>06 ENT-PurgeLogEntry <c>Action</c> (<see cref="PurgeLogAction"/>).</summary>
    public static IReadOnlyList<string> Actions { get; } = Enum.GetNames<PurgeLogAction>();

    /// <summary>
    /// Whether a hold in each status has its release (who, when and why): an active hold has none, a released one has all of it
    /// (<see cref="LegalHold.Status"/> is <see cref="LegalHoldStatus.Released"/> exactly when it has a <see cref="LegalHold.Release"/>).
    /// </summary>
    public static IReadOnlyList<(LegalHoldStatus Status, bool Released)> ReleaseShapes { get; } =
    [
        (LegalHoldStatus.Active, false),
        (LegalHoldStatus.Released, true),
    ];

    /// <summary><c>CK_LegalHold_ScopeType</c>.</summary>
    public static string ScopeTypeCheck { get; } = $"[ScopeType] IN ({Quoted(ScopeTypes)})";

    /// <summary><c>CK_LegalHold_ScopeId</c>: a hold always names its subject (<see cref="LegalHoldProblem.ScopeMissing"/>: never the empty id).</summary>
    public static string ScopeIdCheck { get; } = $"[ScopeId] <> '{Guid.Empty}'";

    /// <summary>
    /// <c>CK_LegalHold_TenantScope</c>: a hold of the whole tenant names the tenant as its subject (<see cref="LegalHoldScopeType.Tenant"/>: "<c>ScopeId</c>
    /// is the <c>TenantId</c>"), never another one.
    /// </summary>
    public static string TenantScopeCheck { get; } = $"[ScopeType] <> '{nameof(LegalHoldScopeType.Tenant)}' OR [ScopeId] = [TenantId]";

    /// <summary>
    /// <c>CK_LegalHold_Period</c>: the period of the data, inclusive at both ends, never inverted (<see cref="LegalHoldProblem.PeriodInverted"/>); a single
    /// day is a period. Either end may be open.
    /// </summary>
    public static string PeriodCheck { get; } = "[PeriodFrom] IS NULL OR [PeriodTo] IS NULL OR [PeriodTo] >= [PeriodFrom]";

    /// <summary><c>CK_LegalHold_CaseReference</c>: the case file is named (<see cref="LegalHoldProblem.CaseReferenceMissing"/>; D28).</summary>
    public static string CaseReferenceCheck { get; } = "LEN([CaseReference]) > 0";

    /// <summary><c>CK_LegalHold_Reason</c>: the reason is given (<see cref="LegalHoldProblem.ReasonMissing"/>; D56).</summary>
    public static string ReasonCheck { get; } = "LEN([Reason]) > 0";

    /// <summary><c>CK_LegalHold_Status</c>.</summary>
    public static string HoldStatusCheck { get; } = $"[Status] IN ({Quoted(HoldStatuses)})";

    /// <summary>
    /// <c>CK_LegalHold_Release</c>: the release of each status (<see cref="ReleaseShapes"/>). A released hold says who released it, when (never before
    /// its placement: <see cref="LegalHoldRefusal.BeforePlacement"/>) and why (<see cref="LegalHoldRefusal.ReasonMissing"/>); an active one says none of it.
    /// </summary>
    public static string ReleaseCheck { get; } =
        $"[Status] NOT IN ({Quoted(HoldStatuses)}) OR "
        + string.Join(" OR ", ReleaseShapes.Select(static shape => $"([Status] = '{shape.Status}' AND {(shape.Released ? Released : NotReleased)})"));

    /// <summary><c>CK_LegalHoldCategory_DataCategory</c> and <c>CK_PurgeLogEntry_DataCategory</c>: one of the ten categories of 06.</summary>
    public static string DataCategoryCheck { get; } = $"[DataCategory] IN ({Quoted(DataCategories)})";

    /// <summary><c>CK_RetentionRun_Status</c>.</summary>
    public static string RunStatusCheck { get; } = $"[Status] IN ({Quoted(RunStatuses)})";

    /// <summary>
    /// <c>CK_RetentionRun_Completed</c>: an open run has no end; a closed one (completed or failed) has its end, never before its start. Each comparison
    /// goes with <c>IS NOT NULL</c>: a check constraint passes when its condition is unknown.
    /// </summary>
    public static string RunCompletedCheck { get; } =
        $"[Status] NOT IN ({Quoted(RunStatuses)}) "
        + $"OR ([Status] IN ({Quoted(OpenRunStatuses)}) AND [CompletedAtUtc] IS NULL) "
        + $"OR ([Status] NOT IN ({Quoted(OpenRunStatuses)}) AND [CompletedAtUtc] IS NOT NULL AND [CompletedAtUtc] >= [StartedAtUtc])";

    /// <summary><c>CK_RetentionRun_SummaryJson</c>: the summary of a run is a JSON object (06 §1.3); it starts empty (<c>{}</c>).</summary>
    public static string SummaryJsonCheck { get; } = "ISJSON([SummaryJson], OBJECT) = 1";

    /// <summary><c>CK_PurgeLogEntry_Store</c>.</summary>
    public static string StoreCheck { get; } = $"[Store] IN ({Quoted(Stores)})";

    /// <summary><c>CK_PurgeLogEntry_Action</c>.</summary>
    public static string ActionCheck { get; } = $"[Action] IN ({Quoted(Actions)})";

    /// <summary><c>CK_PurgeLogEntry_ItemCount</c>: how many items it touched or skipped; a category with nothing to do logs zero.</summary>
    public static string ItemCountCheck { get; } = "[ItemCount] >= 0";

    /// <summary>
    /// <c>CK_PurgeLogEntry_Origin</c>: an entry comes from exactly one of a retention run (the term of a category, BLK-F2-001) or an ARCO request (a
    /// resolution of its responsible party executed by the tool, part 33h-1), never both and never neither (note of BLK-F1-033 §4, <c>SUPUESTO</c> 6).
    /// </summary>
    public static string OriginCheck { get; } =
        "([RetentionRunId] IS NOT NULL AND [ArcoRequestId] IS NULL) OR ([RetentionRunId] IS NULL AND [ArcoRequestId] IS NOT NULL)";

    /// <summary>The values as a list of SQL literals.</summary>
    public static string Quoted(IEnumerable<string> values) => string.Join(", ", values.Select(static value => $"'{value}'"));

    // A released hold: who, when (not before its placement) and a reason that is not blank.
    private const string Released =
        "[ReleasedByUserId] IS NOT NULL AND [ReleasedAtUtc] IS NOT NULL AND [ReleasedAtUtc] >= [PlacedAtUtc] AND [ReleaseReason] IS NOT NULL AND LEN([ReleaseReason]) > 0";

    // A hold that was not released: none of its release.
    private const string NotReleased = "[ReleasedByUserId] IS NULL AND [ReleasedAtUtc] IS NULL AND [ReleaseReason] IS NULL";
}
