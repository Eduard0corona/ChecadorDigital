using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.ApprovalRouteSnapshot</c> (06 ENT-ApprovalRouteSnapshot; RN-200, RN-204, RN-205; resolutions of the owner on <c>PA-F2-004-2</c> and
/// <c>PA-F2-004-46</c>): the route frozen for one instance of the flow of a subject of the port that has no <c>req.Request</c> (ADR-020), with the version
/// of <c>req.ApprovalRoute</c> it came from. Append-only (06 §5.1): revision 0 when the instance opens, and one more row for each resolution again of RN-205;
/// a row is never updated nor deleted (<c>DENY UPDATE, DELETE</c> and the trigger of its class). Only ids, enumerations and the canonical text of the frozen
/// route (<c>Domain.Approvals.FrozenRouteJson</c>), never free text. BLK-F2-004 part 4i-1 writes revision 0 (<c>Opened</c>).
/// </summary>
internal sealed class ApprovalRouteSnapshotRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The module that owns the subject (<see cref="RequestsVocabulary.SubjectModules"/>).</summary>
    public string SubjectModule { get; set; } = string.Empty;

    /// <summary>The type of the subject (<see cref="RequestsVocabulary.SubjectTypes"/>).</summary>
    public string SubjectType { get; set; } = string.Empty;

    public Guid SubjectId { get; set; }

    /// <summary>The instance of the flow: one per opening of the subject with <c>OpenApprovalV1</c> (the "ronda" of ADR-020).</summary>
    public Guid FlowInstanceId { get; set; }

    /// <summary>The kind of the route (<see cref="RequestsVocabulary.RouteSubjectKinds"/>).</summary>
    public string SubjectKind { get; set; } = string.Empty;

    /// <summary>The version of <c>req.ApprovalRoute</c> it was frozen from; null only in an instance whose revision 0 is <c>Backfilled</c>.</summary>
    public Guid? ApprovalRouteId { get; set; }

    /// <summary>The number of that version; null exactly when <see cref="ApprovalRouteId"/> is.</summary>
    public int? RouteVersion { get; set; }

    /// <summary>0 when the instance opens; +1 for each resolution again (RN-205).</summary>
    public int Revision { get; set; }

    /// <summary><see cref="RequestsVocabulary.SnapshotCauses"/>.</summary>
    public string Cause { get; set; } = string.Empty;

    /// <summary>The <c>MessageId</c> of the <c>ManagerChangedV1</c> of a <c>ManagerChanged</c> revision; null for every other cause.</summary>
    public Guid? CauseMessageId { get; set; }

    /// <summary>The effective date of that change; null for every other cause.</summary>
    public DateOnly? CauseEffectiveDate { get; set; }

    /// <summary>The frozen route (<c>FrozenRouteJson.Write</c>).</summary>
    public string RouteJson { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: always null, since only the system freezes a route.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <see cref="RequestsVocabulary.SystemActor"/>.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: always null, since only the system freezes a route.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
