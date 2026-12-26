using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Organization.Importing;

/// <summary>How the take of the turn of a validation ended (<see cref="TakeImportValidationTurnCommand"/>).</summary>
internal enum ImportTurnOutcome
{
    /// <summary>A job in <c>Uploaded</c>, taken: now <c>Validating</c> with a new attempt.</summary>
    Taken,

    /// <summary>A validation whose attempt fell (its deadline passed without progress), taken back: a new attempt, its partial rows deleted.</summary>
    Retaken,

    /// <summary>Another import of the tenant is in progress, or another one waits since earlier: this one keeps waiting, without effects.</summary>
    NotItsTurn,

    /// <summary>The job does not wait for a validation (another tenant, finished, or a confirmation): nothing to do.</summary>
    NothingToDo,

    /// <summary>
    /// Its validation is in progress with an attempt whose deadline has not passed: a delivery repeated, or an attempt that fell without giving its turn up
    /// (a worker stopped, or the abandon that did not answer). It does not take it (never two validations of one job), nor counts a retake, and the job
    /// schedules itself for when that attempt falls (<see cref="ImportValidationTurn.RetakeAt"/>): a durable retake, bounded by the deadline observed, that
    /// reads everything again under the lock (review of #535, resolution of the owner 5056844821).
    /// </summary>
    InProgress,

    /// <summary>The attempts fell more times than the limit: the validation went to <c>Failed</c>, with its reason audited and an alert.</summary>
    RetriesExhausted,
}

/// <summary>The answer of the take: the outcome and, when taken, what the attempt validates.</summary>
/// <param name="Outcome">How the take ended.</param>
/// <param name="AttemptId">The attempt, when taken.</param>
/// <param name="Kind">The kind of import.</param>
/// <param name="BlobPath">The file.</param>
/// <param name="FileSha256">The SHA-256 of the version uploaded: the validation works on exactly that one.</param>
/// <param name="RetakeAt">With <see cref="ImportTurnOutcome.InProgress"/>: when the attempt in progress falls if it does not renew its progress (its last
/// progress plus the deadline of the phase), the instant the job is tried again.</param>
/// <param name="RetakeCount">When taken, the retakes of the job counting this one (0 for the first take).</param>
internal sealed record ImportValidationTurn(
    ImportTurnOutcome Outcome,
    Guid? AttemptId = null,
    string? Kind = null,
    string? BlobPath = null,
    byte[]? FileSha256 = null,
    DateTimeOffset? RetakeAt = null,
    int RetakeCount = 0)
{
    /// <summary>Whether this request holds the turn now.</summary>
    public bool Holds => Outcome is ImportTurnOutcome.Taken or ImportTurnOutcome.Retaken;
}

/// <summary>
/// Takes the turn of the tenant for the validation of an import (06 ENT-ImportJob, Turno por tenant, Orden de toma, Retomas acotadas and Validación
/// interrumpida; 05 §9.2; BLK-F1-009 part 9f-2b). In one transaction, under the lock <c>imports:{TenantId}</c>: checks that no import of the tenant is in
/// progress and that this one is the next by the order of the turn, and takes it with a compare-and-set that fixes a new <c>AttemptId</c> and
/// <c>LastProgressAtUtc</c>: <c>Uploaded</c> to <c>Validating</c> (with <c>RetakeCount</c> 0), or a fallen <c>Validating</c> (the same
/// <c>AttemptId</c> it found, with its deadline passed) taken back with <c>RetakeCount</c> + 1 and its partial rows deleted in the same transaction. A
/// retake past the limit does not take the turn: the validation goes to <c>Failed</c>. When the turn is another job's and none is in progress, it asks
/// for that job's validation in the same transaction (through the outbox).
/// </summary>
/// <param name="ImportId">The import.</param>
internal sealed record TakeImportValidationTurnCommand(Guid ImportId) : ICommand<ImportValidationTurn>;

/// <summary>
/// Writes a batch of rows of the validation (06: each write a compare-and-set on <c>Status = 'Validating' AND AttemptId = &lt;its own&gt;</c>, which
/// also renews <c>LastProgressAtUtc</c>). If the attempt no longer holds the turn (taken back by another), nothing is written: <see cref="ImportValidationRules.AttemptLost"/>.
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="AttemptId">The attempt that holds the turn.</param>
/// <param name="Rows">The rows.</param>
internal sealed record WriteImportRowsCommand(Guid ImportId, Guid AttemptId, IReadOnlyList<ImportRowDraft> Rows) : ICommand<int>;

