using System.Diagnostics.Metrics;
using Jornada.Application;
using Jornada.Infrastructure.Idempotency;
using Jornada.Infrastructure.Importing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Organization.Importing;

/// <summary>How the abandonment of an upload ended (<see cref="ImportUploadCleanup"/>); only the first two record the deletion.</summary>
internal enum ImportCleanupOutcome
{
    /// <summary>Adjudicated, cleaned and verified, and recorded (B).</summary>
    Verified,

    /// <summary>Adjudicated; nothing ever reached Storage, and that is recorded (B).</summary>
    NothingWritten,

    /// <summary>The reservation is not this request's: completed with its job, or closed by another hand. Nothing touched.</summary>
    NotAdjudicated,

    /// <summary>
    /// The adjudication did not answer or decided nothing (a timeout, the database, the lock of the tenant not granted in time, an outcome unknown): nothing
    /// destructive, the reference stays for 9f-2c.
    /// </summary>
    AdjudicationUncertain,

    /// <summary>The tenant has a legal hold in force: the cleanup is put off, with an alert (06 ENT-ImportJob, D28).</summary>
    Held,

    /// <summary>Whether the tenant has a legal hold could not be told: put off, with an alert (it fails closed, D28).</summary>
    HoldUnknown,

    /// <summary>Storage failed or did not answer, or something is still at the path: the reference stays, without a record.</summary>
    StorageFailed,

    /// <summary>Cleaned and verified, but a call to Storage of the writer had no answer and may still land: not recorded, 9f-2c verifies it.</summary>
    WriterInDoubt,

    /// <summary>Cleaned and verified, but the record did not answer: the reference stays, and 9f-2c finds the path empty and records it.</summary>
    RecordUncertain,
}

/// <summary>
/// The abandonment of an upload that did not end in its job (resolution of the owner 8067920878 on PR #533, review comments 5055336302, 5055339165 and
/// 5055351625): never a destructive cleanup on the local outcome of a remote commit that may or may not have been applied.
/// <list type="number">
///   <item>(A) The adjudication: in a unit of work of its own, on a new connection and with its own limit, the compare-and-set of the reservation from
///   <c>Streaming</c> to <c>Aborted</c> under the lock of the tenant. Only a confirmed transition, without a job, makes the file this request's; a
///   reservation <c>Completed</c> with its job keeps its file and its answer; no answer means nothing is cleaned.</item>
///   <item>The key, released only by a compare-and-set on the reservation of this request still in progress (never a confirmed one, never another's).</item>
///   <item>With the writer already stopped (the upload disposed, every call to Storage answered or timed out) and without the lock: a path that nothing
///   reached is recorded as is; otherwise the legal holds of the tenant are asked (06 ENT-ImportJob: the scope of a file never validated cannot be told),
///   and the one cleanup of imports discards the blocks, deletes the blob and verifies that nothing is left.</item>
///   <item>(B) The record, as a compare-and-set on the same reservation <c>Aborted</c> without a job, only after a verified cleanup and only when no call of
///   the writer was left without an answer.</item>
/// </list>
/// Nothing of it waits for a client that left (each step has its own limit, never the token of the request), and nothing is logged with the path, the
/// tenant or the content of the file: an outcome and nothing else.
/// </summary>
internal sealed partial class ImportUploadCleanup(IServiceScopeFactory scopes, TimeProvider timeProvider, ILogger<ImportUploadCleanup> logger)
{
    /// <summary>How long each step waits (the adjudication, the key, the holds, the cleanup, the record). SUPUESTO: each takes well under a second.</summary>
    public static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The outcomes of the abandonments, by status: what was put off or left for 9f-2c is what operations reviews.</summary>
    internal static readonly Counter<long> Outcomes = JornadaTelemetry.Meter.CreateCounter<long>(
        "imports.upload_cleanup",
        description: "Abandoned uploads of an import by outcome (verified, nothing_written, not_adjudicated, adjudication_uncertain, held, hold_unknown, "
            + "storage_failed, writer_in_doubt, record_uncertain); every outcome but the first three leaves the reference for ImportMaintenanceJob.");

