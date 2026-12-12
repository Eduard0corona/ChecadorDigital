using System.Text.Json.Nodes;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Integrity.Contracts.Ledger;

/// <summary>
/// The port of the hash chain per worker (05 §3.4 <c>IIntegrityLedger</c>, §5.5): the modules that record evidentiary facts (TimeTracking, Compliance,
/// Attendance) chain each one here, in the transaction of the command that records it, so the fact and its entry commit together or not at all.
/// </summary>
public interface IIntegrityLedger
{
    /// <summary>
    /// Chains <paramref name="fact"/> at the end of the chain of its worker (specification <c>jornada-ledger/v1</c>, 05 §5.3): it locks the head of the
    /// chain until the transaction ends (<c>UPDLOCK, ROWLOCK, HOLDLOCK</c>), creates it with the genesis on the first fact of the worker, and writes the
    /// entry with the next <c>seq</c> and its <c>entryHash</c>. The same fact again (<see cref="LedgerFact.Type"/> and <see cref="LedgerFact.SourceId"/>,
    /// with the same worker, employer and body) gives the receipt of its entry and chains nothing (06 ENT-LedgerEntry: "un hecho, una entrada").
    /// </summary>
    /// <remarks>
    /// The locks last until the command ends. A command that chains facts of several workers appends them in ascending order of <see cref="EmployeeId"/>, so
    /// two such commands never wait for each other in a cycle. The first fact of a worker locks the range of keys where its head will be, which can make the
    /// first fact of another new worker wait until the command ends: keep those commands short (BLK-F1-003 note, §2).
    /// </remarks>
    /// <param name="fact">The fact.</param>
    /// <param name="cancellationToken">Cancels the append.</param>
    /// <returns>Where the fact is in the chain.</returns>
    /// <exception cref="InvalidOperationException">
    /// There is no command transaction or no tenant in progress, or the same fact was already chained (or is being chained at the same time) with another
    /// worker, employer or body.
    /// </exception>
    /// <exception cref="ChainHeadMismatchException">
    /// The head of the chain is behind its entries (moved or rewritten outside the application): an integrity incident, not a duplicate fact (SEC-006).
    /// </exception>
    /// <exception cref="ArgumentException">The type is not one of <see cref="LedgerEntryTypes.V1"/>, an id is empty, or the entry would not fit in 4,000 bytes.</exception>
    /// <exception cref="FormatException">The body holds something the canonical form refuses (a number with a fraction, an unsafe integer, a non-ASCII key...).</exception>
    Task<LedgerReceipt> AppendAsync(LedgerFact fact, CancellationToken cancellationToken);

    /// <summary>
    /// The fingerprint of the entries <paramref name="seqs"/> of the chain of <paramref name="employee"/>, by seq: the first 8 characters of each
    /// <c>entryHash</c> in the base32 of Crockford, as the receipt of a punch shows it (RF-MAR-012, 07 <c>PunchSummary.fingerprint</c>). A seq the chain does
    /// not have is not in the answer. It reads in the tenant of the request (RLS).
    /// </summary>
    /// <param name="employee">The worker of the chain.</param>
    /// <param name="seqs">The seqs, at most <see cref="MaxFingerprints"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ArgumentException">More than <see cref="MaxFingerprints"/> seqs.</exception>
    Task<IReadOnlyDictionary<long, string>> GetFingerprintsAsync(EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken);

    /// <summary>The most seqs <see cref="GetFingerprintsAsync"/> reads at once: a page of punches (07 <c>Limit</c>, 200).</summary>
    public const int MaxFingerprints = 200;

    /// <summary>
    /// The <c>entryHash</c> of the entries <paramref name="seqs"/> of the chain of <paramref name="employee"/>, by seq: the 32 bytes the entry stores, never
    /// recomputed from its canonical bytes. They are the references of the rows of an export to the chain (04 REP-028: the <c>entryHash</c> of
    /// <c>datos/marcajes.csv</c> and <c>datos/jornadas.csv</c>; BLK-F1-031 part 31c-1). Read inside the <c>SNAPSHOT</c> transaction of the export, they are
    /// of the moment of its cut; the package carries the whole UTC day of each one in <c>ledger/</c>, whose read checks every stored hash against its bytes
    /// (<c>IIntegrityEvidence.ReadLedgerAsync</c>, SEC-006). A seq the chain does not have is not in the answer, as in <see cref="GetFingerprintsAsync"/>:
    /// the caller decides what its absence means. It reads in the tenant of the request (RLS) and locks nothing.
    /// </summary>
    /// <param name="employee">The worker of the chain.</param>
    /// <param name="seqs">The seqs, at most <see cref="MaxEntryHashes"/>; one repeated counts once.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ArgumentException">More than <see cref="MaxEntryHashes"/> seqs.</exception>
    Task<IReadOnlyDictionary<long, ReadOnlyMemory<byte>>> GetEntryHashesAsync(
        EmployeeId employee, IReadOnlyCollection<long> seqs, CancellationToken cancellationToken);

    /// <summary>The most seqs <see cref="GetEntryHashesAsync"/> reads at once: a page of the read of the ledger of a package (1,000 entries).</summary>
    public const int MaxEntryHashes = 1000;

    /// <summary>
    /// The fact chained at <paramref name="seq"/> of the chain of <paramref name="employee"/>, as <see cref="AppendAsync"/> received it (its type, its
    /// source, its employer and its body, read from the canonical bytes of the entry), with the fingerprint of its entry; null when the chain does not have
    /// that seq. It reads in the tenant of the request (RLS).
    /// </summary>
    /// <param name="employee">The worker of the chain.</param>
    /// <param name="seq">The position in the chain.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    Task<ChainedFact?> GetFactAsync(EmployeeId employee, long seq, CancellationToken cancellationToken);

