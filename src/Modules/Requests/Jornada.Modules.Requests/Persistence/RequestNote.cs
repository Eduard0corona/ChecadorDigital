using Jornada.SharedKernel;

namespace Jornada.Modules.Requests.Persistence;

/// <summary>
/// A row of <c>req.RequestNote</c> (06 ENT-RequestNote, "como <c>time.PunchNote</c>"; 06 S-05): free text of the module, apart from the decision it is
/// about (05 §13.3), so the retention can suppress it while the decision and its commitment stay. Suppressible (06 §5.1): the application only inserts it;
/// only <c>jornada_retention_role</c> updates or deletes it. Its <see cref="Commitment"/> is <c>HMAC-SHA256(Salt, UTF-8(Text))</c> (05 §5.3, ADR-004).
/// BLK-F1-019 part 19h-3 writes the comment of a decision about a step (<see cref="RequestsVocabulary.DecisionComment"/>).
/// </summary>
internal sealed class RequestNote : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker the subject of the step is about.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary><see cref="RequestsVocabulary.NoteKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The step it is about.</summary>
    public Guid SubjectId { get; set; }

    /// <summary>The text, exactly as written (06: nvc(1000)); null once the retention suppressed it.</summary>
    public string? Text { get; set; }

    /// <summary>The random salt of the commitment (32 bytes); null once suppressed, with the text.</summary>
    public byte[]? Salt { get; set; }

    /// <summary><c>HMAC-SHA256(Salt, UTF-8(Text))</c>; kept after the suppression.</summary>
    public byte[] Commitment { get; set; } = [];

    /// <summary>The authenticated person who wrote it.</summary>
    public UserId AuthorUserId { get; set; }

    /// <summary>When it was saved, by the trusted clock of the server.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>When the retention suppresses it; null until the end of the relation fixes it (R-LAB, as the subject it is about).</summary>
    public DateTime? RetainUntilUtc { get; set; }

    /// <summary>When the retention suppressed its text and its salt; null while they exist.</summary>
    public DateTime? SuppressedAtUtc { get; set; }
}
