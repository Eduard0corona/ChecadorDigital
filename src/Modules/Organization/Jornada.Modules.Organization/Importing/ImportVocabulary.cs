namespace Jornada.Modules.Organization.Importing;

/// <summary>
/// The words of the imports (06 ENT-ImportJob; 07 §1.7, §1.11; D57, BLK-F1-009 part 9f-2a): the values of the columns, the limits of an upload and the
/// codes of its problems.
/// </summary>
internal static class ImportVocabulary
{
    /// <summary>
    /// The version of the writer that marks the registrations of an import with <c>SourceImportJobId</c> (06 ENT-ImportJob, Procedencia de los
    /// efectos; P-09, opción A): the admission fixes it in <c>ImportJob.ProvenanceVersion</c>.
    /// </summary>
    public const byte ProvenanceVersion = 1;

    /// <summary>The kinds of import of 06 (<c>Kind</c>).</summary>
    public static readonly string[] Kinds = ["Employees", "VacationBalances", "ScheduleAssignments"];

    /// <summary>
    /// The kinds an upload accepts today. <c>SUPUESTO</c>: only the workers, the one with a reader (9f-1) and a confirmation in this block (9g); the balances
    /// of vacations and the assignments of schedules arrive with their blocks, so an upload of either is a 400 instead of a file nobody can validate.
    /// </summary>
    public static readonly string[] AcceptedKinds = ["Employees"];

    /// <summary>The states of a job (<c>Status</c>).</summary>
    public static readonly string[] Statuses = [Uploaded, Validating, Validated, Committing, Committed, Failed, Expired];

    /// <summary>The states that hold the file against a second upload (06: the filtered UQ; 07 §1.11: <c>ImportAlreadyExists</c>).</summary>
    public static readonly string[] Live = [Uploaded, Validating, Validated, Committing, Committed];

    /// <summary>The modes of a confirmation (<c>CommitMode</c>).</summary>
    public static readonly string[] CommitModes = ["ValidOnly", "AllOrNothing"];

    /// <summary>The states of a row (<c>ImportJobRow.Status</c>).</summary>
    public static readonly string[] RowStatuses = [ValidRow, ErrorRow, AppliedRow, IsolatedRow];

    /// <summary>The states of a reservation of an upload (<c>ImportUpload.Status</c>).</summary>
    public static readonly string[] UploadStatuses = [Streaming, Completed, Aborted];

    /// <summary>
    /// The life of a job that did not reach <c>Committing</c>, counted from its upload (<c>CreatedAtUtc</c>; 06 ENT-ImportJob, Transiciones: 24 h). One clock
    /// with two complementary sides: the admission of a confirmation (part 9g) requires <c>CreatedAtUtc &gt; now − ValidityTerm</c>, and the maintenance
    /// expires a job at <c>CreatedAtUtc &lt;= now − ValidityTerm</c> (<see cref="MaintainImportsCommand"/>). An initial normative constant, not an option
    /// (resolution of the owner 8093441960, condition 1): any change requires a versioned decision of the platform, shared by both sides and by every
    /// instance, and never rewrites an expiry already confirmed.
    /// </summary>
    public static readonly TimeSpan ValidityTerm = TimeSpan.FromHours(24);

    public const string Uploaded = nameof(Uploaded);
    public const string Validating = nameof(Validating);
    public const string Validated = nameof(Validated);
    public const string Committing = nameof(Committing);
    public const string Committed = nameof(Committed);
    public const string Failed = nameof(Failed);
    public const string Expired = nameof(Expired);

    /// <summary>A row of the file without errors (<c>ImportJobRow.Status</c>).</summary>
    public const string ValidRow = "Valid";

    /// <summary>A row of the file with errors (<c>ImportJobRow.Status</c>).</summary>
    public const string ErrorRow = "Error";

    /// <summary>A row applied by the confirmation, with its effects (<c>ImportJobRow.Status</c>; 06 ENT-ImportJob, Confirmación y reanudación).</summary>
    public const string AppliedRow = "Applied";

    /// <summary>A row isolated by a conflict of keys, without effects (<c>ImportJobRow.Status</c>; 06, Turno liberado y conflicto de claves).</summary>
    public const string IsolatedRow = "Isolated";

    public const string Streaming = nameof(Streaming);
    public const string Completed = nameof(Completed);
    public const string Aborted = nameof(Aborted);

    /// <summary>The largest CSV file (07 §1.1: 20 MB, 20,971,520 bytes), the same limit as the reader of 9f-1.</summary>
    public const long MaxFileBytes = ImportLimits.MaxBytes;

    /// <summary>The largest HTTP body of an upload, with its headers and every part of the multipart (07 §1.1: 25 MB, 26,214,400 bytes).</summary>
    public const long MaxBodyBytes = 25L * 1024 * 1024;

    /// <summary>
    /// The longest value of the field <c>kind</c>. <c>SUPUESTO</c>: the longest kind of 06 is 19 characters; anything much longer is not a kind, and the
    /// field is read into memory, so it is bounded.
    /// </summary>
    public const int MaxKindBytes = 64;

    /// <summary>The field of the multipart with the kind.</summary>
    public const string KindField = "kind";

    /// <summary>The field of the multipart with the file.</summary>
    public const string FileField = "file";

    /// <summary>409: the same file (same kind and SHA-256) already has a live or confirmed import in the tenant, or its receipt (07 §1.3).</summary>
    public const string AlreadyExistsCode = "ImportAlreadyExists";

    /// <summary>The extension of <see cref="AlreadyExistsCode"/> with the import, only when the caller may read it (07 §1.11).</summary>
    public const string ExistingImportReference = "existingImportId";
}
