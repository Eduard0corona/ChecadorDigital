using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.ApprovalRoute</c> (06 ENT-ApprovalRoute; RN-200, RN-203, RN-204; RF-ADM-009): one version of the route of a kind of subject at a scope,
/// in force on <c>[ValidFrom, ValidTo)</c>. <c>ContentImmutable</c> as <c>org.PolicyValue</c> (06 §5.1): a change is a new version that closes the one
/// before it, and only <see cref="ValidTo"/>, <see cref="UpdatedAtUtc"/> and <see cref="UpdatedByUserId"/> ever change. The levels and the escalation are
/// the canonical texts of <c>Domain.Approvals.RouteJson</c> (BLK-F2-004 part 4h-1).
/// </summary>
internal sealed class ApprovalRouteRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary><see cref="RequestsVocabulary.RouteSubjectKinds"/>.</summary>
    public string SubjectKind { get; set; } = string.Empty;

    /// <summary><see cref="RequestsVocabulary.RouteScopeTypes"/>.</summary>
    public string ScopeType { get; set; } = string.Empty;

    /// <summary>The employer or the group of policies; null for the tenant.</summary>
    public Guid? ScopeId { get; set; }

    /// <summary>The levels (<c>RouteJson.WriteLevels</c>).</summary>
    public string LevelsJson { get; set; } = string.Empty;

    /// <summary>The escalation or the notice (<c>RouteJson.WriteEscalation</c>).</summary>
    public string EscalationJson { get; set; } = string.Empty;

    /// <summary>1, 2, … within its kind and scope.</summary>
    public int Version { get; set; }

    /// <summary>The first day it applies (inclusive), in the zone of the tenant.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day it no longer applies (exclusive), or null while it is the last one.</summary>
    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
