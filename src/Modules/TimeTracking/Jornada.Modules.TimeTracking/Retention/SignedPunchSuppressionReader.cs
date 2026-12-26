using System.Data;
using System.Text.Json;
using Jornada.Infrastructure.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.TimeTracking.Retention;

/// <summary>What authorizes a suppression of <c>time</c>: a run of retention with its cutoff, or the authorized resolution of an ARCO request.</summary>
internal abstract record SuppressionOrder
{
    private SuppressionOrder()
    {
    }

    /// <summary>The retention by term of a run (06 §8): what was recorded before <paramref name="RecordedBeforeUtc"/>.</summary>
    /// <param name="RetentionRunId">The run.</param>
    /// <param name="RecordedBeforeUtc">The first instant that is kept, in UTC.</param>
    public sealed record OfRun(Guid RetentionRunId, DateTime RecordedBeforeUtc) : SuppressionOrder;

    /// <summary>The suppression that the authorized resolution of an ARCO request orders (D56); the procedure reads its titular.</summary>
    /// <param name="ArcoRequestId">The request.</param>
    public sealed record OfRequest(Guid ArcoRequestId) : SuppressionOrder;
}

/// <summary>One row a procedure of suppression may erase, and the worker it is about (whom <c>IsHeld()</c> is asked for, D28).</summary>
/// <param name="Id">The key of the row: the punch for a location or a network, the submission for a rejected one.</param>
/// <param name="Employee">The worker.</param>
internal sealed record SuppressionCandidate(Guid Id, EmployeeId Employee);

/// <summary>A signed procedure of suppression of <c>time</c> (ADR-IMP-015; BLK-F1-033 part 33g-1e) and how it is called.</summary>
/// <param name="Name">The procedure, <c>retention.usp_&lt;name&gt;</c>.</param>
/// <param name="IdsParameter">The parameter that carries the rows to erase.</param>
/// <param name="AcceptsRequests">Whether an ARCO request may order it (a run always may).</param>
internal sealed record SuppressionProcedure(string Name, string IdsParameter, bool AcceptsRequests)
{
    /// <summary>The coordinates of the punches (06 ENT-PunchLocation: <c>DELETE</c> of the row, D34).</summary>
    public static SuppressionProcedure PunchLocations { get; } = new("retention.usp_SuppressPunchLocations", "@PunchIds", AcceptsRequests: true);

    /// <summary>The network of the web punches (06 ENT-PunchNetwork: <c>DELETE</c> of the row, R-IP).</summary>
    public static SuppressionProcedure PunchNetworks { get; } = new("retention.usp_SuppressPunchNetworks", "@PunchIds", AcceptsRequests: true);

    /// <summary>The submissions rejected (06 ENT-RejectedSubmission: R-IP, <c>DELETE</c> by retention only).</summary>
    public static SuppressionProcedure RejectedSubmissions { get; } = new("retention.usp_DeleteRejectedSubmissions", "@Ids", AcceptsRequests: false);
}

/// <summary>
/// The calls of the signed procedures of suppression of <c>time</c> (06 §8; ADR-IMP-015; BLK-F1-033 part 33g-1e), on the connection and in the transaction
/// of the command in progress, the one that holds the lock of the legal holds of the tenant (<see cref="RetentionProcedureReader"/>). Each procedure checks
/// the tenant, the lock and the authorization of the operation itself, and is the only path that erases these rows: there is no path through the context
/// of the module. Only the role of retention executes them; any other identity gets error 229 and the pipeline rolls the operation back (it fails closed).
/// Outside a command they fail.
/// </summary>
/// <remarks>
/// Its name ends in <c>Reader</c> because ADO.NET is allowed only there (rule 5 of 05 §3.4). Only the ARCO suppression of the punches calls
/// <see cref="DeleteAsync"/>, and the procedure evaluates the legal holds again before it erases (part 33g-1e2); no run is ordered until the database has the
/// retention policy in force (BLK-F2-001), and the procedures refuse a run with 52002 anyway (correction of review 1).
/// </remarks>
internal sealed class SignedPunchSuppressionReader(UnitOfWorkConnection unitOfWork)
{
    /// <summary>The rows the operation may erase, each with its worker, in the order of the worker and the key.</summary>
    public async Task<IReadOnlyList<SuppressionCandidate>> ListAsync(
        SuppressionProcedure procedure, TenantId tenant, SuppressionOrder order, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(procedure);
        await using var command = Command(procedure, tenant, order);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var candidates = new List<SuppressionCandidate>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            candidates.Add(new SuppressionCandidate(reader.GetGuid(0), EmployeeId.From(reader.GetGuid(1))));
        }

        return candidates;
    }

    /// <summary>Erases exactly <paramref name="ids"/>, which must still be candidates of the operation; returns how many it erased.</summary>
    /// <exception cref="InvalidOperationException">The procedure answered no count.</exception>
    public async Task<int> DeleteAsync(
        SuppressionProcedure procedure, TenantId tenant, SuppressionOrder order, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(procedure);
        ArgumentNullException.ThrowIfNull(ids);
        await using var command = Command(procedure, tenant, order);
        command.Parameters.Add(procedure.IdsParameter, SqlDbType.NVarChar, -1).Value = JsonSerializer.Serialize(ids);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is int deleted
            ? deleted
            : throw new InvalidOperationException($"{procedure.Name} answered no count of what it erased.");
    }

    private Microsoft.Data.SqlClient.SqlCommand Command(SuppressionProcedure procedure, TenantId tenant, SuppressionOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);
        var command = RetentionProcedureReader.Command(unitOfWork, procedure.Name, tenant);
        try
        {
            switch (order)
            {
                case SuppressionOrder.OfRun run:
                    command.Parameters.Add("@RetentionRunId", SqlDbType.UniqueIdentifier).Value = run.RetentionRunId;
                    command.Parameters.Add("@RecordedBefore", SqlDbType.DateTime2).Value = run.RecordedBeforeUtc;
                    break;
                case SuppressionOrder.OfRequest request when procedure.AcceptsRequests:
                    command.Parameters.Add("@ArcoRequestId", SqlDbType.UniqueIdentifier).Value = request.ArcoRequestId;
                    break;
                default:
                    throw new InvalidOperationException($"{procedure.Name} is ordered only by a run of retention.");
            }

            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
    }
}
