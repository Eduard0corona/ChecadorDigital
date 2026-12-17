using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Modules.Scheduling.Persistence;

/// <summary>
/// A documented agreement of weekly distribution of an employer (06 ENT-WorkWeekDistribution; RF-TUR-002, RN-080 <c>DailyLegalLimitExceededByAgreement</c>,
/// ZG-06): the minutes of each day of the week that it agrees on, for a period. Mutable (07 <c>PUT /work-week-distributions</c> with <c>If-Match</c>).
/// Its period is half-open, as the assignments of schedule.
/// </summary>
internal sealed class WorkWeekDistribution : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The employer of the agreement (Organization; an id, no foreign key between schemas, 06 §1.2).</summary>
    public Guid EmployerId { get; set; }

    public string Name { get; set; } = "";

    /// <summary>The minutes of each day of the week (06); its form is the one of part 3h.</summary>
    public string DailyMinutesJson { get; set; } = "";

    /// <summary>
    /// The signed document of the agreement in <c>compl.Attachment</c>, if any. <c>SUPUESTO</c> 34 of BLK-F2-003 (<c>PA-F2-003-7</c>, as <c>PA-019-2</c>): that table
    /// arrives with BLK-F2-010, and it lives in another schema, so the column has no foreign key (06 §1.2); part 3h decides what a distribution without it
    /// is worth.
    /// </summary>
    public Guid? DocumentAttachmentId { get; set; }

    /// <summary>Who acknowledged the legal risk of the art. 61 (NRM-021, ZG-06), if someone did.</summary>
    public UserId? LegalRiskAcknowledgedByUserId { get; set; }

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
