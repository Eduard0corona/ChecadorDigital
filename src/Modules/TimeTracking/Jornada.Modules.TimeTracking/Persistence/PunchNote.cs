using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Persistence;

/// <summary>
/// A row of <c>time.PunchNote</c> (06 ENT-PunchNote): free text of the module, apart from the facts it is about (05 §13.3), so the retention can suppress it
/// while the fact and its commitment stay. Suppressible (06 §5.1): the application only inserts it; only <c>jornada_retention_role</c> updates or deletes
/// it. Its <see cref="Commitment"/> is <c>HMAC-SHA256(Salt, UTF-8(Text))</c> (05 §5.3, ADR-004), and enters the chain through the fact (for a note of the
/// worker, <c>PunchAnnotationAdded</c>): while the text and the salt exist they prove it is the original; once both are suppressed it stays irreversible.
/// Part 6h-1 writes the note of the worker (<c>PunchAnnotation</c>, D30) and part 6h-2 the comment of the envelope (<c>PunchComment</c>, RF-MAR-001); the
/// other kinds come with their blocks.
/// </summary>
internal sealed class PunchNote : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The worker whose punch or correction it is about.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>
    /// 06: <c>PunchComment</c>, <c>PunchAnnotation</c>, <c>CorrectionReason</c>, <c>CorrectionResponse</c>, <c>ReviewComment</c> or
    /// <c>EmployerResolution</c>; and <c>ResolutionEvidence</c> until the attachments exist (<see cref="PunchNoteKinds.ResolutionEvidence"/>).
    /// </summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The punch or the correction it is about.</summary>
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

    /// <summary>
    /// When the retention suppresses it. Null until the end of the relation fixes it: a note of a punch follows the punch (R-LAB, 06 §8: the relation and
    /// one year after its end).
    /// </summary>
    public DateTime? RetainUntilUtc { get; set; }

    /// <summary>When the retention suppressed its text and its salt; null while they exist.</summary>
    public DateTime? SuppressedAtUtc { get; set; }
}

/// <summary>The kinds of <see cref="PunchNote"/> (06 ENT-PunchNote <c>Kind</c>).</summary>
internal static class PunchNoteKinds
{
    /// <summary>The comment of the envelope of a punch (07 <c>PunchEnvelope.comment</c>, RF-MAR-001), committed in its <c>Punch.CommentCommitment</c>.</summary>
    public const string PunchComment = "PunchComment";

    /// <summary>The note of the worker about a punch (D30), through <c>time.PunchAnnotation</c>.</summary>
    public const string PunchAnnotation = "PunchAnnotation";

    /// <summary>
    /// What the person who reviews a punch wrote when they changed its status (RN-180): the comment of a validation or the reason of a reopening, through
    /// <c>time.PunchStatusChange</c> (BLK-F1-018).
    /// </summary>
    public const string ReviewComment = "ReviewComment";

    /// <summary>The reason of a correction, in the words of the one who proposes or requests it (06 ENT-PunchCorrection <c>ReasonNoteId</c>, RN-160).</summary>
    public const string CorrectionReason = "CorrectionReason";

    /// <summary>What the worker or the approver wrote when they answered a correction: the comment of a rejection (RN-187), through <c>time.PunchCorrectionEvent</c>.</summary>
    public const string CorrectionResponse = "CorrectionResponse";

    /// <summary>The justification of HR when the employer resolves a correction the worker did not accept (RN-164), through <c>time.PunchCorrectionEvent</c>.</summary>
    public const string EmployerResolution = "EmployerResolution";

    /// <summary>
    /// The evidence of HR when the employer resolves a correction (RN-164), described in words, through <c>time.PunchCorrectionEvent.EvidenceNoteId</c>.
    /// <c>SUPUESTO:</c> temporary (decision <c>PA-019-2</c> of the owner): the attachments of BLK-F2-010 take its place; until then the evidence is a text
    /// with its commitment in the chain, as any other note.
    /// </summary>
    public const string ResolutionEvidence = "ResolutionEvidence";

    /// <summary>The six kinds of 06, in its order, and the evidence of a resolution (BLK-F1-019 part 19g).</summary>
    public static IReadOnlyList<string> All { get; } =
        [PunchComment, PunchAnnotation, CorrectionReason, CorrectionResponse, ReviewComment, EmployerResolution, ResolutionEvidence];

    /// <summary>The longest text a note keeps (06: nvc(1000); 07 §3: "≤ 1,000 caracteres").</summary>
    public const int TextMaxLength = 1000;

    /// <summary>The longest comment of an envelope (07 <c>PunchEnvelope.comment</c>: <c>maxLength: 280</c>; 02 RF-MAR-001: "≤ 280 caracteres").</summary>
    public const int CommentMaxLength = 280;
}
