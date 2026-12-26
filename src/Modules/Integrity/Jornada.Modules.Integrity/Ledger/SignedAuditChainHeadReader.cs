using System.Data;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Integrity.Ledger;

/// <summary>
/// <see cref="IAuditChainHeads"/> through the signed procedures of <c>retention</c> (06 §8, writes of the pipeline, <c>PA-021-19</c>; ADR-IMP-015;
/// BLK-F1-033 part 33g-1d): what the retention host registers, and only it. <c>retention.usp_LockAuditChainHead</c> reads the head under
/// <c>UPDLOCK, ROWLOCK, HOLDLOCK</c> and <c>retention.usp_AdvanceAuditChainHead</c> moves it, both on the connection and in the transaction of the command
/// (<see cref="RetentionProcedureReader"/>); the procedure accepts only the entry that follows the head (the next <c>seq</c>, the previous hash of the head or
/// the genesis of the tenant, an instant that does not go back). Outside a command they fail.
/// </summary>
/// <remarks>Its name ends in <c>Reader</c> because ADO.NET is allowed only there (rule 5 of 05 §3.4).</remarks>
internal sealed class SignedAuditChainHeadReader(UnitOfWorkConnection unitOfWork) : IAuditChainHeads
{
    public async Task<AuditHeadRead?> LockAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_LockAuditChainHead", tenant);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        var head = new AuditHeadRead(reader.GetInt64(0), (byte[])reader.GetValue(1), reader.GetDateTime(2));
        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("A tenant has one head of its audit log (its key).");
        }

        return head;
    }

    public async Task AdvanceAsync(
        TenantId tenant, AuditHeadRead? head, long seq, byte[] prevHash, byte[] entryHash, DateTime occurredAtUtc, CancellationToken cancellationToken)
    {
        await using var command = RetentionProcedureReader.Command(unitOfWork, "retention.usp_AdvanceAuditChainHead", tenant);
        command.Parameters.Add("@Seq", SqlDbType.BigInt).Value = seq;
        command.Parameters.Add("@PrevHash", SqlDbType.Binary, 32).Value = prevHash;
        command.Parameters.Add("@EntryHash", SqlDbType.Binary, 32).Value = entryHash;
        command.Parameters.Add("@OccurredAtUtc", SqlDbType.DateTime2).Value = occurredAtUtc;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
