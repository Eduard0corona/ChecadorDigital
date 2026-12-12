using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchView</c> (06 ENT-PunchView, 05 §5.2): the status in force of a punch, one row per punch. A projection: rebuildable from
/// <c>time.Punch</c> and its events, so the application updates it (06 §5.1). The history of a worker and the review inbox (RF-VER-014) read it, never the
/// hot path of <c>time.Punch</c>.
/// </summary>
internal sealed class PunchView : ITenantOwned
{
    /// <summary>The punch (<c>time.Punch.Id</c>).</summary>
    public Guid PunchId { get; set; }

    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    /// <summary>The trusted time of the punch as it was recorded; it never changes, so it leads the clustered key.</summary>
    public DateTime OriginalOccurredAtUtc { get; set; }

    /// <summary>The time in force after the corrections (equal to the original until one applies).</summary>
    public DateTime EffectiveOccurredAtUtc { get; set; }

    /// <summary>The type in force after the corrections.</summary>
    public string EffectivePunchType { get; set; } = string.Empty;

    /// <summary>The workday the calculation assigned it to (RN-004); null until then.</summary>
    public DateOnly? WorkdayDate { get; set; }

    /// <summary><c>Valid</c>, <c>UnderReview</c> or <c>Invalidated</c> (RN-180).</summary>
    public string CurrentStatus { get; set; } = string.Empty;

    /// <summary>
    /// Why the status in force is what it is. For the initial status "en revisión", its category (07 <c>StatusReasonCategory</c>, <c>SUPUESTO:</c> of
    /// BLK-F1-006 part 6f); null for a valid one. A later change of status writes its reason (RN-180).
    /// </summary>
    public string? StatusReasonCode { get; set; }

    /// <summary>The risk score in force (RN-143).</summary>
    public short RiskScore { get; set; }

    /// <summary>The highest severity of its signals; null without signals.</summary>
    public string? MaxSeverity { get; set; }

    /// <summary>Whether a correction applied to it.</summary>
    public bool IsCorrected { get; set; }

    /// <summary>Whether the worker disputes it.</summary>
    public bool IsDisputed { get; set; }

    /// <summary>The correction open on it, if any.</summary>
    public Guid? OpenCorrectionId { get; set; }

    /// <summary>Whether it has a selfie as evidence.</summary>
    public bool HasEvidence { get; set; }

    /// <summary>The last change of the row.</summary>
    public DateTime UpdatedAtUtc { get; set; }

    /// <summary>Optimistic concurrency between the punch path and the later changes of status.</summary>
    public byte[] RowVersion { get; set; } = [];
}
