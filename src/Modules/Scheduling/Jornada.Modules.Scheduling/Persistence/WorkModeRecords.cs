using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// The base work mode of a worker for a period (06 ENT-WorkModeAssignment; RF-MOD-001, RN-140). Content-immutable (06 §5.1): only its end
/// (<c>ValidTo</c>) changes, when the next assignment of the worker starts, with the stamps of who assigned it; a change of mode is a new assignment.
/// Its period is half-open, as the assignments of schedule: it covers from <c>ValidFrom</c> to the day before <c>ValidTo</c>.
/// </summary>
internal sealed class WorkModeAssignment : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker.</summary>
    public Guid EmployeeId { get; set; }

    /// <summary><c>OnSite</c>, <c>Remote</c>, <c>Hybrid</c> or <c>Field</c>.</summary>
    public string WorkMode { get; set; } = "";

    /// <summary>The hybrid calendar of a <c>Hybrid</c> mode; null for the others.</summary>
    public Guid? HybridPatternId { get; set; }

    /// <summary>The reference of the written agreement of remote work (art. 330-B), if any.</summary>
    public string? TeleworkAgreementRef { get; set; }

    /// <summary>The first day it covers.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day it no longer covers (the first day of the next assignment); null for the last one.</summary>
    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A hybrid calendar of a worker or of a team for a period (06 ENT-HybridPattern; RF-MOD-002): which days of the week, or of a cycle of two weeks, are
/// remote. Mutable (07 <c>PUT /hybrid-patterns/{id}</c> with <c>If-Match</c>); every change goes to the audit log. Its period is half-open.
/// </summary>
internal sealed class HybridPattern : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary><c>Employee</c> or <c>Team</c>.</summary>
    public string OwnerType { get; set; } = "";

    /// <summary>The worker or the team.</summary>
    public Guid OwnerId { get; set; }

    /// <summary>The pattern (<see cref="Domain.WeekPatternJson"/>), as it is stored.</summary>
    public string WeekPatternJson { get; set; } = "";

    /// <summary>The first day it covers; it fixes week A of a cycle.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>The first day it no longer covers; null while it has no end.</summary>
    public DateOnly? ValidTo { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
