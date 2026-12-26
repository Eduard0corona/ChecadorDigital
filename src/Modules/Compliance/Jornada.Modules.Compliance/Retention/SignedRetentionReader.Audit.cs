using System.Data;
using Jornada.Infrastructure.Persistence;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;
using AuditEntry = Jornada.Modules.Compliance.Persistence.AuditEntry;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// <see cref="IAuditEntryWrites"/> through <c>retention.usp_RecordAuditEntry</c> (06 §8, writes of the pipeline, <c>PA-021-19</c>; ADR-IMP-015; BLK-F1-033
/// part 33g-1d): what the retention host registers, and only it. The entry and its network go in one call, on the connection and in the transaction of the
/// command (<see cref="RetentionProcedureReader"/>), the one that holds the lock of the head of the audit log; the procedure accepts only the entry the head
/// just moved to, linked to the one before, with its network whole or none.
/// </summary>
internal sealed partial class SignedRetentionReader : IAuditEntryWrites
{
    public async Task<long> RecordAsync(TenantId tenant, AuditEntry entry, AuditEntryNetwork? network, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_RecordAuditEntry", tenant);
        command.Parameters.Add("@Seq", SqlDbType.BigInt).Value = entry.Seq;
        command.Parameters.Add("@OccurredAtUtc", SqlDbType.DateTime2).Value = entry.OccurredAtUtc;
        command.Parameters.Add("@ActorUserId", SqlDbType.UniqueIdentifier).Value = (object?)entry.ActorUserId ?? DBNull.Value;
        command.Parameters.Add("@ActorKind", SqlDbType.VarChar, 16).Value = entry.ActorKind;
        command.Parameters.Add("@ActorRole", SqlDbType.VarChar, 32).Value = (object?)entry.ActorRole ?? DBNull.Value;
        command.Parameters.Add("@SupportGrantId", SqlDbType.UniqueIdentifier).Value = (object?)entry.SupportGrantId ?? DBNull.Value;
        command.Parameters.Add("@Action", SqlDbType.VarChar, 64).Value = entry.Action;
        command.Parameters.Add("@EntityType", SqlDbType.VarChar, 64).Value = entry.EntityType;
        command.Parameters.Add("@EntityId", SqlDbType.VarChar, 64).Value = entry.EntityId;
        command.Parameters.Add("@ScopeJson", SqlDbType.NVarChar, -1).Value = (object?)entry.ScopeJson ?? DBNull.Value;
        command.Parameters.Add("@ChangesJson", SqlDbType.NVarChar, -1).Value = (object?)entry.ChangesJson ?? DBNull.Value;
        command.Parameters.Add("@Reason", SqlDbType.NVarChar, ComplianceDbContext.ReasonMaxLength).Value = (object?)entry.Reason ?? DBNull.Value;
        command.Parameters.Add("@IpCommitment", SqlDbType.Binary, 32).Value = (object?)entry.IpCommitment ?? DBNull.Value;
        command.Parameters.Add("@PrevHash", SqlDbType.Binary, 32).Value = entry.PrevHash;
        command.Parameters.Add("@EntryHash", SqlDbType.Binary, 32).Value = entry.EntryHash;
        command.Parameters.Add("@IpAddress", SqlDbType.VarBinary, 16).Value = (object?)network?.IpAddress ?? DBNull.Value;
        command.Parameters.Add("@IpSalt", SqlDbType.Binary, 32).Value = (object?)network?.IpSalt ?? DBNull.Value;
        command.Parameters.Add("@UserAgent", SqlDbType.NVarChar, ComplianceDbContext.UserAgentMaxLength).Value = (object?)network?.UserAgent ?? DBNull.Value;
        command.Parameters.Add("@RetainUntilUtc", SqlDbType.DateTime2).Value = (object?)network?.RetainUntilUtc ?? DBNull.Value;
        var id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        if (network is not null)
        {
            network.AuditEntryId = id;
        }

        return id;
    }
}
