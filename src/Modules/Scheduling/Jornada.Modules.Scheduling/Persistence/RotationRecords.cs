using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// A cycle of shifts of the tenant (06 ENT-ShiftRotation, glossary <c>ShiftRotation</c>; RN-042, RF-TUR-003): N positions, each a shift of a version of a
/// template or rest, anchored on a date (<see cref="Domain.ShiftRotationCycle"/>). Content-immutable (06 §5.1, db/security): only its name and status
/// change, with the stamps of who changed them.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 9 of BLK-F2-003 (until <c>PA-F2-003-4</c>): a rotation never changes its positions, its anchor or its length in the same row, because
/// that would rewrite past days and the workdays already computed from them. A change of cycle is a new rotation, assigned from a date. 06 gives it no
/// validity, so it has none.
/// </remarks>
internal sealed class ShiftRotation : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public string Name { get; set; } = "";

    /// <summary>N, the days of the cycle: the length of <see cref="PositionsJson"/> (<c>SUPUESTO</c> 1 and 2 of BLK-F2-003: from 2 to 366).</summary>
    public short CycleLengthDays { get; set; }

    /// <summary>The date of position 0 for an offset of 0 (RN-042).</summary>
    public DateOnly AnchorDate { get; set; }

    /// <summary>The positions, in the canonical form of <see cref="Domain.ShiftRotationJson"/>: an array with one entry per position, from position 0.</summary>
    public string PositionsJson { get; set; } = "";

    /// <summary><c>Active</c> or <c>Inactive</c>.</summary>
    public string Status { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    /// <summary>When its name or its status last changed.</summary>
    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A crew of a rotation (06 ENT-ShiftRotation, <c>sched.ShiftRotationCrew</c>): its code and the offset with which it follows the cycle (RN-042:
/// <c>pos(d) = ((d − Anchor) + Offset) mod N</c>). One per code and rotation; it hangs only from a rotation of its own tenant.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> 4 and 9 of BLK-F2-003: the offset goes from 0 to N − 1 and never changes; a <c>PUT</c> of the rotation only adds crews (part 3e). The
/// schema keeps the part of the range that does not depend on the rotation (0 to 365); that it is less than the N of its rotation is checked by part 3e.
/// </remarks>
internal sealed class ShiftRotationCrew : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid ShiftRotationId { get; set; }

    /// <summary>The code of the crew (<c>A</c>, <c>B</c>…), the one an assignment names in <c>CrewCode</c>.</summary>
    public string CrewCode { get; set; } = "";

    /// <summary>The days the crew is ahead of the anchor, from 0 to N − 1.</summary>
    public short OffsetDays { get; set; }
}
