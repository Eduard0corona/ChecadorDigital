using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using AuditEntry = Jornada.Modules.Compliance.Persistence.AuditEntry;

namespace Jornada.Modules.Compliance.Auditing;

/// <summary>
/// How <see cref="AuditTrail"/> writes an entry of the audit log and its network (06 ENT-AuditEntry and ENT-AuditEntryNetwork; BLK-F1-033 part 33g-1d), with
/// the values the chain sealed, in the transaction of the audited command. Every host writes through the context of the module
/// (<see cref="ContextAuditEntryWrites"/>), except the retention host, which writes only through the signed procedure of <c>retention</c>
/// (<c>SignedRetentionReader</c>): <c>jornada_retention_role</c> inserts into neither table directly.
/// </summary>
internal interface IAuditEntryWrites
{
    /// <summary>Writes <paramref name="entry"/> and, when the action had an IP, its <paramref name="network"/> (whose entry id it fills); returns the entry id.</summary>
    Task<long> RecordAsync(TenantId tenant, AuditEntry entry, AuditEntryNetwork? network, CancellationToken cancellationToken);
}

/// <summary>
/// <see cref="IAuditEntryWrites"/> over <see cref="ComplianceDbContext"/>, in the scope of the tenant: what every host but the retention host registers. The
/// context keeps neither row: they are append-only and never read back, and whatever else the command tracks stays.
/// </summary>
internal sealed class ContextAuditEntryWrites(ComplianceDbContext context) : IAuditEntryWrites
{
    public async Task<long> RecordAsync(TenantId tenant, AuditEntry entry, AuditEntryNetwork? network, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        context.AuditEntries.Add(entry);
        var networkAdded = false;
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (network is not null)
            {
                network.AuditEntryId = entry.Id;
                context.AuditEntryNetworks.Add(network);
                networkAdded = true;
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return entry.Id;
        }
        finally
        {
            context.Entry(entry).State = EntityState.Detached;
            if (networkAdded)
            {
                context.Entry(network!).State = EntityState.Detached;
            }
        }
    }
}