/// <summary>
/// Ends a validation in <c>Validated</c> with its counts (a compare-and-set from <c>Validating</c> and the attempt), clears <c>AttemptId</c>, audits
/// <c>ImportValidated</c> and, under the lock of the tenant, asks for the validation of the next import that waits.
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="AttemptId">The attempt that holds the turn.</param>
/// <param name="TotalRows">The rows of data of the file.</param>
/// <param name="ValidRows">Those without errors.</param>
/// <param name="ErrorRows">Those with errors.</param>
internal sealed record CompleteImportValidationCommand(Guid ImportId, Guid AttemptId, int TotalRows, int ValidRows, int ErrorRows) : ICommand<bool>;

/// <summary>
/// Ends a validation in <c>Failed</c> (06 Transiciones: a file that cannot be read or a definitive error of validation, with zero rows applied, checked in
/// the same compare-and-set), in one transaction under the lock of the tenant (resolution of the owner 8073872451; part 9f-2b-2): the compare-and-set fixes
/// <c>FailureCode</c> with the status; its partial rows are deleted and no row stands for the whole file (row 1 is a real position of the file); it audits
/// <c>ImportValidationFailed</c> with the code and asks for the next import that waits. The counts stay at zero: a validation that did not end claims no
/// rows. The same file can be uploaded again (07 §1.11).
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="AttemptId">The attempt that holds the turn.</param>
/// <param name="FailureCode">Why: a code of <see cref="ImportFailureCodes"/>, never free text nor a value of the file.</param>
internal sealed record FailImportValidationCommand(Guid ImportId, Guid AttemptId, string FailureCode) : ICommand<bool>;

/// <summary>
/// Gives up the turn of an attempt that failed for a reason that may heal (Storage, SQL, the worker stopping): a compare-and-set that clears its
/// <c>LastProgressAtUtc</c>, so the attempt counts as fallen at once and the retry of the job takes it back (06, Retomas acotadas), instead of waiting for
/// the deadline. <c>SUPUESTO</c>: 06 counts a fallen attempt by its deadline; an attempt that knows it fell may declare it.
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="AttemptId">The attempt.</param>
internal sealed record AbandonImportValidationCommand(Guid ImportId, Guid AttemptId) : ICommand<bool>;

/// <summary>The words of the validation and its metric.</summary>
internal static class ImportValidationRules
{
    /// <summary>The code of a failure of the take: the lock of the tenant did not come in time (the job is retried).</summary>
    public const string LockNotGrantedCode = "ImportTurnLockNotGranted";

    /// <summary>The code of an attempt that no longer holds the turn: its writes and its transitions have no effect.</summary>
    public const string AttemptLostCode = "ImportAttemptLost";

    /// <summary>The reason of a validation whose attempts fell more times than the limit (06: <c>RetakeCount</c>).</summary>
    public const string RetriesExhaustedCode = ImportFailureCodes.RetriesExhausted;

    /// <summary>The outcomes of the validations by status; <c>retries_exhausted</c> is the alert to operations (06).</summary>
    internal static readonly Counter<long> Outcomes = JornadaTelemetry.Meter.CreateCounter<long>(
        "imports.validation",
        description: "Validations of imports by outcome (taken, retaken, not_its_turn, nothing_to_do, validated, failed, retries_exhausted, attempt_lost, "
            + "abandoned); retries_exhausted is an alert to operations.");

    public static Error LockNotGranted() =>
        Error.Conflict(LockNotGrantedCode, "El turno de las importaciones de la organización no se pudo tomar a tiempo.");

    public static Error AttemptLost() =>
        Error.Conflict(AttemptLostCode, "Este intento de validación ya no tiene el turno de la importación.");

