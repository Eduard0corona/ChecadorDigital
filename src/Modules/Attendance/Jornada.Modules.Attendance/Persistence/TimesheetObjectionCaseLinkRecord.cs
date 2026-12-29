using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.TimesheetObjectionCaseLink</c> (06 ENT-TimesheetObjectionCaseLink; ADR-IMP-014 point 7; <c>PA-028-4</c>, <c>PA-028-41</c>): an explicit
/// link of a case with an earlier case of the same week (<c>PriorCase</c>), with a correction as its origin or as a reference (<c>Correction</c>), or a
/// review for HR of an ambiguous reference (<c>ReferenceReview</c>). It relates the cases of a week without editing a version or a case. Append-only (06
/// §5.1), with the block <c>[E]</c>; no free text. BLK-F1-028 part 28f-2a-2 creates the table; nothing writes it yet.
/// </summary>
internal sealed class TimesheetObjectionCaseLinkRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The case, of the same tenant and worker.</summary>
    public Guid CaseId { get; set; }

    /// <summary>The worker of the case (and of the earlier case and the correction).</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary><see cref="AttendanceVocabulary.LinkKinds"/>.</summary>
    public string LinkKind { get; set; } = string.Empty;

    /// <summary>The earlier case; only with <c>PriorCase</c>.</summary>
    public Guid? PriorCaseId { get; set; }

    /// <summary>The correction of TimeTracking; with <c>Correction</c> and <c>ReferenceReview</c>.</summary>
    public Guid? CorrectionId { get; set; }

    /// <summary><see cref="AttendanceVocabulary.LinkRoles"/>; only with <c>Correction</c>.</summary>
    public string? Role { get; set; }

    /// <summary>The effective workday validated (<c>Correction</c>) or the one of the <c>Origin</c> link (<c>ReferenceReview</c>).</summary>
    public DateOnly? WorkdayDate { get; set; }

    /// <summary>The operation that confirmed the correction; only with <c>Origin</c>, of the same case.</summary>
    public Guid? OperationId { get; set; }

    /// <summary>The earlier case where the correction has its <c>Origin</c>; with <c>Reference</c> and <c>ReferenceReview</c>.</summary>
    public Guid? SourceCaseId { get; set; }

    /// <summary><see cref="AttendanceVocabulary.LinkProvenances"/>; with <c>Reference</c> and <c>ReferenceReview</c>.</summary>
    public string? Provenance { get; set; }

    /// <summary><see cref="AttendanceVocabulary.LinkReviewReasons"/>; only with <c>ReferenceReview</c>.</summary>
    public string? ReviewReasonCode { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the authenticated person at whose call it was written; null when the system wrote it.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c> or <c>System</c>.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the person the actor acted for, under a delegation; null otherwise.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
