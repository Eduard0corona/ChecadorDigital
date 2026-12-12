using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.MissingPunch</c> (06 ENT-MissingPunch, glossary <c>MissingPunch</c>; RN-025): a punch a workday lacks. Its identifier is deterministic,
/// so the recalculation finds the same row again (BLK-F1-017 part 17d). A projection with a status (06 §5.1).
/// </summary>
internal sealed class MissingPunchRecord : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    public EmployeeId EmployeeId { get; set; }

    public DateOnly WorkdayDate { get; set; }

    /// <summary>The type of the punch that is missing (<see cref="AttendanceVocabulary.MissingTypes"/>).</summary>
    public string MissingType { get; set; } = "";

    public DateTime DetectedAtUtc { get; set; }

    /// <summary><c>Open</c>, <c>ResolvedByPunch</c> or <c>ResolvedByCorrection</c>.</summary>
    public string Status { get; set; } = "";

    /// <summary>When it was escalated (<c>missing_punch_escalation_days</c>); null until then.</summary>
    public DateTime? EscalatedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
