using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.ManagerAssignment</c> (06 ENT-ManagerAssignment, O-5, D38): <see cref="ManagerEmployeeId"/> is the direct manager of
/// <see cref="EmployeeId"/> in <c>[ValidFrom, ValidTo)</c>. A worker has one direct manager at a time, with history: two rows of a worker never
/// overlap (06 §1.4: the command checks it under the lock of the worker) and at most one is open. The authority of approval comes from here, never
/// from a team (D38).
/// </summary>
internal sealed class ManagerAssignment : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public Guid EmployeeId { get; set; }

    public Guid ManagerEmployeeId { get; set; }

    /// <summary>The first day (inclusive).</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day after it (exclusive), or null while it lasts.</summary>
    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.ManagerClosure</c> (06 ENT-ManagerAssignment, 05 §4.6): <see cref="AncestorEmployeeId"/> is <see cref="Depth"/> levels above
/// <see cref="DescendantEmployeeId"/> in the chain of direct managers (1 is the direct manager). Only the open assignments make it: the history is
/// read from <see cref="ManagerAssignment"/>. Nobody is their own ancestor here (a manager reaches their reports, not themselves).
/// </summary>
internal sealed class ManagerClosure : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid AncestorEmployeeId { get; set; }

    public Guid DescendantEmployeeId { get; set; }

    public short Depth { get; set; }
}
