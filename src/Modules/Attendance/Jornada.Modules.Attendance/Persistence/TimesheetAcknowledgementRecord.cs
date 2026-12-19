using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.TimesheetAcknowledgement</c> (06 ENT-TimesheetAcknowledgement, glossary; RN-188): the one answer to a version of the summary, which
/// enters the chain of the worker as <c>TimesheetAcknowledged</c> (<c>body.response</c>). Append-only (06 §5.1): the application inserts it and never
/// updates nor deletes it (<c>DENY UPDATE, DELETE</c> and the trigger of its class). BLK-F1-028 part 28b creates the table; nothing writes it until parts
/// 28d-2 (the <c>NoResponse</c>) and 28e (the answers of the worker).
/// </summary>
internal sealed class TimesheetAcknowledgementRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The version answered, in the same tenant.</summary>
    public Guid TimesheetId { get; set; }

    /// <summary>The worker of the summary.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The answer (<see cref="AttendanceVocabulary.TimesheetResponses"/>).</summary>
    public string Response { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the version answered (32): the one the worker saw.</summary>
    public byte[] ContentSha256 { get; set; } = [];

    /// <summary>The dates objected, as JSON; only for an objection.</summary>
    public string? ObjectedDatesJson { get; set; }

    /// <summary>Its comment in a suppressible note (06 §1.3: free text only in a <c>*Note</c>); null without one.</summary>
    public Guid? NoteId { get; set; }

    /// <summary>The device the worker answered from, when the channel has one; null on the web and for the system.</summary>
    public Guid? DeviceId { get; set; }

    /// <summary>The commitment of the address of the worker (05 §5.3); null when unknown and for the system.</summary>
    public byte[]? IpCommitment { get; set; }

    /// <summary>The <c>seq</c> of its entry <c>TimesheetAcknowledged</c> in the chain of the worker.</summary>
    public long LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the user of the worker; null for the system.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c> (the worker) or <c>System</c> (only <c>NoResponse</c>, D14).</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: always null, nobody answers on behalf of the worker.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
