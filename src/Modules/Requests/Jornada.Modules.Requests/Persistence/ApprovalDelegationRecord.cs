using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.ApprovalDelegation</c> (06 ENT-ApprovalDelegation; RN-202, A-3, RF-ADM-010): a manager gives the steps of some kinds to another person
/// between two dates. Mutable (06 §5.1, "Configuración y solicitudes"): its status and its early end change (part 4c), with <c>RowVersion</c> and the
/// block <c>[C]</c>. The pure delegation of the core is <c>Domain.Approvals.ApprovalDelegation</c> (part 4a); this row is how it is kept
/// (BLK-F2-004 part 4b).
/// </summary>
internal sealed class ApprovalDelegationRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>Who delegates: the manager whose steps go to <see cref="DelegateEmployeeId"/>.</summary>
    public EmployeeId DelegatorEmployeeId { get; set; }

    /// <summary>Who decides in their place; never <see cref="DelegatorEmployeeId"/> (06: <c>CK</c> distinto).</summary>
    public EmployeeId DelegateEmployeeId { get; set; }

    /// <summary>The first day, in the zone of the delegator, included.</summary>
    public DateOnly StartDate { get; set; }

    /// <summary>The last day, included (SUPUESTO of part 4a); never before <see cref="StartDate"/>.</summary>
    public DateOnly EndDate { get; set; }

    /// <summary>The kinds it covers, in the canonical form of <c>Domain.Approvals.SubjectKindsJson</c>: <c>["LateArrivalPermission","Vacation"]</c>.</summary>
    public string SubjectKindsJson { get; set; } = string.Empty;

    /// <summary>Whether the steps already pending of those kinds go to the delegate too (RN-202 "reasignar_pendientes").</summary>
    public bool ReassignPending { get; set; }

    /// <summary>Whether it is the default delegate of the manager, which RN-202 activates when their vacation is approved (BLK-F2-008).</summary>
    public bool IsDefault { get; set; }

    /// <summary><see cref="RequestsVocabulary.DelegationStatuses"/>.</summary>
    public string Status { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
