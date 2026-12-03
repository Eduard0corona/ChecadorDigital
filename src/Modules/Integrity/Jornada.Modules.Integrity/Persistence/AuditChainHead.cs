using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Persistence;

/// <summary>
/// The head of the audit log of a tenant (06 ENT-AuditChainHead): where its next entry goes. Every append locks it until the transaction ends, so the
/// entries of a tenant are chained one at a time. Created with <c>LastSeq = 0</c> and the genesis of <c>jornada-audit/v1</c> in the transaction of the
/// first audited action of the tenant, and never deleted (the purge of R-AUD keeps it, 06 ENT-AuditEntry). Unlike <see cref="ChainHead"/> it keeps no
/// genesis: 06 has no column for it, and it is recomputed from the tenant. Only <see cref="LastSeq"/>, <see cref="LastEntryHash"/> and
/// <see cref="UpdatedAtUtc"/> change (<c>db/security/table-classes.json</c>).
/// </summary>
internal sealed class AuditChainHead : ITenantOwned
{
    public TenantId TenantId { get; set; }

    /// <summary>The <c>seq</c> of the last entry; 0 before the first.</summary>
    public long LastSeq { get; set; }

    /// <summary>The <c>entryHash</c> of the last entry, or the genesis before the first (32 bytes).</summary>
    public byte[] LastEntryHash { get; set; } = [];

    /// <summary>The <c>occurredAt</c> of the last entry.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