    /// <summary>Counts an outcome.</summary>
    public static void Count(string status) => Outcomes.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, status));

    /// <summary>
    /// Asks, through the outbox of the transaction of the caller (under the lock of the tenant), for the validation of the import whose turn it is now, if
    /// there is one and none is in progress. A confirmation that waits is left to its own job (9g-3).
    /// </summary>
    /// <returns>The import whose validation was asked for, if any.</returns>
    public static async Task<Guid?> ReleaseAsync(
        OrganizationDbContext context, IOutbox outbox, DateTime nowUtc, TimeSpan phaseTimeout, CancellationToken cancellationToken)
    {
        var next = ImportTurn.Next(await ImportTurn.ReadAsync(context, cancellationToken).ConfigureAwait(false), nowUtc, phaseTimeout);

        // SUPUESTO: the admission of the confirmation exists since 9g-1 (POST /imports/{id}/commit), but its consumer, ImportCommitJob, arrives with 9g-3;
        // until then a confirmation chosen here is left for it and an admitted commit waits in Committing (only reachable where Imports:Enabled is on,
        // i.e. the tests).
        if (next is { IsValidation: true })
        {
            outbox.Add(new ImportValidationRequestedV1(next.Id));
            return next.Id;
        }

        return null;
    }
}

internal sealed partial class TakeImportValidationTurnHandler(
    OrganizationDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IOptions<ImportTurnOptions> options,
    ILogger<TakeImportValidationTurnHandler> logger)
    : ICommandHandler<TakeImportValidationTurnCommand, ImportValidationTurn>
{
    public async Task<Result<ImportValidationTurn>> Handle(TakeImportValidationTurnCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        var now = ImportClock.Now(timeProvider);
        var settings = options.Value;
        var jobs = await ImportTurn.ReadAsync(context, cancellationToken).ConfigureAwait(false);
        var mine = jobs.Find(job => job.Id == command.ImportId);

        // Not waiting for a validation: another tenant (row-level security), finished, or a confirmation.
        if (mine is not { IsValidation: true })
        {
            return Ended(ImportTurnOutcome.NothingToDo);
        }

        // Its validation in progress: never two validations of one job (06), but not a silent end either, since the attempt may have fallen without giving
        // its turn up; the job asks for a retry, which takes it back once its deadline passes.
        if (ImportTurn.IsInProgress(mine, now, settings.PhaseTimeout))
        {
            var expires = DateTime.SpecifyKind(mine.LastProgressAtUtc!.Value, DateTimeKind.Utc) + settings.PhaseTimeout;
            return new ImportValidationTurn(ImportTurnOutcome.InProgress, RetakeAt: new DateTimeOffset(expires));
        }

        var next = ImportTurn.Next(jobs, now, settings.PhaseTimeout);
        if (next is null)
        {
            // Another import of the tenant is in progress: its end asks for the next one.
            return Ended(ImportTurnOutcome.NotItsTurn);
        }

        if (next.Id != mine.Id)
        {
            // None in progress, and another waits since earlier: ask for its validation now, without waiting for ImportMaintenanceJob (06, SUPUESTO).
            if (next.IsValidation)
            {
                outbox.Add(new ImportValidationRequestedV1(next.Id));
            }

            return Ended(ImportTurnOutcome.NotItsTurn);
        }

        var job = await context.ImportJobs.AsNoTracking().Where(row => row.Id == mine.Id)
            .Select(static row => new { row.Kind, row.BlobPath, row.FileSha256, row.RetakeCount })
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var attempt = Guid.CreateVersion7(timeProvider.GetUtcNow());
        if (mine.Status == ImportVocabulary.Uploaded)
        {
            var taken = await context.ImportJobs
                .Where(row => row.Id == mine.Id && row.Status == ImportVocabulary.Uploaded)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, ImportVocabulary.Validating)
                        .SetProperty(row => row.AttemptId, attempt)
                        .SetProperty(row => row.LastProgressAtUtc, now)
                        .SetProperty(row => row.RetakeCount, (short)0)
                        .SetProperty(row => row.UpdatedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);
            return taken == 1
                ? Held(ImportTurnOutcome.Taken, attempt, job.Kind, job.BlobPath, job.FileSha256, 0)
                : Ended(ImportTurnOutcome.NotItsTurn);
        }

        // A fallen attempt (06, Retomas acotadas): the compare-and-set is on the attempt it found, with its deadline passed.
        var found = mine.AttemptId;
        var deadline = now - settings.PhaseTimeout;
        if (job.RetakeCount + 1 > settings.RetakeLimit)
        {
            var failed = await context.ImportJobs
                .Where(row => row.Id == mine.Id && row.Status == ImportVocabulary.Validating && row.AttemptId == found
                    && (row.LastProgressAtUtc == null || row.LastProgressAtUtc <= deadline) && row.AppliedRows == 0)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, ImportVocabulary.Failed)
                        .SetProperty(row => row.FailureCode, ImportFailureCodes.RetriesExhausted)
                        .SetProperty(row => row.AttemptId, (Guid?)null)
                        .SetProperty(row => row.LastProgressAtUtc, now)
                        .SetProperty(row => row.TotalRows, 0)
                        .SetProperty(row => row.ValidRows, 0)
                        .SetProperty(row => row.ErrorRows, 0)
                        .SetProperty(row => row.UpdatedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);
            if (failed != 1)
            {
                return Ended(ImportTurnOutcome.NotItsTurn);
            }

            await context.ImportJobRows.Where(row => row.ImportJobId == mine.Id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            await audit.RecordAsync(
                    new AuditRecord(OrganizationAudit.Actions.ImportValidationFailed, OrganizationAudit.Entities.ImportJob, mine.Id.ToString("D"))
                    {
                        Scope = new JsonObject { ["reason"] = ImportValidationRules.RetriesExhaustedCode },
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            await ImportValidationRules.ReleaseAsync(context, outbox, now, settings.PhaseTimeout, cancellationToken).ConfigureAwait(false);
            LogRetriesExhausted(logger, settings.RetakeLimit);
            return Ended(ImportTurnOutcome.RetriesExhausted);
        }

        var retaken = await context.ImportJobs
            .Where(row => row.Id == mine.Id && row.Status == ImportVocabulary.Validating && row.AttemptId == found
                && (row.LastProgressAtUtc == null || row.LastProgressAtUtc <= deadline))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.AttemptId, attempt)
                    .SetProperty(row => row.LastProgressAtUtc, now)
                    .SetProperty(row => row.RetakeCount, row => (short)(row.RetakeCount + 1))
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        if (retaken != 1)
        {
            return Ended(ImportTurnOutcome.NotItsTurn);
        }

        // 06, Validación interrumpida: the validation has no effects outside the job, so it starts again without the rows of the fallen attempt.
        await context.ImportJobRows.Where(row => row.ImportJobId == mine.Id).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Held(ImportTurnOutcome.Retaken, attempt, job.Kind, job.BlobPath, job.FileSha256, job.RetakeCount + 1);
    }

    private static ImportValidationTurn Ended(ImportTurnOutcome outcome) => new(outcome);

    private static ImportValidationTurn Held(ImportTurnOutcome outcome, Guid attempt, string kind, string blobPath, byte[] fileSha256, int retakes) =>
        new(outcome, attempt, kind, blobPath, fileSha256, RetakeCount: retakes);

    [LoggerMessage(EventId = 3912, Level = LogLevel.Warning, Message = "A validation of an import fell more than {Limit} times without progress: it went to Failed with the reason RetriesExhausted (06 ENT-ImportJob, Retomas acotadas).")]
    private static partial void LogRetriesExhausted(ILogger logger, int limit);
}

