using System.Text.Json.Nodes;
using Jornada.Modules.Compliance.Persistence;
using Jornada.SharedKernel;

namespace Jornada.Modules.Compliance.Retention;

/// <summary>
/// What the single pipeline of personal data writes of an operation (06 §8, writes of the pipeline, <c>PA-021-19</c>; BLK-F1-033 part 33g-1c): the purge
/// log, and the record of the measure in the summary of the run or of the execution of the ARCO measure, in the transaction of the operation, the one that
/// holds the lock of the legal holds of the tenant. Every host writes them through the context of the module (<see cref="ContextRetentionWrites"/>), except
/// the retention host, which writes them only through the signed procedures of <c>retention</c> (<see cref="SignedRetentionReader"/>):
/// <c>jornada_retention_role</c> has no direct access to any of these tables. Each write is of the tenant and the operation of its command.
/// </summary>
internal interface IRetentionWrites
{
    /// <summary>The purge log of a real measure of a run and its entry in the summary of the run.</summary>
    /// <exception cref="InvalidOperationException">The summary of the run cannot be composed (the pipeline reads it before and never gets here).</exception>
    Task RecordExpiryAsync(RunExpiryWrite write, CancellationToken cancellationToken);

    /// <summary>The purge log of an ARCO measure (none in a dry run) and the record of its execution, real or a dry run.</summary>
    Task RecordArcoExecutionAsync(ArcoExecutionWrite write, CancellationToken cancellationToken);
}

/// <summary>What a real measure of a run writes.</summary>
/// <param name="Tenant">The tenant of the operation.</param>
/// <param name="RetentionRunId">The run.</param>
/// <param name="Run">The run as the pipeline read it (its summary is the one the entry is added to).</param>
/// <param name="Category">The category, as stored.</param>
/// <param name="Measure">The measure, as stored.</param>
/// <param name="Entry">What the run records of the measure: its totals, the SHA-256 of its output and the counts of each store.</param>
/// <param name="PurgeLog">One line per outcome that touched or kept something; possibly none.</param>
/// <param name="RecordedAtUtc">When the purge log is written (UTC).</param>
internal sealed record RunExpiryWrite(
    TenantId Tenant, Guid RetentionRunId, RetentionRunRead Run, string Category, string Measure, JsonObject Entry, IReadOnlyList<PurgeLogLine> PurgeLog,
    DateTime RecordedAtUtc);

/// <summary>What an ARCO measure writes.</summary>
/// <param name="Run">The record of the execution (<c>compl.ArcoCommandRun</c>).</param>
/// <param name="PurgeLog">One line per outcome that touched or kept something; none in a dry run.</param>
/// <param name="RecordedAtUtc">When the purge log is written (UTC).</param>
internal sealed record ArcoExecutionWrite(ArcoCommandRun Run, IReadOnlyList<PurgeLogLine> PurgeLog, DateTime RecordedAtUtc);

/// <summary>One line of the purge log of an operation: the origin, the category and the instant are those of the operation, never of the line.</summary>
/// <param name="Store">Where the data live (<c>Sql</c> or <c>Blob</c>).</param>
/// <param name="Action">What was done, or <c>HeldSkipped</c>.</param>
/// <param name="SubjectRef">The pseudonymous id of the person, or null.</param>
/// <param name="ItemCount">How many items.</param>
/// <param name="ItemsSha256">The SHA-256 of their ids.</param>
internal sealed record PurgeLogLine(string Store, string Action, Guid? SubjectRef, int ItemCount, byte[] ItemsSha256);

/// <summary>
/// <see cref="IRetentionWrites"/> over <see cref="ComplianceDbContext"/>, in the scope of the tenant (its row-level security and the filter of EF): what
/// every host but the retention host registers. It only adds and attaches: the pipeline saves the context in the transaction of its command.
/// </summary>
internal sealed class ContextRetentionWrites(ComplianceDbContext context) : IRetentionWrites
{
    public Task RecordExpiryAsync(RunExpiryWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        context.PurgeLogEntries.AddRange(Entries(write.Tenant, write.RetentionRunId, null, write.Category, write.PurgeLog, write.RecordedAtUtc));
        if (PersonalDataPipeline.Parse(write.Run.SummaryJson) is not { } summary || (summary[write.Category] is { } node && node is not JsonObject))
        {
            throw new InvalidOperationException("The summary of the run cannot be composed: the pipeline reads it before and never records on it.");
        }

        if (summary[write.Category] is not JsonObject entry)
        {
            entry = new JsonObject();
            summary[write.Category] = entry;
        }

        entry[write.Measure] = write.Entry.DeepClone();

        // The run was read without tracking (IRetentionReads): only its summary is written, by its key. An earlier command of the same scope may have left
        // the run tracked (the unit of work keeps what it committed): that entry is reused, never a second instance with the same key.
        var recorded = context.RetentionRuns.Local.FirstOrDefault(tracked => tracked.Id == write.RetentionRunId);
        if (recorded is null)
        {
            recorded = new RetentionRun { Id = write.RetentionRunId, TenantId = write.Tenant, Status = write.Run.Status, SummaryJson = write.Run.SummaryJson };
            context.RetentionRuns.Attach(recorded);
        }

        recorded.SummaryJson = summary.ToJsonString();
        context.Entry(recorded).Property(static tracked => tracked.SummaryJson).IsModified = true;
        return Task.CompletedTask;
    }

    public Task RecordArcoExecutionAsync(ArcoExecutionWrite write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        context.PurgeLogEntries.AddRange(
            Entries(write.Run.TenantId, null, write.Run.ArcoRequestId, write.Run.DataCategory, write.PurgeLog, write.RecordedAtUtc));
        context.ArcoCommandRuns.Add(write.Run);
        return Task.CompletedTask;
    }

    private static IEnumerable<PurgeLogEntry> Entries(
        TenantId tenant, Guid? run, Guid? request, string category, IEnumerable<PurgeLogLine> lines, DateTime recordedAt) =>
        lines.Select(line => new PurgeLogEntry
        {
            TenantId = tenant,
            RetentionRunId = run,
            ArcoRequestId = request,
            DataCategory = category,
            Store = line.Store,
            Action = line.Action,
            SubjectRef = line.SubjectRef,
            ItemCount = line.ItemCount,
            ItemsSha256 = line.ItemsSha256,
            RecordedAtUtc = recordedAt,
        });
}
