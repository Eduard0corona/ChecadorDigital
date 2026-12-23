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

    /// <summary>
    /// The occurrence of the missing punch (06 ENT-MissingPunch; RN-025, D59; BLK-F1-017 part 17d-3a): the key of its escalation notice, which the
    /// <see cref="Id"/> cannot be because a move of the row changes it. A new row and a row that opens again take a new one; a row that only moved to
    /// another punch keeps the one of the row it replaces (<c>Workdays/MissingPunches</c>). Null only on a row written before the column or by the code of
    /// the previous version while both run (expand, 06 §9.1); the backfill of the migrator sets those to <see cref="Id"/>
    /// (<c>MissingPunchOccurrenceBackfill</c>). The <c>NOT NULL</c> is a later contract.
    /// </summary>
    public Guid? OccurrenceId { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