internal sealed class WriteImportRowsHandler(OrganizationDbContext context, TimeProvider timeProvider) : ICommandHandler<WriteImportRowsCommand, int>
{
    public async Task<Result<int>> Handle(WriteImportRowsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = ImportClock.Now(timeProvider);
        var renewed = await context.ImportJobs
            .Where(row => row.Id == command.ImportId && row.Status == ImportVocabulary.Validating && row.AttemptId == command.AttemptId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LastProgressAtUtc, now), cancellationToken)
            .ConfigureAwait(false);
        if (renewed != 1)
        {
            return ImportValidationRules.AttemptLost();
        }

        context.ImportJobRows.AddRange(command.Rows.Select(row => new ImportJobRow
        {
            ImportJobId = command.ImportId,
            RowNumber = row.RowNumber,
            Status = row.Status,
            BusinessKeySha256 = row.BusinessKeySha256,
            ErrorsJson = row.ErrorsJson,
        }));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return command.Rows.Count;
    }
}

internal sealed class CompleteImportValidationHandler(
    OrganizationDbContext context, ITenantContext tenantContext, IOutbox outbox, IAuditTrail audit, TimeProvider timeProvider, IOptions<ImportTurnOptions> options)
    : ICommandHandler<CompleteImportValidationCommand, bool>
{
    public async Task<Result<bool>> Handle(CompleteImportValidationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        var now = ImportClock.Now(timeProvider);
        var validated = await context.ImportJobs
            .Where(row => row.Id == command.ImportId && row.Status == ImportVocabulary.Validating && row.AttemptId == command.AttemptId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, ImportVocabulary.Validated)
                    .SetProperty(row => row.AttemptId, (Guid?)null)
                    .SetProperty(row => row.LastProgressAtUtc, now)
                    .SetProperty(row => row.TotalRows, command.TotalRows)
                    .SetProperty(row => row.ValidRows, command.ValidRows)
                    .SetProperty(row => row.ErrorRows, command.ErrorRows)
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        if (validated != 1)
        {
            return ImportValidationRules.AttemptLost();
        }

        await audit.RecordAsync(
                new AuditRecord(OrganizationAudit.Actions.ImportValidated, OrganizationAudit.Entities.ImportJob, command.ImportId.ToString("D"))
                {
                    Scope = new JsonObject { ["totalRows"] = command.TotalRows, ["validRows"] = command.ValidRows, ["errorRows"] = command.ErrorRows },
                },
                cancellationToken)
            .ConfigureAwait(false);
        await ImportValidationRules.ReleaseAsync(context, outbox, now, options.Value.PhaseTimeout, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class FailImportValidationHandler(
    OrganizationDbContext context, ITenantContext tenantContext, IOutbox outbox, IAuditTrail audit, TimeProvider timeProvider, IOptions<ImportTurnOptions> options)
    : ICommandHandler<FailImportValidationCommand, bool>
{
    public async Task<Result<bool>> Handle(FailImportValidationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // A closed list (resolution of the owner 8073872451): never free text, a diagnostic or a value of the file in the column.
        if (!ImportFailureCodes.IsKnown(command.FailureCode))
        {
            // Without the value: an exception may be logged.
            throw new ArgumentOutOfRangeException(nameof(command), "A failure code outside the closed list of the imports.");
        }

        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        // 06 Transiciones: Failed only with zero rows applied, checked in the transaction of the transition (a validation never applies one).
        var now = ImportClock.Now(timeProvider);
        var failed = await context.ImportJobs
            .Where(row => row.Id == command.ImportId && row.Status == ImportVocabulary.Validating && row.AttemptId == command.AttemptId && row.AppliedRows == 0)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, ImportVocabulary.Failed)
                    .SetProperty(row => row.FailureCode, command.FailureCode)
                    .SetProperty(row => row.AttemptId, (Guid?)null)
                    .SetProperty(row => row.LastProgressAtUtc, now)
                    .SetProperty(row => row.TotalRows, 0)
                    .SetProperty(row => row.ValidRows, 0)
                    .SetProperty(row => row.ErrorRows, 0)
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        if (failed != 1)
        {
            return ImportValidationRules.AttemptLost();
        }

        // The rows of the attempt go, and none stands for the whole file: the failure is in the job (FailureCode), not in an invented row.
        await context.ImportJobRows.Where(row => row.ImportJobId == command.ImportId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(
                new AuditRecord(OrganizationAudit.Actions.ImportValidationFailed, OrganizationAudit.Entities.ImportJob, command.ImportId.ToString("D"))
                {
                    Scope = new JsonObject { ["reason"] = command.FailureCode },
                },
                cancellationToken)
            .ConfigureAwait(false);
        await ImportValidationRules.ReleaseAsync(context, outbox, now, options.Value.PhaseTimeout, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

internal sealed class AbandonImportValidationHandler(OrganizationDbContext context) : ICommandHandler<AbandonImportValidationCommand, bool>
{
    public async Task<Result<bool>> Handle(AbandonImportValidationCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var abandoned = await context.ImportJobs
            .Where(row => row.Id == command.ImportId && row.Status == ImportVocabulary.Validating && row.AttemptId == command.AttemptId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LastProgressAtUtc, (DateTime?)null), cancellationToken)
            .ConfigureAwait(false);
        return abandoned == 1;
    }
}
