using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Persistence;

/// <summary>
/// A row of <c>compl.ArcoRequest</c> (06 ENT-ArcoRequest; D56, PRV-018…021): an ARCO request about the data of an employer, as its events leave it
/// (<see cref="Domain.Arco.ArcoRequest"/>). Content-immutable (06 §5.1): what arrived, who received it, its folio, its receipt and its day to forward never
/// change; its status, its acts, its terms in force, its answer, its closing, its note and the <c>Updated…</c> columns of the block <c>[C]</c> do. Its life
/// is <see cref="ArcoRequestEventRecord"/>, its authorized resolution <see cref="ArcoResolutionRecord"/> and its execution <see cref="ArcoCommandRun"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>SUPUESTO</c> (BLK-F1-033 part 33b-2): 06 §5.1 puts the requests among the mutable tables; content-immutable is stricter and still allows every change
/// the acts of <see cref="Domain.Arco.ArcoRequests"/> make. The requests about the own purposes of Jornada are not here (owner's question 4, still open):
/// the controller is always the employer.
/// </para>
/// <para>
/// The reason of the extension and the note are free text that may carry personal data (06: <b>DP SUP</b>): they are never logged nor written to the audit
/// log, and they are suppressed by clearing them (06 §5.4, dissociation), which is why both are columns that change. Its retention is R-LAB.
/// </para>
/// </remarks>
internal sealed class ArcoRequestRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>
    /// The number of the request in its tenant, from 1, that its folio writes (<see cref="Domain.Arco.ArcoFolio.Format"/>). <c>SUPUESTO</c>: the writer
    /// (part 33e-1) takes the largest of the tenant plus one under an update lock in the transaction of the intake; the unique index is the safety net.
    /// </summary>
    public long FolioNumber { get; set; }

    /// <summary>06 <c>Folio</c>: <c>A-</c> and the number with at least four digits, unique in the tenant.</summary>
    public string Folio { get; set; } = string.Empty;

    /// <summary>06 <c>Kind</c>: the right exercised (<see cref="Domain.Arco.ArcoRight"/>).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Whose data it is about (<see cref="Domain.Arco.ArcoController"/>): only <c>Employer</c> for now.</summary>
    public string Controller { get; set; } = string.Empty;

    /// <summary>Who received it (<see cref="Domain.Arco.ArcoIntake"/>).</summary>
    public string Intake { get; set; } = string.Empty;

    /// <summary>06 <c>Channel</c> (<see cref="Domain.Arco.ArcoChannel"/>).</summary>
    public string Channel { get; set; } = string.Empty;

    /// <summary>06 <c>SubjectEmployeeId</c>: the worker it is about, when it is one; always from the portal.</summary>
    public EmployeeId? SubjectEmployeeId { get; set; }

    /// <summary>06 <c>RequesterIsSubject</c>: whether the person filed it (a representative only through HR or Jornada).</summary>
    public bool RequesterIsSubject { get; set; }

    /// <summary>06 <c>ReceivedAtUtc</c>: when it was received, by the trusted time (for a mail or a paper, the real receipt).</summary>
    public DateTime ReceivedAtUtc { get; set; }

    /// <summary>The date of receipt in the zone of the tenant, from which every term counts (<see cref="Domain.Arco.ArcoDeadlines.ReceivedOn"/>).</summary>
    public DateOnly ReceivedDate { get; set; }

    /// <summary>06 <c>Status</c> (<see cref="Domain.Arco.ArcoRequestStatus"/>).</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>The last day for Jornada to forward it to the employer (PRV-021); null when it does not need a forward.</summary>
    public DateOnly? ForwardDueDate { get; set; }

    /// <summary>When Jornada forwarded it (PRV-021); null while it has not or when it does not need it.</summary>
    public DateTime? ForwardedAtUtc { get; set; }

    /// <summary>The day the preventive alert of the term to answer in force starts (D56).</summary>
    public DateOnly PreventiveAlertDate { get; set; }

    /// <summary>06 <c>ResponseDueDate</c>: the last day to communicate the determination, extended once at most.</summary>
    public DateOnly ResponseDueDate { get; set; }

    /// <summary>06 <c>ExtendedAtUtc</c>: when the term to answer was extended ("una vez"); null while it has not.</summary>
    public DateTime? ExtendedAtUtc { get; set; }

    /// <summary>
    /// Why the term was extended (D56: "se registran y justifican"; 06 <c>ArcoRequestEvent.Comment</c>, <b>SUP</b>). Free text: never logged; null when
    /// there was no extension or once it was dissociated.
    /// </summary>
    public string? ExtensionReason { get; set; }

    /// <summary>When it was answered: the determination; null while it has not.</summary>
    public DateTime? AnsweredAtUtc { get; set; }

    /// <summary>06 <c>OutcomeCode</c> (<see cref="Domain.Arco.ArcoOutcome"/>); null unless it was answered.</summary>
    public string? OutcomeCode { get; set; }

    /// <summary>06 <c>EffectDueDate</c>: the last day to execute the determination; null until it is communicated.</summary>
    public DateOnly? EffectDueDate { get; set; }

    /// <summary>Why it was not admitted (<see cref="Domain.Arco.ArcoRejectionReason"/>); null unless it was rejected.</summary>
    public string? RejectionReasonCode { get; set; }

    /// <summary>When it was effected, rejected or withdrawn; null while it is open.</summary>
    public DateTime? ClosedAtUtc { get; set; }

    /// <summary>06 <c>RequestNoteText</c> (<b>DP SUP</b>): what the request says. Free text: never logged; null when there is none or once it was suppressed.</summary>
    public string? RequestNoteText { get; set; }

    /// <summary>06 <c>ResponseExportJobId</c>: the export that delivers the answer (part 33i); null while there is none.</summary>
    public Guid? ResponseExportJobId { get; set; }

    /// <summary>The block <c>[C]</c> of 06 §1.4.</summary>
    public DateTime CreatedAtUtc { get; set; }

    public UserId? CreatedByUserId { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public UserId? UpdatedByUserId { get; set; }

    /// <summary>The concurrency token of each act (06 §1.4).</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>
/// A row of <c>compl.ArcoRequestEvent</c> (06; append-only, 06 §5.1): one act of the life of a request (<see cref="Domain.Arco.ArcoRequestEvent"/>), with the
/// block <c>[E]</c> of 06 §1.4. Each act happens at most once in a request (the machine has no cycle and the forward is once).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-033 part 33b-2): without 06's <c>Comment</c> nvc(1000) <b>SUP</b>: free text that may carry personal data could never be
/// suppressed in an append-only table, so the one text an act carries, the reason of the extension, goes to <see cref="ArcoRequestRecord.ExtensionReason"/>.
/// </remarks>
internal sealed class ArcoRequestEventRecord : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The request (<see cref="ArcoRequestRecord.Id"/>), of the same tenant.</summary>
    public Guid ArcoRequestId { get; set; }

    /// <summary>What was done (<see cref="Domain.Arco.ArcoAct"/>).</summary>
    public string Act { get; set; } = string.Empty;

    /// <summary>06 <c>FromStatus</c>: the state before; null for the receipt.</summary>
    public string? FromStatus { get; set; }

    /// <summary>06 <c>ToStatus</c>: the state after (the same one for the forward).</summary>
    public string ToStatus { get; set; } = string.Empty;

    /// <summary>The part the one who acted played (<see cref="Domain.Arco.ArcoParts"/>, one flag).</summary>
    public string ActedAs { get; set; } = string.Empty;

    /// <summary>The block <c>[E]</c> of 06 §1.4: when, by the trusted time.</summary>
    public DateTime RecordedAtUtc { get; set; }

    public UserId? ActorUserId { get; set; }

    /// <summary><c>User</c> or <c>Support</c>: a person acts, never the system (D56).</summary>
    public string ActorKind { get; set; } = string.Empty;

    public UserId? OnBehalfOfUserId { get; set; }
}

