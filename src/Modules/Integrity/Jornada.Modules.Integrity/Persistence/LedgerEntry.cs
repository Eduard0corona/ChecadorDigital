using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Persistence;

/// <summary>
/// An entry of the chain of a worker (06 ENT-LedgerEntry, <c>jornada-ledger/v1</c>, 05 §5.3–§5.5). Append-only (06 §5.1): never updated nor deleted; a
/// correction is a new fact and a new entry. The columns next to the bytes (type, source, employer, instant) repeat what the bytes say, for the queries
/// and the daily anchor; the bytes are what the chain proves.
/// </summary>
internal sealed class LedgerEntry : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The worker who owns the chain.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>1..n without gaps: the order in which the server recorded the facts (05 §5.5).</summary>
    public long Seq { get; set; }

    /// <summary>One of the types of <c>jornada-ledger/v1</c> (<c>CK_LedgerEntry_EntryType</c>).</summary>
    public string EntryType { get; set; } = string.Empty;

    /// <summary>The id of the fact; one entry per fact (<c>UQ_LedgerEntry_TenantId_EntryType_SourceId</c>).</summary>
    public Guid SourceId { get; set; }

    /// <summary>The employer in force for the worker: the leaf of the daily Merkle root (05 §5.6).</summary>
    public Guid EmployerId { get; set; }

    /// <summary>The <c>recordedAt</c> of the bytes, to the millisecond: it gives the UTC day of the anchor.</summary>
    public DateTime RecordedAtUtc { get; set; }

    /// <summary>The exact UTF-8 of <c>JCS(entry)</c>, without personal data in clear.</summary>
    public byte[] CanonicalBytes { get; set; } = [];

    /// <summary>The <c>entryHash</c> of the previous entry, or the genesis (32 bytes).</summary>
    public byte[] PrevHash { get; set; } = [];

    /// <summary><c>SHA-256(PrevHash ‖ CanonicalBytes)</c> (32 bytes).</summary>
    public byte[] EntryHash { get; set; } = [];
}
