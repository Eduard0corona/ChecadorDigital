using System.Data;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// <see cref="IRetentionWrites"/> through the signed procedures of <c>retention</c> (06 §8, writes of the pipeline, <c>PA-021-19</c>; ADR-IMP-015;
/// BLK-F1-033 part 33g-1c): what the retention host registers, and only it. Each write goes at once on the connection and in the transaction of the
/// command (<see cref="RetentionProcedureReader"/>), the one that holds the lock of the legal holds of the tenant, which every procedure requires; the
/// procedure checks the tenant, the run or the authorized resolution, the measure, its actions and that the measure was not recorded yet, and writes only
/// the rows of that operation. The purge log goes first: once the summary or the execution is recorded, its procedure refuses to log the measure again.
/// </summary>
/// <remarks>
/// It is in this class, whose name ends in <c>Reader</c>, because ADO.NET is allowed only there (rule 5 of 05 §3.4): the one reviewed place of the calls of
/// the retention host.
/// </remarks>
internal sealed partial class SignedRetentionReader
{
    public async Task RecordExpiryAsync(RunExpiryWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        if (write.PurgeLog.Count > 0)
        {
            await using var log = RetentionProcedureReader.Command(unitOfWork, "retention.usp_RecordRunPurgeLog", write.Tenant);
            log.Parameters.Add("@RetentionRunId", SqlDbType.UniqueIdentifier).Value = write.RetentionRunId;
            log.Parameters.Add("@DataCategory", SqlDbType.VarChar, 32).Value = write.Category;
            log.Parameters.Add("@Measure", SqlDbType.VarChar, 16).Value = write.Measure;
            log.Parameters.Add("@RecordedAtUtc", SqlDbType.DateTime2).Value = write.RecordedAtUtc;
            log.Parameters.Add("@Entries", SqlDbType.NVarChar, -1).Value = Lines(write.PurgeLog);
            await log.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var summary = RetentionProcedureReader.Command(unitOfWork, "retention.usp_RecordRunSummary", write.Tenant);
        summary.Parameters.Add("@RetentionRunId", SqlDbType.UniqueIdentifier).Value = write.RetentionRunId;
        summary.Parameters.Add("@DataCategory", SqlDbType.VarChar, 32).Value = write.Category;
        summary.Parameters.Add("@Measure", SqlDbType.VarChar, 16).Value = write.Measure;
        summary.Parameters.Add("@Entry", SqlDbType.NVarChar, -1).Value = write.Entry.ToJsonString();
        await summary.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RecordArcoExecutionAsync(ArcoExecutionWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        var run = write.Run;
        if (write.PurgeLog.Count > 0)
        {
            await using var log = RetentionProcedureReader.Command(unitOfWork, "retention.usp_RecordArcoPurgeLog", run.TenantId);
            log.Parameters.Add("@ArcoRequestId", SqlDbType.UniqueIdentifier).Value = run.ArcoRequestId;
            log.Parameters.Add("@ResolutionSha256", SqlDbType.Binary, 32).Value = run.ResolutionSha256;
            log.Parameters.Add("@Measure", SqlDbType.VarChar, 32).Value = run.Measure;
            log.Parameters.Add("@DataCategory", SqlDbType.VarChar, 32).Value = run.DataCategory;
            log.Parameters.Add("@RecordedAtUtc", SqlDbType.DateTime2).Value = write.RecordedAtUtc;
            log.Parameters.Add("@Entries", SqlDbType.NVarChar, -1).Value = Lines(write.PurgeLog);
            await log.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using var record = RetentionProcedureReader.Command(unitOfWork, "retention.usp_RecordArcoCommandRun", run.TenantId);
        record.Parameters.Add("@Id", SqlDbType.UniqueIdentifier).Value = run.Id;
        record.Parameters.Add("@ArcoRequestId", SqlDbType.UniqueIdentifier).Value = run.ArcoRequestId;
        record.Parameters.Add("@ResolutionSha256", SqlDbType.Binary, 32).Value = run.ResolutionSha256;
        record.Parameters.Add("@Measure", SqlDbType.VarChar, 32).Value = run.Measure;
        record.Parameters.Add("@DataCategory", SqlDbType.VarChar, 32).Value = run.DataCategory;
        record.Parameters.Add("@IsDryRun", SqlDbType.Bit).Value = run.IsDryRun;
        record.Parameters.Add("@OperatorUserId", SqlDbType.UniqueIdentifier).Value = run.OperatorUserId.Value;
        record.Parameters.Add("@StartedAtUtc", SqlDbType.DateTime2).Value = run.StartedAtUtc;
        record.Parameters.Add("@CompletedAtUtc", SqlDbType.DateTime2).Value = run.CompletedAtUtc;
        record.Parameters.Add("@ItemCount", SqlDbType.Int).Value = run.ItemCount;
        record.Parameters.Add("@HeldCount", SqlDbType.Int).Value = run.HeldCount;
        record.Parameters.Add("@OutputSha256", SqlDbType.Binary, 32).Value = run.OutputSha256;
        await record.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // The lines as the procedures read them: a JSON array of objects with the store, the action, the pseudonymous id (or null), the count and the hex
    // SHA-256 of the ids. Never a name: the purge log carries pseudonymous ids, counts and digests.
    private static string Lines(IEnumerable<PurgeLogLine> lines) => new JsonArray(
        [
            .. lines.Select(static line => (JsonNode)new JsonObject
            {
                ["store"] = line.Store,
                ["action"] = line.Action,
                ["subjectRef"] = line.SubjectRef is { } subject ? JsonValue.Create(subject.ToString("D")) : null,
                ["itemCount"] = line.ItemCount,
                ["itemsSha256"] = Convert.ToHexStringLower(line.ItemsSha256),
            }),
        ]).ToJsonString();
}