/// <summary>
/// A row of <c>compl.ArcoResolution</c> (D56: "resolución autorizada"; 08 §4.10 "firmada"): the resolution the responsible authorized for a request, one
/// per request (07: "primera resolución gana"), with its canonical content and its SHA-256 over JCS (<see cref="Domain.Arco.ArcoResolutions"/>), which is
/// what the administrative tool demands before it executes anything. Append-only (06 §5.1).
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-033 part 33b-2; 06 has no entity for it, note §6): its content names the request, its folio, the right, the categories, the
/// measures, the grounds by their codes and the user who authorized it by their id, never a name or a free text.
/// </remarks>
internal sealed class ArcoResolutionRecord : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The request (<see cref="ArcoRequestRecord.Id"/>), of the same tenant; its only resolution.</summary>
    public Guid ArcoRequestId { get; set; }

    /// <summary>The version of the canonical form (<see cref="Domain.Arco.ArcoResolutions.CanonicalVersion"/>).</summary>
    public int CanonicalVersion { get; set; }

    /// <summary>The responsible who authorized it.</summary>
    public UserId DecidedByUserId { get; set; }

    /// <summary>When, by the trusted time: the determination.</summary>
    public DateTime DecidedAtUtc { get; set; }

    /// <summary>What it amounts to (<see cref="Domain.Arco.ArcoOutcome"/>), the one the request keeps.</summary>
    public string OutcomeCode { get; set; } = string.Empty;

    /// <summary>The canonical content (<see cref="Domain.Arco.ArcoResolutions.Canonical"/>), as a JSON object.</summary>
    public string CanonicalJson { get; set; } = "{}";

    /// <summary>The SHA-256 of its canonical UTF-8 bytes (JCS, <c>jornada-ledger/v1</c>).</summary>
    public byte[] ResolutionSha256 { get; set; } = [];
}

