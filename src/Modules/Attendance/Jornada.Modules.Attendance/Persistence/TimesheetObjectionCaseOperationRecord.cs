using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.TimesheetObjectionCaseOperation</c> (06 ENT-TimesheetObjectionCaseOperation; ADR-IMP-014 step 6): a correction of a case of objection
/// asked through the port of <c>TimeTracking.Contracts</c>. Attendance saves it <c>Pending</c> before it calls the port, and settles it as
/// <c>Confirmed</c> (with its correction) or <c>Rejected</c> (with the code of the port), or leaves it <c>Uncertain</c> for a reconciliation by its
/// <see cref="Id"/>. Content-immutable (06 §5.1): only its outcome and the columns of the update change. No free text of its own: the reason is a note of
/// <c>att.AttendanceNote</c> (<see cref="ReasonNoteId"/>). BLK-F1-028 part 28f-2a-2 creates the table; nothing writes it yet.
/// </summary>
internal sealed class TimesheetObjectionCaseOperationRecord : ITenantOwned
{
    /// <summary>The idempotent <c>OperationId</c> the port receives; UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The case, of the same tenant and worker (<c>FK_TimesheetObjectionCaseOperation_Case</c>).</summary>
    public Guid CaseId { get; set; }

    /// <summary>The worker of the case.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The SHA-256 of the <c>Idempotency-Key</c> of the request; one operation per case and key.</summary>
    public byte[] IdempotencyKeySha256 { get; set; } = [];

    /// <summary>The SHA-256 of the canonical body: the same key with another body is <c>422 IdempotencyKeyReused</c>.</summary>
    public byte[] RequestSha256 { get; set; } = [];

    /// <summary>The proposal without free text (type, punch, values and <c>reasonCode</c>), to reconcile with the same content.</summary>
    public string RequestJson { get; set; } = string.Empty;

    /// <summary>The text of the reason, a note <see cref="AttendanceVocabulary.OperationReasonNote"/> of <c>att.AttendanceNote</c>.</summary>
    public Guid ReasonNoteId { get; set; }

    /// <summary>The effective workday the server resolved (RN-005), among the dates objected of the case.</summary>
    public DateOnly WorkdayDate { get; set; }

    /// <summary><see cref="AttendanceVocabulary.OperationStatuses"/>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The correction of TimeTracking; only with <c>Confirmed</c>.</summary>
    public Guid? CorrectionId { get; set; }

    /// <summary>The code of the error of the port; required with <c>Rejected</c>.</summary>
    public string? OutcomeCode { get; set; }

    /// <summary>When the operation was settled.</summary>
    public DateTime? CompletedAtUtc { get; set; }

    /// <summary>
    /// When the propagation of its correction to the later open cases of the week ended (<c>PA-028-41</c>); only with <c>Confirmed</c>, written once (the
    /// trigger of db/security, <c>setOnceColumns</c>).
    /// </summary>
    public DateTime? ReferencePropagatedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
