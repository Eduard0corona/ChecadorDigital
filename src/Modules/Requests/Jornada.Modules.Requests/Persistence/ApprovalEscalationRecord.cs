using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.ApprovalEscalation</c> (06 ENT-ApprovalEscalation; RN-203, RF-NOT-006): one escalation of a pending step to its next destination,
/// once its time to decide ran out. Append-only (06 §5.1): the application inserts it and never updates nor deletes it (<c>DENY UPDATE, DELETE</c> and the
/// trigger of its class). The step keeps its own count (<c>ApprovalStep.EscalationLevel</c>) and its approver, who can still decide it (RN-203); nothing
/// here decides (D14). BLK-F2-004 part 4b creates the table; <c>EscalateRequestJob</c> writes it (part 4j).
/// </summary>
internal sealed class ApprovalEscalationRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The step that escalated, in the same tenant.</summary>
    public Guid ApprovalStepId { get; set; }

    /// <summary>Which escalation of the step it is, from 1; a step escalates each level once.</summary>
    public byte EscalationLevel { get; set; }

    /// <summary>
    /// The employee it went to, when the destination is known by their record (the manager of the manager). With <see cref="EscalatedToUserId"/> also
    /// null, it went to HR of the scope, a pool (SUPUESTO 28 of the note, <c>PA-F2-004-8</c>).
    /// </summary>
    public EmployeeId? EscalatedToEmployeeId { get; set; }

    /// <summary>The user it went to, when the destination is known by their user; null otherwise.</summary>
    public UserId? EscalatedToUserId { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: always null, since only the system escalates.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <see cref="RequestsVocabulary.SystemActor"/>.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: always null, since only the system escalates.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
