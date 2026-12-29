using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchCorrection</c> (06 ENT-PunchCorrection, RN-160…167, RN-187, D14): a proposed change of a punch or of a workday, never a change of
/// the punch (P-1). Its content never changes (<c>ContentImmutable</c>, 06 §5.2): only its status columns move, and they are the projection of its
/// append-only <see cref="PunchCorrectionEvent"/>. Its reason lives in <see cref="PunchNote"/> (kind <c>CorrectionReason</c>), which the retention can
/// suppress; the chain keeps its commitment.
/// </summary>
internal sealed class PunchCorrection : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker whose record it corrects.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The workday it corrects.</summary>
    public DateOnly WorkdayDate { get; set; }

    /// <summary><c>AddPunch</c>, <c>ChangeTime</c>, <c>ChangeType</c>, <c>InvalidatePunch</c> or <c>ReassignWorkdayDate</c>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The punch it corrects; null only for <c>AddPunch</c>.</summary>
    public Guid? TargetPunchId { get; set; }

    /// <summary>The proposed type (<c>AddPunch</c>, <c>ChangeType</c>).</summary>
    public string? ProposedPunchType { get; set; }

    /// <summary>The proposed time (<c>AddPunch</c>, <c>ChangeTime</c>), never after the proposal.</summary>
    public DateTime? ProposedOccurredAtUtc { get; set; }

    /// <summary>The proposed workday (<c>ReassignWorkdayDate</c>), the day before or after.</summary>
    public DateOnly? ProposedWorkdayDate { get; set; }

    /// <summary>The reason of the catalogue.</summary>
    public string ReasonCode { get; set; } = string.Empty;

    /// <summary>The text of the reason, required (<see cref="PunchNote"/>, kind <c>CorrectionReason</c>).</summary>
    public Guid ReasonNoteId { get; set; }

    /// <summary><c>Employee</c>, <c>Manager</c>, <c>Hr</c> or <c>Objection</c> (RN-161).</summary>
    public string Origin { get; set; } = string.Empty;

    /// <summary>The authenticated person who proposed or requested it.</summary>
    public UserId ProposedByUserId { get; set; }

    /// <summary>When it was proposed, by the trusted clock of the server.</summary>
    public DateTime ProposedAtUtc { get; set; }

    /// <summary>The correction it counterproposes or corrects (RN-160: a correction can correct a correction).</summary>
    public Guid? ParentCorrectionId { get; set; }

    /// <summary>Its batch (RN-167, BLK-F2-012); null until then.</summary>
    public Guid? BatchId { get; set; }

    /// <summary>The objection to the weekly summary it resolves (RN-169, D29); only with the origin <c>Objection</c>.</summary>
    public Guid? ObjectionCaseId { get; set; }

    /// <summary>
    /// The operation of Attendance that asked for it through the port of the objection (<c>att.TimesheetObjectionCaseOperation</c>, ADR-IMP-014): a retry
    /// or a reconciliation with the same id finds this correction and never creates another (<c>UQ_PunchCorrection_ObjectionOperation</c>). Only with
    /// <see cref="ObjectionCaseId"/>, and always with the origin <c>Objection</c> (<c>CK_PunchCorrection_ObjectionOperation</c>); null otherwise.
    /// </summary>
    public Guid? ObjectionOperationId { get; set; }

    /// <summary>Whether it corrects a closed period (RN-166, BLK-F3-001); false until then.</summary>
    public bool IsExtemporaneous { get; set; }

    /// <summary>The SHA-256 of its canonical content: what the worker accepts (RN-161, 07 <c>contentSha256</c>).</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>Its status (RN-187), projected from its events.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>When its status last changed.</summary>
    public DateTime StatusChangedAtUtc { get; set; }

    /// <summary>Until when the worker may answer (RN-163); null until the time starts counting.</summary>
    public DateTime? ResponseDueAtUtc { get; set; }

    /// <summary>When it changed the value in force (<c>Accepted</c> or <c>EmployerResolved</c>, RN-162).</summary>
    public DateTime? AppliedAtUtc { get; set; }

    /// <summary>The punch of channel <c>Correction</c> an applied <c>AddPunch</c> created.</summary>
    public Guid? CreatedPunchId { get; set; }

    /// <summary>The concurrency of its transitions (06: "concurrencia de transiciones").</summary>
    public byte[] RowVersion { get; set; } = [];
}
