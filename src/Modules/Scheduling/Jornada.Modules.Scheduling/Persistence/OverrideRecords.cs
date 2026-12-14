using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// A change of shift of a worker for one date (06 ENT-ShiftOverride; RN-040 step 1, RN-042: "las sobrescrituras por fecha prevalecen"): what the day
/// schedules instead of the assignment, or rest, and whether it designates a holiday to be worked (art. 75, RN-041 <c>DesignatedToWork</c>). One per
/// worker and day.
/// </summary>
/// <remarks>
/// <c>PREGUNTA ABIERTA</c> <c>PA-F2-003-5</c>: how an override is undone or replaced. 06 has no column for it and 07 only <c>GET/POST</c>, so the row is
/// exactly the one of 06 and a second override of the same day is refused by <c>UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate</c> (409 in part 3f).
/// </remarks>
internal sealed class ShiftOverride : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker (Organization; an id, no foreign key between schemas, 06 §1.2).</summary>
    public Guid EmployeeId { get; set; }

    /// <summary>The day it changes (RN-040 takes it before any assignment).</summary>
    public DateOnly WorkdayDate { get; set; }

    /// <summary>The segments and breaks of the day, or rest (06: "tramos y pausas del día o <c>Rest</c>"); its form is the one of part 3f.</summary>
    public string DefinitionJson { get; set; } = "";

    /// <summary>Whether it designates a holiday of the day to be worked (art. 75; RN-041 <c>DesignatedToWork</c>).</summary>
    public bool IsHolidayWorkDesignation { get; set; }

    /// <summary>Why the shift changed (06 <c>nvc(200)</c>), if given. <c>SUPUESTO</c> 35 of BLK-F2-003: personal for the audit log (<c>PA-F2-003-13</c>).</summary>
    public string? Reason { get; set; }

    /// <summary>Who authorized the change, when someone other than its author did.</summary>
    public UserId? ApprovedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
