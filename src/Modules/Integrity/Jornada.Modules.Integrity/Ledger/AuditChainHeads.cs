using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Integrity.Ledger;

/// <summary>
/// The head of the audit log of a tenant as <see cref="AuditChain"/> reads and moves it (06 ENT-AuditChainHead, 05 §5.2; BLK-F1-033 part 33g-1d): locked
/// until the transaction of the audited command ends, then moved to the entry the chain computed. Every host goes through the context of the module
/// (<see cref="ContextAuditChainHeads"/>), except the retention host, which goes only through the signed procedures of <c>retention</c>
/// (<see cref="SignedAuditChainHeadReader"/>): <c>jornada_retention_role</c> has no direct access to <c>integ.AuditChainHead</c>. The hash of
/// <c>jornada-audit/v1</c> is computed by the chain in both.
/// </summary>
internal interface IAuditChainHeads
{
    /// <summary>The head of <paramref name="tenant"/>, locked until the transaction ends (also while it does not exist), or null before its first entry.</summary>
    Task<AuditHeadRead?> LockAsync(TenantId tenant, CancellationToken cancellationToken);

    /// <summary>
    /// Moves the head from <paramref name="head"/> (null: creates it) to the entry at <paramref name="seq"/> whose previous hash is <paramref name="prevHash"/>
    /// and whose own is <paramref name="entryHash"/>, sealed at <paramref name="occurredAtUtc"/>.
    /// </summary>
    Task AdvanceAsync(
        TenantId tenant, AuditHeadRead? head, long seq, byte[] prevHash, byte[] entryHash, DateTime occurredAtUtc, CancellationToken cancellationToken);
}

/// <summary>The head of an audit log: its last <c>seq</c>, the hash of that entry (or the genesis) and its instant.</summary>
internal sealed record AuditHeadRead(long LastSeq, byte[] LastEntryHash, DateTime UpdatedAtUtc);

/// <summary>
/// <see cref="IAuditChainHeads"/> over <see cref="IntegrityDbContext"/>, in the scope of the tenant (its row-level security and the filter of EF): what every
/// host but the retention host registers. The head is read under <c>UPDLOCK, ROWLOCK, HOLDLOCK</c> and written by its key; the context keeps nothing between
/// entries.
/// </summary>
internal sealed class ContextAuditChainHeads(IntegrityDbContext context) : IAuditChainHeads
{
    public async Task<AuditHeadRead?> LockAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        // HOLDLOCK also locks the key while it does not exist, so two first entries of one tenant never create two heads.
        var head = await context.AuditChainHeads
            .FromSql($"""
                SELECT TenantId, LastSeq, LastEntryHash, UpdatedAtUtc
                FROM integ.AuditChainHead WITH (UPDLOCK, ROWLOCK, HOLDLOCK)
                WHERE TenantId = {tenant.Value}
                """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return head is null ? null : new AuditHeadRead(head.LastSeq, head.LastEntryHash, head.UpdatedAtUtc);
    }

    public async Task AdvanceAsync(
        TenantId tenant, AuditHeadRead? head, long seq, byte[] prevHash, byte[] entryHash, DateTime occurredAtUtc, CancellationToken cancellationToken)
    {
        // SUPUESTO (BLK-F1-003 note, §5): 06 §9.3 has TenantProvisioningService create the head with the tenant; until that service exists, the first
        // audited action of the tenant creates it, in its own transaction.
        var tracked = new AuditChainHead { TenantId = tenant };
        if (head is null)
        {
            context.AuditChainHeads.Add(tracked);
        }
        else
        {
            (tracked.LastSeq, tracked.LastEntryHash, tracked.UpdatedAtUtc) = (head.LastSeq, head.LastEntryHash, head.UpdatedAtUtc);
            context.AuditChainHeads.Attach(tracked);
        }

        try
        {
            (tracked.LastSeq, tracked.LastEntryHash, tracked.UpdatedAtUtc) = (seq, entryHash, occurredAtUtc);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // The next append reads the head again under its lock.
            context.Entry(tracked).State = EntityState.Detached;
        }
    }
}