/// <summary>
/// A row of <c>compl.ArcoCommandRun</c> (08 §4.10: "<c>jornada-admin arco …</c>", part 33h): one run of the administrative tool over a request, written
/// once when it ends: one measure of its authorized resolution on one data category, or its simulation (<c>IsDryRun</c>). Append-only (06 §5.1). It refers
/// to the resolution by its SHA-256, so it executes exactly what was authorized.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (BLK-F1-033 part 33b-2; 06 has no entity for it, note §6): a run that fails leaves no row (the tool writes it in the transaction of its
/// effect), each measure on each category is executed once while the simulations repeat, and the result is only counted and hashed: no personal data.
/// </remarks>
internal sealed class ArcoCommandRun : ITenantOwned
{
    /// <summary>UUIDv7 of the server.</summary>
    public Guid Id { get; set; }

    public TenantId TenantId { get; set; }

    /// <summary>The request (<see cref="ArcoRequestRecord.Id"/>), of the same tenant.</summary>
    public Guid ArcoRequestId { get; set; }

    /// <summary>The SHA-256 of the resolution it executes (<see cref="ArcoResolutionRecord.ResolutionSha256"/>).</summary>
    public byte[] ResolutionSha256 { get; set; } = [];

    /// <summary>What it executes (<see cref="Domain.Arco.ArcoMeasure"/>), never <c>None</c>.</summary>
    public string Measure { get; set; } = string.Empty;

    /// <summary><see cref="Contracts.Retention.DataCategory"/>, by its name.</summary>
    public string DataCategory { get; set; } = string.Empty;

    /// <summary>Whether it only simulated (<c>--dry-run</c>): it touched nothing.</summary>
    public bool IsDryRun { get; set; }

    /// <summary>Who ran the tool.</summary>
    public UserId OperatorUserId { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime CompletedAtUtc { get; set; }

    /// <summary>How many items it touched (or, simulating, would touch).</summary>
    public int ItemCount { get; set; }

    /// <summary>How many a legal hold kept (<c>IsHeld()</c>, D28).</summary>
    public int HeldCount { get; set; }

    /// <summary>
    /// The SHA-256 of its result in its canonical form (<see cref="Retention.PersonalDataOperations.Output"/>, part 33c-2a), so the run proves what it did
    /// without naming anyone.
    /// </summary>
    public byte[] OutputSha256 { get; set; } = [];
}