    /// <summary>
    /// The head of the chain of each of <paramref name="employees"/>, by worker: its last seq and the hash of its last entry, the cut by <c>seq</c> that an
    /// export for the authority declares (05 §11.4, 07 <c>cutoff.basis = ChainHeadSeq</c>; BLK-F1-029 part 29f-3). Read inside the <c>SNAPSHOT</c>
    /// transaction of the export, the heads and the facts it reads are of the same moment. A worker without a chain is not in the answer. It reads in the
    /// tenant of the request (RLS) and locks nothing.
    /// </summary>
    /// <param name="employees">The workers, at most <see cref="MaxChainHeads"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ArgumentException">More than <see cref="MaxChainHeads"/> workers.</exception>
    Task<IReadOnlyDictionary<EmployeeId, ChainCut>> GetChainHeadsAsync(IReadOnlyCollection<EmployeeId> employees, CancellationToken cancellationToken);

    /// <summary>The most workers <see cref="GetChainHeadsAsync"/> reads at once: a page of employments of the export (07 <c>Limit</c>, 200).</summary>
    public const int MaxChainHeads = 200;
}

/// <summary>Where the chain of a worker ended when it was read: the cut of an export (05 §11.4).</summary>
/// <param name="LastSeq">The seq of its last entry, from 1.</param>
/// <param name="LastEntryHash">The <c>entryHash</c> of that entry (32 bytes).</param>
public sealed record ChainCut(long LastSeq, ReadOnlyMemory<byte> LastEntryHash);

/// <summary>A fact of the chain of a worker, as it was chained (06 §5.3).</summary>
/// <param name="Type">One of <see cref="LedgerEntryTypes.V1"/>.</param>
/// <param name="SourceId">The id of the fact (<c>Punch.Id</c>, an event...).</param>
/// <param name="EmployerId">The employer it was chained with (05 §5.4): the daily root that holds its leaf.</param>
/// <param name="Body">The fields of the type, as the entry holds them.</param>
/// <param name="Fingerprint">The first 8 characters of the hash of its entry in the base32 of Crockford (RF-MAR-012).</param>
public sealed record ChainedFact(string Type, Guid SourceId, Guid EmployerId, JsonObject Body, string Fingerprint);

/// <summary>
/// A fact to chain (06 §5.3). The <paramref name="Body"/> holds the fields of its type and never personal data in clear: free text, coordinates and IPs go
/// only as salted commitments (05 §5.3).
/// </summary>
/// <param name="Employee">The worker who owns the chain.</param>
/// <param name="EmployerId">The employer of the labour relation in force (05 §5.4, O-1): a leaf of its daily Merkle root.</param>
/// <param name="Type">One of <see cref="LedgerEntryTypes.V1"/>.</param>
/// <param name="SourceId">The id of the fact (<c>Punch.Id</c>, an event...).</param>
/// <param name="Body">The fields of the type: strings, integers, booleans, nulls, objects and arrays, without numbers with a fraction.</param>
public sealed record LedgerFact(EmployeeId Employee, Guid EmployerId, string Type, Guid SourceId, JsonObject Body);

/// <summary>Where a fact is in the chain of its worker.</summary>
/// <param name="Seq">Its position, from 1, in the order the server recorded the facts (05 §5.5).</param>
/// <param name="EntryHash">The SHA-256 of the previous hash and its canonical bytes (32 bytes).</param>
/// <param name="Fingerprint">The first 8 characters of the hash in the base32 of Crockford, for the receipt (RF-MAR-012).</param>
/// <param name="RecordedAt">The <c>recordedAt</c> of the entry, in UTC to the millisecond.</param>
/// <param name="AlreadyChained">Whether the fact was chained before and this call chained nothing.</param>
public sealed record LedgerReceipt(long Seq, ReadOnlyMemory<byte> EntryHash, string Fingerprint, Instant RecordedAt, bool AlreadyChained);

/// <summary>The types of entry of <c>jornada-ledger/v1</c> (05 §5.2, 06 §5.3, the CHECK constraint of <c>integ.LedgerEntry</c>).</summary>
public static class LedgerEntryTypes
{
    public const string PunchRecorded = "PunchRecorded";

    public const string PunchAttemptRecorded = "PunchAttemptRecorded";

    public const string PunchStatusChanged = "PunchStatusChanged";

    public const string PunchSignalAdded = "PunchSignalAdded";

    public const string PunchAnnotationAdded = "PunchAnnotationAdded";

    public const string CorrectionProposed = "CorrectionProposed";

    public const string CorrectionResponded = "CorrectionResponded";

    public const string CorrectionResolved = "CorrectionResolved";

    public const string TimesheetAcknowledged = "TimesheetAcknowledged";

    public const string AgreementAccepted = "AgreementAccepted";

    public const string ConsentRecorded = "ConsentRecorded";

    /// <summary>The eleven types of version 1, in the order of 05 §5.2.</summary>
    public static IReadOnlyList<string> V1 { get; } =
    [
        PunchRecorded, PunchAttemptRecorded, PunchStatusChanged, PunchSignalAdded, PunchAnnotationAdded, CorrectionProposed, CorrectionResponded,
        CorrectionResolved, TimesheetAcknowledged, AgreementAccepted, ConsentRecorded,
    ];
}
