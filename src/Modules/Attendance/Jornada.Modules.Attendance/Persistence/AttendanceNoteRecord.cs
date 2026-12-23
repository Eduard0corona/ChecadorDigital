using Jornada.SharedKernel;

namespace Jornada.Modules.Attendance.Persistence;

/// <summary>
/// A row of <c>att.AttendanceNote</c> (06 ENT-AttendanceNote, "como <c>time.PunchNote</c>"; 06 S-05): the free text of the module, apart from the event it
/// is about (05 §13.3), so the retention can suppress it while the event and its commitment stay (<c>PA-028-15</c>: "se preserva la transición aunque
/// proceda suprimir el texto"). Suppressible (06 §5.1): the application only inserts it; only <c>jornada_retention_role</c> updates or deletes it. Its
/// <see cref="Commitment"/> is <c>HMAC-SHA256(Salt, UTF-8(Text))</c> (05 §5.3, ADR-004). BLK-F1-028 part 28f-1b-1 creates the table; part 28f-1b-2 writes
/// the explanation of a case of objection closed as <c>NoChangeNeeded</c> (<see cref="AttendanceVocabulary.CaseResolutionNote"/>).
/// </summary>
internal sealed class AttendanceNoteRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker the subject is about.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary><see cref="AttendanceVocabulary.AttendanceNoteKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The subject it is about: today the case of objection.</summary>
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

    /// <summary>When the retention suppresses it; null until the end of the relation fixes it (R-LAB, as the record it is about).</summary>
    public DateTime? RetainUntilUtc { get; set; }

    /// <summary>When the retention suppressed its text and its salt; null while they exist.</summary>
    public DateTime? SuppressedAtUtc { get; set; }
}
