using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.ApprovalStep</c> (06 ENT-ApprovalStep, glossary <c>ApprovalStep</c>): the decision, pending or taken, of an approver at one level of the
/// route of a subject. The single source of the inbox (07 API-Approvals): it covers the subjects of other modules that ask for it with
/// <c>OpenApprovalV1</c> (ADR-020). Mutable (06 §5.1, "Configuración y solicitudes"); BLK-F1-019 part 19h-1 opens only the first level.
/// </summary>
internal sealed class ApprovalStep : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The module that owns the subject (<see cref="RequestsVocabulary.SubjectModules"/>).</summary>
    public string SubjectModule { get; set; } = "";

    /// <summary>The type of the subject (<see cref="RequestsVocabulary.SubjectTypes"/>).</summary>
    public string SubjectType { get; set; } = "";

    public Guid SubjectId { get; set; }

    /// <summary>The worker the subject is about, who never approves it (RN-201).</summary>
    public EmployeeId SubjectEmployeeId { get; set; }

    public UserId RequesterUserId { get; set; }

    /// <summary>Its level in the route, from 1.</summary>
    public byte Level { get; set; }

    /// <summary>Who decides it (<see cref="RequestsVocabulary.AssigneeKinds"/>).</summary>
    public string AssigneeKind { get; set; } = "";

    /// <summary>The employee who decides it, for <c>DirectManager</c> and <c>ManagerOfManager</c>.</summary>
    public EmployeeId? AssigneeEmployeeId { get; set; }

    /// <summary>The user who decides it, for <c>SpecificUser</c> (and a delegate, BLK-F2-004).</summary>
    public UserId? AssigneeUserId { get; set; }

    /// <summary>The manager whose delegate decides it (RN-202, BLK-F2-004); null until then.</summary>
    public EmployeeId? DelegatedFromEmployeeId { get; set; }

    /// <summary><see cref="RequestsVocabulary.StepStatuses"/>.</summary>
    public string Status { get; set; } = "";

    /// <summary>
    /// When it escalates (RN-203); null only in a step of a route with a notice without escalation (<c>NoticeOnly</c>, 06 ENT-ApprovalStep), which is never
    /// due. Nullable since BLK-F2-004 part 4h-2b-2 so that the readers already take it; nothing writes a null yet (part 4i).
    /// </summary>
    public DateTime? DueAtUtc { get; set; }

    /// <summary>How many times it escalated (RN-203, BLK-F2-004); 0 until then.</summary>
    public byte EscalationLevel { get; set; }

    public UserId? DecidedByUserId { get; set; }

    public DateTime? DecidedAtUtc { get; set; }

    /// <summary>The <c>changes</c> of the decision (07 API-Approvals), as JSON; null until a decision with changes.</summary>
    public string? DecisionPayloadJson { get; set; }

    /// <summary>The comment of the decision in <c>req.RequestNote</c> (BLK-F1-019 part 19h-3); null until then.</summary>
    public Guid? NoteId { get; set; }

    /// <summary>The summary for the card of the inbox, from the provider of the subject (<c>IApprovalSubjectProvider</c>): ids, enumerations, dates.</summary>
    public string SummaryJson { get; set; } = "";

    /// <summary>
    /// The instance of the flow of a subject of the port whose frozen route (<c>req.ApprovalRouteSnapshot</c>) opened the step; null in a step of 19h, of a
    /// <c>req.Request</c>, and while routes are not frozen (BLK-F2-004 part 4i-1, columns of expansion of 06 ENT-ApprovalStep).
    /// </summary>
    public Guid? FlowInstanceId { get; set; }

    /// <summary>The revision of that frozen route the step belongs to; null exactly when <see cref="FlowInstanceId"/> is.</summary>
    public int? RouteRevision { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
