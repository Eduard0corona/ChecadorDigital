using Jornada.SharedKernel;

namespace Jornada.Modules.Organization.Persistence;

/// <summary>
/// A row of <c>org.ImportJob</c> (06 ENT-ImportJob, RF-ADM-007; D57, BLK-F1-009 part 9f-2a): one CSV file uploaded through the API, its state, its counts
/// and the control of its validation and its confirmation. The file itself is a blob of the private container <c>imports</c> (<see cref="BlobPath"/>); its
/// rows are <see cref="ImportJobRow"/>. Part 9f-2a creates it in <c>Uploaded</c>; the validation (9f-2b) and the confirmation (9g) write the rest.
/// </summary>
internal sealed class ImportJob : ITenantOwned, IAudited
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>A value of <see cref="Importing.ImportVocabulary.Kinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the bytes of the file, computed while it was written (07 §1.11): the validation and the confirmation work on this version.</summary>
    public byte[] FileSha256 { get; set; } = [];

    /// <summary>The blob of the file: <c>{tenantId}/{uuid}</c>, the only reference to it once the reservation closed.</summary>
    public string BlobPath { get; set; } = string.Empty;

    /// <summary>A value of <see cref="Importing.ImportVocabulary.Statuses"/>.</summary>
    public string Status { get; set; } = string.Empty;

    public int TotalRows { get; set; }

    public int ValidRows { get; set; }

    public int ErrorRows { get; set; }

    public int AppliedRows { get; set; }

    /// <summary><c>ValidOnly</c> or <c>AllOrNothing</c>, fixed by the admission of the commit (9g).</summary>
    public string? CommitMode { get; set; }

    public Guid? CommitRequestedByUserId { get; set; }

    public DateTime? CommitRequestedAtUtc { get; set; }

    /// <summary>The position of the admission of the commit in the tenant (06: from <c>org.ImportAdmissionCounter</c>; 9g).</summary>
    public long? AdmissionSequence { get; set; }

    /// <summary>
    /// The coverage of provenance of the job (06 ENT-ImportJob, Procedencia de los efectos, condición 6): the version of the writer that marks its
    /// registrations, set by the compare-and-set of the admission and never changed (db/security/090_import_provenance.sql); <c>null</c> before the
    /// admission, and an uncertain coverage for a job that reached <c>Committing</c> without it.
    /// </summary>
    public byte? ProvenanceVersion { get; set; }

    public Guid? CommitResumedByUserId { get; set; }

    public string? HaltReason { get; set; }

    /// <summary>
    /// Why the job ended in <c>Failed</c>: a code of <see cref="Importing.ImportFailureCodes"/>, fixed by the compare-and-set of the transition (resolution of
    /// the owner 8073872451; part 9f-2b-2). Null for any other status and for the legacy failures of 9f-2b-1. Never <see cref="HaltReason"/>.
    /// </summary>
    public string? FailureCode { get; set; }

    public DateTime? HaltedAtUtc { get; set; }

    public DateTime? LastProgressAtUtc { get; set; }

    /// <summary>The attempt of the worker that holds the turn of the job (9f-2b, 9g).</summary>
    public Guid? AttemptId { get; set; }

    /// <summary>Since when it waits for its turn: the upload, the accepted commit or the last resumption.</summary>
    public DateTime QueuedAtUtc { get; set; }

    public short RetakeCount { get; set; }

    /// <summary>When the deletion of the file was verified (06 ENT-ImportJob, cleanup step 3).</summary>
    public DateTime? FileDeletedAtUtc { get; set; }

    public int FileCleanupAttempts { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>org.ImportJobRow</c> (06 ENT-ImportJob): what the validation made of one row of the file, by its number as in the spreadsheet. Its
/// normalized values and its errors are personal data (DP, SUP); they live here and never in the file nor in a log. Written from part 9f-2b.
/// </summary>
internal sealed class ImportJobRow : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public Guid ImportJobId { get; set; }

    public int RowNumber { get; set; }

    /// <summary>A value of <see cref="Importing.ImportVocabulary.RowStatuses"/>.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The SHA-256 of the stable key of the row in the tenant and the kind (06: <c>import-key/v1</c>), or null when the row does not name one.</summary>
    public byte[]? BusinessKeySha256 { get; set; }

    public string? ErrorsJson { get; set; }

    public string? NormalizedJson { get; set; }
}

/// <summary>
/// A row of <c>org.ImportUpload</c> (06 ENT-ImportJob "Reserva de subida"): the reservation of one upload, inserted before the first byte reaches Blob
/// under the lock of the tenant that counts the limits of the policy <c>imports</c> (07 §1.7), renewed while the file is read, and closed as
/// <c>Completed</c> with its job or <c>Aborted</c>. Until the deletion of an aborted blob is verified, it is the only reference to it.
/// </summary>
internal sealed class ImportUpload : ITenantOwned
{
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The person who uploads (the actor of the request).</summary>
    public Guid UserId { get; set; }

    public string BlobPath { get; set; } = string.Empty;

    public DateTime StartedAtUtc { get; set; }

    public DateTime LeaseUntilUtc { get; set; }

    /// <summary>A value of <see cref="Importing.ImportVocabulary.UploadStatuses"/>.</summary>
    public string Status { get; set; } = string.Empty;

    public Guid? ImportJobId { get; set; }

    public DateTime? FileDeletedAtUtc { get; set; }

    public int FileCleanupAttempts { get; set; }
}

/// <summary>
/// A row of <c>org.ImportReceipt</c> (06 ENT-ImportJob "Recibo de aplicación"): written by the confirmation when the job reaches <c>Committed</c> (9g),
/// without personal data; it keeps refusing the same file once the job is purged (409 <c>ImportAlreadyExists</c> without data of the job).
/// </summary>
internal sealed class ImportReceipt : ITenantOwned
{
    public Guid ImportJobId { get; set; }

    public TenantId TenantId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public byte[] FileSha256 { get; set; } = [];

    public string CommitMode { get; set; } = string.Empty;

    public int AppliedRows { get; set; }

    public DateTime CommittedAtUtc { get; set; }
}

/// <summary>
/// The row of <c>org.ImportAdmissionCounter</c> of a tenant (06 ENT-ImportJob "Contador de admisión"): the last <c>AdmissionSequence</c> it gave. Only the
/// admission of a commit reads and increments it (9g); no purge of the imports deletes it.
/// </summary>
internal sealed class ImportAdmissionCounter : ITenantOwned
{
    public TenantId TenantId { get; set; }

    public long LastAdmissionSequence { get; set; }
}