    /// <summary>Abandons the upload <paramref name="uploadId"/>, whose file is at <paramref name="path"/>.</summary>
    /// <param name="store">The store the upload wrote to.</param>
    /// <param name="uploadId">The reservation.</param>
    /// <param name="path">The path of its file.</param>
    /// <param name="upload">The upload, already disposed; null when it never started.</param>
    /// <param name="key">The key this request reserved; null when it did not reserve one.</param>
    /// <param name="keyStartedAtUtc">The instant of that reservation of the key.</param>
    public async Task<ImportCleanupOutcome> AbandonAsync(
        IImportBlobStore store, Guid uploadId, string path, IImportBlobUpload? upload, Guid? key, DateTime keyStartedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(store);
        var outcome = await RunAsync(store, uploadId, path, upload, key, keyStartedAtUtc).ConfigureAwait(false);
        Outcomes.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, Status(outcome)));
        if (outcome is not (ImportCleanupOutcome.Verified or ImportCleanupOutcome.NothingWritten or ImportCleanupOutcome.NotAdjudicated))
        {
            LogLeftForMaintenance(logger, outcome);
        }

        return outcome;
    }

    private async Task<ImportCleanupOutcome> RunAsync(
        IImportBlobStore store, Guid uploadId, string path, IImportBlobUpload? upload, Guid? key, DateTime keyStartedAtUtc)
    {
        // (A) The adjudication.
        var adjudicated = await StepAsync(async (services, token) =>
            {
                var result = await services.GetRequiredService<IDispatcher>().Send(new AbortImportUploadCommand(uploadId), token).ConfigureAwait(false);
                return result.IsSuccess ? (bool?)result.Value : null;
            })
            .ConfigureAwait(false);
        if (adjudicated is not true)
        {
            return adjudicated is false ? ImportCleanupOutcome.NotAdjudicated : ImportCleanupOutcome.AdjudicationUncertain;
        }

        // The key of this request, still in progress (a compare-and-set: a confirmed key or another's is never released). One that is not released here is
        // freed by its lease.
        if (key is { } reservedKey)
        {
            await StepAsync(async (services, token) =>
                {
                    await services.GetRequiredService<IUploadIdempotencyKeys>().ReleaseAsync(reservedKey, keyStartedAtUtc, token).ConfigureAwait(false);
                    return (bool?)true;
                })
                .ConfigureAwait(false);
        }

        if (upload is not { SentAny: true })
        {
            return await RecordAsync(uploadId, ImportCleanupOutcome.NothingWritten).ConfigureAwait(false);
        }

        // The legal holds of the tenant (06 ENT-ImportJob: a file never validated has no scope of its own; with any hold, it waits), failing closed.
        var held = await StepAsync(async (services, token) =>
            {
                var tenant = services.GetRequiredService<ITenantContext>().TenantId;
                return tenant is { } id && services.GetService<ILegalHoldQueries>() is { } holds
                    ? await holds.HasAnyHoldAsync(id, token).ConfigureAwait(false)
                    : (bool?)null;
            })
            .ConfigureAwait(false);
        if (held is not false)
        {
            return held is true ? ImportCleanupOutcome.Held : ImportCleanupOutcome.HoldUnknown;
        }

        try
        {
            using var limit = new CancellationTokenSource(StepTimeout, timeProvider);
            await store.DeleteAsync(path, limit.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return ImportCleanupOutcome.StorageFailed;
        }

        // A call of the writer without an answer may still land after this verification: the path is clean now, but not recorded.
        return upload.InDoubt ? ImportCleanupOutcome.WriterInDoubt : await RecordAsync(uploadId, ImportCleanupOutcome.Verified).ConfigureAwait(false);
    }

    // (B) The record.
    private async Task<ImportCleanupOutcome> RecordAsync(Guid uploadId, ImportCleanupOutcome done)
    {
        var command = new RecordImportFileDeletedCommand(uploadId, NothingStored: done == ImportCleanupOutcome.NothingWritten);
        var recorded = await StepAsync(async (services, token) =>
            {
                var result = await services.GetRequiredService<IDispatcher>().Send(command, token).ConfigureAwait(false);
                return result.IsSuccess ? (bool?)result.Value : null;
            })
            .ConfigureAwait(false);
        return recorded is true ? done : ImportCleanupOutcome.RecordUncertain;
    }

    // A step in a scope of its own (its own unit of work and connection; the tenant of the flow is ambient) and with its own limit; null when it threw or
    // did not answer in time.
    private async Task<bool?> StepAsync(Func<IServiceProvider, CancellationToken, Task<bool?>> step)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            using var limit = new CancellationTokenSource(StepTimeout, timeProvider);
            return await step(scope.ServiceProvider, limit.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static string Status(ImportCleanupOutcome outcome) => outcome switch
    {
        ImportCleanupOutcome.Verified => "verified",
        ImportCleanupOutcome.NothingWritten => "nothing_written",
        ImportCleanupOutcome.NotAdjudicated => "not_adjudicated",
        ImportCleanupOutcome.AdjudicationUncertain => "adjudication_uncertain",
        ImportCleanupOutcome.Held => "held",
        ImportCleanupOutcome.HoldUnknown => "hold_unknown",
        ImportCleanupOutcome.StorageFailed => "storage_failed",
        ImportCleanupOutcome.WriterInDoubt => "writer_in_doubt",
        _ => "record_uncertain",
    };

    [LoggerMessage(EventId = 3911, Level = LogLevel.Warning, Message = "An abandoned upload of an import left its file for ImportMaintenanceJob ({Outcome}); its reference stays until a cleanup is verified (06 ENT-ImportJob, D28).")]
    private static partial void LogLeftForMaintenance(ILogger logger, ImportCleanupOutcome outcome);
}
