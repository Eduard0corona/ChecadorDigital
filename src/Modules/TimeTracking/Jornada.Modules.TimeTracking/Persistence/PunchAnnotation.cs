using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchAnnotation</c> (06 ENT-PunchAnnotation, D30): a note of the worker about one of their punches, which never modifies it. Append-only
/// (06 §5.1) and chained as <c>PunchAnnotationAdded</c> (06 §5.3) in the chain of the worker; its text lives in <see cref="PunchNote"/>, which the retention
/// can suppress, and only its commitment is here and in the chain.
/// </summary>
internal sealed class PunchAnnotation : ITenantOwned
{
    /// <summary>UUIDv7 of the server; also the <c>source</c> of its entry in the chain.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The punch it is about (a canonical one).</summary>
    public Guid PunchId { get; set; }

    /// <summary>The worker of the punch, who wrote it.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>Its text (<see cref="PunchNote"/> of kind <c>PunchAnnotation</c>).</summary>
    public Guid NoteId { get; set; }

    /// <summary>The commitment of its note (<see cref="PunchNote.Commitment"/>), the <c>noteCommitment</c> of its entry.</summary>
    public byte[] Commitment { get; set; } = [];

    /// <summary>The <c>seq</c> of its <c>PunchAnnotationAdded</c> entry in the chain of the worker.</summary>
    public long LedgerSeq { get; set; }

    /// <summary>The block <c>[E]</c> of 06 §1.4: when it was saved, by the trusted clock of the server.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The block <c>[E]</c>: the authenticated person who wrote it.</summary>
    public UserId? ActorUserId { get; set; }

    /// <summary>The block <c>[E]</c>: <c>User</c>, <c>System</c>, <c>Kiosk</c> or <c>Support</c>.</summary>
    public string ActorKind { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c>: the person the actor acted for, under a delegation; null otherwise.</summary>
    public UserId? OnBehalfOfUserId { get; set; }
}
