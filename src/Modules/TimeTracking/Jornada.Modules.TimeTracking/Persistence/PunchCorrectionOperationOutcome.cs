using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchCorrectionOperationOutcome</c> (06 ENT-PunchCorrectionOperationOutcome; ADR-IMP-014 step 6.2): the final outcome of one operation
/// of the port of the objection, one id, one outcome. The port inserts it in the transaction in which it decides: with the correction it created
/// (<c>Created</c>) or with the code of the rule of RN-160…RN-166 that refused it (<c>Rejected</c>). A later call with the same operation compares
/// <see cref="RequestSha256"/> and returns this outcome without evaluating the rules again. A transient error is not saved, and neither is the same id with
/// another content. Append-only (06 §5.1). No personal data nor free text: ids, a code of the catalogue and the instants.
/// </summary>
internal sealed class PunchCorrectionOperationOutcome : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker of the correction asked for.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The operation of Attendance (the <c>Id</c> of <c>att.TimesheetObjectionCaseOperation</c>); one outcome per operation and tenant.</summary>
    public Guid ObjectionOperationId { get; set; }

    /// <summary>
    /// The SHA-256 of the canonical JCS form of the content the port received (versioned and defined in part 28f-2b, with no free text). An internal value
    /// of the idempotency: the access of the titular does not deliver it.
    /// </summary>
    public byte[] RequestSha256 { get; set; } = [];

    /// <summary><c>Created</c> or <c>Rejected</c> (<see cref="Corrections.CorrectionVocabulary.OperationOutcomes"/>).</summary>
    public string Outcome { get; set; } = string.Empty;

    /// <summary>
    /// The correction created; only with <c>Created</c>. Of the same tenant and worker and carrying this very operation
    /// (<c>FK_PunchCorrectionOperationOutcome_Correction</c>, composite, written by the migration).
    /// </summary>
    public Guid? CorrectionId { get; set; }

    /// <summary>The code of 07 §1.3 that refused the operation; only with <c>Rejected</c>. No check of the catalogue.</summary>
    public string? RejectionCode { get; set; }

    /// <summary>When the port decided, by the trusted clock of the server.</summary>
    public DateTime DecidedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the authenticated person whose call the port decided; null when the system did (a reconciliation).</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c> or <c>System</c>.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the person the actor acted for, under a delegation; null otherwise.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
