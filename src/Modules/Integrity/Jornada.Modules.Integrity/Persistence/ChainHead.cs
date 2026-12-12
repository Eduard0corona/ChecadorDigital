using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Persistence;

/// <summary>
/// The head of the chain of a worker (06 ENT-ChainHead): where its next entry goes. Every append locks it until the transaction ends (05 §5.5), so the
/// entries of a worker are chained one at a time. Created with <c>LastSeq = 0</c> and the genesis in the transaction of the first fact of the worker
/// (06 §10.3), and never deleted (06 §8: it stays after the archive). Only <see cref="LastSeq"/>, <see cref="LastEntryHash"/> and
/// <see cref="UpdatedAtUtc"/> change (<c>db/security/table-classes.json</c>).
/// </summary>
internal sealed class ChainHead : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The worker who owns the chain.</summary>
    public EmployeeId EmployeeId { get; set; }

    /// <summary>The <c>seq</c> of the last entry; 0 before the first.</summary>
    public long LastSeq { get; set; }

    /// <summary>The <c>entryHash</c> of the last entry, or the genesis before the first (32 bytes).</summary>
    public byte[] LastEntryHash { get; set; } = [];

    /// <summary><c>SHA-256("jornada-ledger/v1|genesis|" + tenant + "|" + employee)</c> (05 §5.3).</summary>
    public byte[] GenesisHash { get; set; } = [];

    /// <summary>The <c>recordedAt</c> of the last entry.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
