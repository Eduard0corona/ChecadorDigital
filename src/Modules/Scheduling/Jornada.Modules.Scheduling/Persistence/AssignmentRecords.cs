using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// A schedule assigned to a level of the organization for a period (06 ENT-ScheduleAssignment; RF-TUR-010, RN-040). Content-immutable (06 §5.1): only
/// its end (<c>ValidTo</c>) changes, with the stamps of who ended it; a change of schedule is a new assignment. Its period is half-open: it covers from
/// <c>ValidFrom</c> to the day before <c>ValidTo</c>, as the versions of a template.
/// </summary>
internal sealed class ScheduleAssignment : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary><c>Employee</c>, <c>PolicyGroup</c>, <c>Team</c>, <c>WorkSite</c>, <c>Employer</c> or <c>Tenant</c>.</summary>
    public string TargetType { get; set; } = "";

    /// <summary>The worker, group, team, work site or employer; null for <c>Tenant</c>.</summary>
    public Guid? TargetId { get; set; }

    /// <summary>The template; exactly one of it and <see cref="ShiftRotationId"/>.</summary>
    public Guid? WorkScheduleId { get; set; }

    /// <summary>The rotation (BLK-F2-003); none yet.</summary>
    public Guid? ShiftRotationId { get; set; }

    /// <summary>The crew of the rotation (BLK-F2-003); none yet.</summary>
    public string? CrewCode { get; set; }

    /// <summary>The agreement of weekly distribution (RF-TUR-002); none yet.</summary>
    public Guid? WorkWeekDistributionId { get; set; }

    /// <summary>The first day it covers.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day it no longer covers; null while it has no end.</summary>
    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
