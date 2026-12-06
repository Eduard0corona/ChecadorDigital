using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.RecalcQueue</c> (06 ENT-RecalcQueue, 05 §11.2): a date of a worker whose workdays have to be calculated again. One row per worker and
/// date, so the changes that arrive before it is processed coalesce into one calculation; the recalculation (BLK-F1-017 part 17c) takes batches by tenant
/// and deletes each row once processed.
/// </summary>
internal sealed class RecalcQueueEntry : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    public DateOnly WorkdayDate { get; set; }

    /// <summary>Why it was enqueued (the reason of the last change; <c>LastRecalcReason</c> of the workday).</summary>
    public string Reason { get; set; } = "";

    public DateTime EnqueuedAtUtc { get; set; }

    /// <summary>Until when a batch holds it; null when nobody does.</summary>
    public DateTime? LockedUntilUtc { get; set; }

    /// <summary>How many times it was taken without finishing.</summary>
    public short Attempts { get; set; }
}
