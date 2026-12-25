using System.Data;
using System.Text.Json;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>One network of an entry of the audit log the procedure may erase, and the worker whose user acted in the entry (whom <c>IsHeld()</c> is asked for).</summary>
/// <param name="AuditEntryId">The entry (<c>compl.AuditEntry.Id</c>), the key of its network.</param>
/// <param name="Employee">The worker.</param>
internal sealed record AuditNetworkCandidate(long AuditEntryId, EmployeeId Employee);

/// <summary>
/// The calls of <c>retention.usp_SuppressAuditEntryNetworks</c> (06 ENT-AuditEntryNetwork and §8; ADR-IMP-015; BLK-F1-033 part 33g-1f-1) for the
/// cancellation of an ARCO request, on the connection and in the transaction of the command in progress, the one that holds the lock of the legal holds of
/// the tenant (<see cref="RetentionProcedureReader"/>). The procedure checks the tenant, the lock and the authorized resolution itself, reads the titular of
/// the request and their user, evaluates the legal holds again before it erases, and is the only path that erases these rows: there is no path through the
/// context of the module. Only the role of retention executes it; any other identity gets error 229 and the pipeline rolls the operation back. Outside a
/// command it fails.
/// </summary>
/// <remarks>
/// Its name ends in <c>Reader</c> because ADO.NET is allowed only there (rule 5 of 05 §3.4). No run calls it: the retention by term fails closed in the
/// handler and in the procedure until the database has the retention policy in force (BLK-F2-001).
/// </remarks>
internal sealed class SignedAuditNetworkSuppressionReader(UnitOfWorkConnection unitOfWork)
{
    /// <summary>The procedure.</summary>
    internal const string Procedure = "retention.usp_SuppressAuditEntryNetworks";

    /// <summary>The networks the cancellation may erase, each with its worker, in the order of the worker and the entry.</summary>
    public async Task<IReadOnlyList<AuditNetworkCandidate>> ListAsync(TenantId tenant, Guid arcoRequest, CancellationToken cancellationToken)
    {
        await using var command = Command(tenant, arcoRequest);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var candidates = new List<AuditNetworkCandidate>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            candidates.Add(new AuditNetworkCandidate(reader.GetInt64(0), EmployeeId.From(reader.GetGuid(1))));
        }

        return candidates;
    }

    /// <summary>Erases exactly <paramref name="entries"/>, which must still be candidates of the request; returns how many it erased.</summary>
    /// <exception cref="InvalidOperationException">The procedure answered no count.</exception>
    public async Task<int> DeleteAsync(TenantId tenant, Guid arcoRequest, IReadOnlyCollection<long> entries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entries);
        await using var command = Command(tenant, arcoRequest);
        command.Parameters.Add("@AuditEntryIds", SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(entries);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int deleted
            ? deleted
            : throw new InvalidOperationException($"{Procedure} answered no count of what it erased.");
    }

    private Microsoft.Data.SqlClient.SqlCommand Command(TenantId tenant, Guid arcoRequest)
    {
        var command = RetentionProcedureReader.Command(unitOfWork, Procedure, tenant);
        command.Parameters.Add("@ArcoRequestId", SqlDbType.UniqueIdentifier).Value = arcoRequest;
        return command;
    }
}
