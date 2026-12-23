using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.AttendanceEvent</c> (06 ENT-AttendanceEvent; 03 §10: "toda transición es un evento append-only con actor, hora confiable y motivo"): one
/// transition of a subject of <c>att</c>, today a case of objection taken or closed by HR (<c>PA-028-40</c>). Append-only (06 §5.1): the application inserts
/// it and never updates nor deletes it (<c>DENY UPDATE, DELETE</c> and the trigger of its class). BLK-F1-028 part 28f-1b-1 creates the table, and
/// <c>/assign</c> and <c>/resolve</c> write it since part 28f-1b-2 (<c>Timesheets.ObjectionCaseTransitions</c>).
/// </summary>
internal sealed class AttendanceEventRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>What it is about (<see cref="AttendanceVocabulary.AttendanceSubjectTypes"/>).</summary>
    public string SubjectType { get; set; } = string.Empty;

    /// <summary>The subject, in the same tenant: today the id of the case.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>The worker the subject is about.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>What happened (<see cref="AttendanceVocabulary.AttendanceEventTypes"/>).</summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>The status of the subject before (06: vc(24)?).</summary>
    public string? FromStatus { get; set; }

    /// <summary>The status of the subject after (06: vc(24)?).</summary>
    public string? ToStatus { get; set; }

    /// <summary>Its free text in <c>att.AttendanceNote</c>: the explanation of a case closed as <c>NoChangeNeeded</c>; null for every other event.</summary>
    public Guid? NoteId { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the person of HR who acted.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c> (<see cref="AttendanceVocabulary.AttendanceEventActorKinds"/>).</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: always null, HR acts in its own name.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
