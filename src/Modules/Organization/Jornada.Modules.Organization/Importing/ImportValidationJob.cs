using System.Security.Cryptography;
using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Organization.Importing;

/// <summary>The jobs that validate the imports of a tenant (<see cref="ImportValidationJob"/>).</summary>
internal interface IImportValidationJobs
{
    /// <summary>Enqueues the validation of an import.</summary>
    /// <param name="tenant">The tenant of the import.</param>
    /// <param name="importId">The import.</param>
    void Enqueue(TenantId tenant, Guid importId);

    /// <summary>Schedules the validation of an import at an instant (durable: kept by Hangfire in SQL).</summary>
    /// <param name="tenant">The tenant of the import.</param>
    /// <param name="importId">The import.</param>
    /// <param name="at">When it runs.</param>
    void Schedule(TenantId tenant, Guid importId, DateTimeOffset at);
}

/// <summary>The jobs on Hangfire, in the queue <c>imports</c> (05 §9.2, 07 §1.7), each with its <see cref="TenantId"/> as argument (<c>TenantJobFilter</c>).</summary>
internal sealed class HangfireImportValidationJobs(IBackgroundJobClient client) : IImportValidationJobs
{
    public void Enqueue(TenantId tenant, Guid importId) =>
        client.Enqueue<ImportValidationJob>(JornadaQueues.Imports, job => job.RunAsync(tenant, importId, CancellationToken.None));

    public void Schedule(TenantId tenant, Guid importId, DateTimeOffset at) =>
        client.Schedule<ImportValidationJob>(JornadaQueues.Imports, job => job.RunAsync(tenant, importId, CancellationToken.None), at);
}

/// <summary>
/// Gives each validation asked for (<see cref="ImportValidationRequestedV1"/>: an upload, or the turn released to the next import) to the queue
/// <c>imports</c>. The job decides in SQL whether it is that import's turn, so a delivery repeated costs a job that ends without effects.
/// </summary>
internal sealed class ImportValidationRequestedConsumer(IImportValidationJobs jobs) : IIntegrationEventConsumer<ImportValidationRequestedV1>
{
    public Task HandleAsync(ImportValidationRequestedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        jobs.Enqueue(context.TenantId, integrationEvent.ImportJobId);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Validates an import (05 §9.2 <c>ImportValidationJob</c>; 06 ENT-ImportJob; RF-ADM-007; BLK-F1-009 part 9f-2b) in the queue <c>imports</c>, inside its
/// tenant (<c>TenantJobFilter</c>):
/// <list type="number">
///   <item>takes the turn of the tenant (<see cref="TakeImportValidationTurnCommand"/>), or ends without effects when it is not its turn;</item>
///   <item>reads the file of the job and checks that it is the version uploaded (<c>FileSha256</c>, 07 §1.11);</item>
///   <item>reads it with the reader of 9f-1 (<see cref="EmployeeImportReader"/>) and resolves its keys against the organization
///   (<see cref="ImportRowResolver"/>);</item>
///   <item>writes its rows to <c>org.ImportJobRow</c> in batches, each a compare-and-set on its attempt that renews its progress
///   (<see cref="WriteImportRowsCommand"/>);</item>
///   <item>ends in <c>Validated</c> with its counts (<see cref="CompleteImportValidationCommand"/>), or in <c>Failed</c> when the file cannot be read or
///   is not the one uploaded (<see cref="FailImportValidationCommand"/>), and the same transaction asks for the next import that waits.</item>
/// </list>
/// An attempt that loses the turn (taken back by another after its deadline) stops without effects. Any other failure (Storage, SQL, the worker stopping)
/// gives the turn up at once (<see cref="AbandonImportValidationCommand"/>) and the job schedules itself (durable) after a pause that grows with its
/// retakes; that run takes it back with one more <c>RetakeCount</c>, and past the limit the validation fails and the next one is asked for (06, Retomas
/// acotadas), whatever the limit configured. Hangfire retries only what could not give the turn up or schedule itself. Nothing of the file, its path or its rows is logged: outcomes and codes.
/// </summary>
internal sealed partial class ImportValidationJob(
    IDispatcher dispatcher,
    IServiceProvider services,
    IImportValidationJobs jobs,
    TimeProvider timeProvider,
    IOptions<ImportTurnOptions> options,
    ILogger<ImportValidationJob> logger)
{
    /// <summary>How long after the deadline of an attempt in progress the job tries again: room for the clocks of two instances (ADR-015).</summary>
    public static readonly TimeSpan RetakeMargin = TimeSpan.FromSeconds(5);

    /// <summary>How many times Hangfire retries a run that could not give its turn up or schedule itself (a backup: the take back is scheduled).</summary>
    public const int Retries = 3;

    /// <summary>The pause before the take back of an attempt that fell, by the retakes it already had (the last one repeats).</summary>
    public static readonly IReadOnlyList<TimeSpan> RetakeDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    /// <summary>How long giving up the turn may take.</summary>
    private static readonly TimeSpan AbandonTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Validates the import, if it is its turn.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="importId">The import.</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    /// <exception cref="ImportValidationNotFinishedException">The turn could not be taken, or the attempt failed and could not give its turn up: Hangfire retries it.</exception>
    [AutomaticRetry(Attempts = Retries, DelaysInSeconds = [60, 300, 900], ExceptOn = [typeof(JobWithoutTenantException)])]
    public async Task RunAsync(TenantId tenant, Guid importId, CancellationToken cancellationToken)
    {
        var taken = await dispatcher.Send(new TakeImportValidationTurnCommand(importId), cancellationToken).ConfigureAwait(false);
        if (taken.IsFailure)
        {
            throw new ImportValidationNotFinishedException($"The turn of the import could not be taken ({taken.Error!.Code}); Hangfire retries it.");
        }

        var turn = taken.Value!;
        ImportValidationRules.Count(Status(turn.Outcome));
        if (!turn.Holds)
        {
            LogNotTaken(logger, turn.Outcome);
            if (turn.Outcome == ImportTurnOutcome.InProgress)
            {
                // A delivery repeated or an attempt that fell without giving its turn up: never a silent end (the job would stay in Validating and the
                // turn of the tenant held). It schedules itself for when that attempt falls; then it reads everything again under the lock, and takes it
                // back only if the deadline passed, or schedules itself again if the attempt renewed it (resolution of the owner 5056844821). If the
                // schedule fails, the exception makes Hangfire retry. ImportMaintenanceJob (9f-2c) stays a gate of the power-on.
                jobs.Schedule(tenant, importId, turn.RetakeAt!.Value + RetakeMargin);
            }

            return;
        }

        var attempt = turn.AttemptId!.Value;
        try
        {
            await ValidateAsync(tenant, importId, attempt, turn, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The attempt fell: give its turn up at once and schedule the take back, which counts the retake or, past the limit, fails the validation
            // and asks for the next one, whatever the limit configured (review of #535: the retries of Hangfire alone end before the limit). If giving
            // the turn up or scheduling does not answer, Hangfire retries it: the retry meets it in progress and schedules itself for its deadline.
            var abandoned = await AbandonAsync(importId, attempt).ConfigureAwait(false);
            ImportValidationRules.Count("abandoned");
            LogAbandoned(logger, exception.GetType().Name, abandoned);
            if (!abandoned)
            {
                throw new ImportValidationNotFinishedException($"The validation of the import failed ({exception.GetType().Name}); Hangfire retries it.", exception);
            }

            jobs.Schedule(tenant, importId, timeProvider.GetUtcNow() + RetakeDelays[Math.Min(turn.RetakeCount, RetakeDelays.Count - 1)]);
        }
    }

    private async Task ValidateAsync(TenantId tenant, Guid importId, Guid attempt, ImportValidationTurn turn, CancellationToken cancellationToken)
    {
        if (!string.Equals(turn.Kind, "Employees", StringComparison.Ordinal))
        {
            // Only the workers have a reader (9f-1); the other kinds are refused by the upload (8 of comment 8066714140), so this is a defense.
            await FailAsync(importId, attempt, new ImportFileProblem("ImportKindNotSupported", "Este tipo de importación todavía no se puede validar."), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // SUPUESTO: without the container (Imports:ContainerUri) the worker cannot read the file: the attempt falls and is retried, as with Storage down.
        var store = services.GetService<IImportBlobStore>()
            ?? throw new InvalidOperationException("The worker has no container of the imports (Imports:ContainerUri).");
        byte[]? bytes;
        try
        {
            bytes = await store.ReadAsync(turn.BlobPath!, ImportVocabulary.MaxFileBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            await FailAsync(importId, attempt, new ImportFileProblem("ImportFileTooLarge", "El archivo pasa de 20 MB."), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (bytes is null)
        {
            await FailAsync(importId, attempt, new ImportFileProblem("ImportFileMissing", "El archivo de la importación ya no está: vuelve a subirlo."), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // The exact version (07 §1.11): the validation works on the file of FileSha256, never on another one written at the same path.
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), turn.FileSha256))
        {
            await FailAsync(
                    importId,
                    attempt,
                    new ImportFileProblem("ImportFileChanged", "El archivo guardado no es el que se subió: vuelve a subirlo."),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var keys = await dispatcher.Query(new ImportKeysQuery(), cancellationToken).ConfigureAwait(false);
        if (keys.IsFailure)
        {
            throw new InvalidOperationException($"The keys of the organization could not be read ({keys.Error!.Code}).");
        }

        var (file, problem) = EmployeeImportReader.Read(bytes, keys.Value!.Today);
        if (file is null)
        {
            await FailAsync(importId, attempt, problem!, cancellationToken).ConfigureAwait(false);
            return;
        }

        var rows = ImportRowResolver.Resolve(tenant, file, keys.Value);
        foreach (var batch in rows.Chunk(options.Value.RowsPerBatch))
        {
            var written = await dispatcher.Send(new WriteImportRowsCommand(importId, attempt, batch), cancellationToken).ConfigureAwait(false);
            if (Lost(written.Error))
            {
                return;
            }

            if (written.IsFailure)
            {
                throw new InvalidOperationException($"The rows of the import could not be written ({written.Error!.Code}).");
            }
        }

        var valid = rows.Count(static row => row.Status == ImportVocabulary.ValidRow);
        var completed = await dispatcher.Send(new CompleteImportValidationCommand(importId, attempt, rows.Count, valid, rows.Count - valid), cancellationToken)
            .ConfigureAwait(false);
        if (Lost(completed.Error))
        {
            return;
        }

        if (completed.IsFailure)
        {
            throw new InvalidOperationException($"The validation of the import could not be completed ({completed.Error!.Code}).");
        }

        ImportValidationRules.Count("validated");
        LogValidated(logger, rows.Count, valid, rows.Count - valid);
    }

    private async Task FailAsync(Guid importId, Guid attempt, ImportFileProblem problem, CancellationToken cancellationToken)
    {
        var failed = await dispatcher.Send(new FailImportValidationCommand(importId, attempt, problem), cancellationToken).ConfigureAwait(false);
        if (Lost(failed.Error))
        {
            return;
        }

        if (failed.IsFailure)
        {
            throw new InvalidOperationException($"The failure of the validation could not be recorded ({failed.Error!.Code}).");
        }

        ImportValidationRules.Count("failed");
        LogFailed(logger, problem.Code);
    }

    // The attempt no longer holds the turn: another took it back after its deadline. Nothing was written; it ends without effects.
    private bool Lost(Error? error)
    {
        if (error?.Code != ImportValidationRules.AttemptLostCode)
        {
            return false;
        }

        ImportValidationRules.Count("attempt_lost");
        LogAttemptLost(logger);
        return true;
    }

    private async Task<bool> AbandonAsync(Guid importId, Guid attempt)
    {
        try
        {
            using var limit = new CancellationTokenSource(AbandonTimeout, timeProvider);
            var result = await dispatcher.Send(new AbandonImportValidationCommand(importId, attempt), limit.Token).ConfigureAwait(false);
            return result.IsSuccess && result.Value;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static string Status(ImportTurnOutcome outcome) => outcome switch
    {
        ImportTurnOutcome.Taken => "taken",
        ImportTurnOutcome.Retaken => "retaken",
        ImportTurnOutcome.NotItsTurn => "not_its_turn",
        ImportTurnOutcome.RetriesExhausted => "retries_exhausted",
        ImportTurnOutcome.InProgress => "in_progress",
        _ => "nothing_to_do",
    };

    [LoggerMessage(EventId = 3913, Level = LogLevel.Information, Message = "Validation of an import not taken: {Outcome}.")]
    private static partial void LogNotTaken(ILogger logger, ImportTurnOutcome outcome);

    [LoggerMessage(EventId = 3914, Level = LogLevel.Information, Message = "Validation of an import ended in Validated: {TotalRows} rows, {ValidRows} valid, {ErrorRows} with errors.")]
    private static partial void LogValidated(ILogger logger, int totalRows, int validRows, int errorRows);

    [LoggerMessage(EventId = 3915, Level = LogLevel.Information, Message = "Validation of an import ended in Failed: {Code}.")]
    private static partial void LogFailed(ILogger logger, string code);

    [LoggerMessage(EventId = 3916, Level = LogLevel.Information, Message = "An attempt of validation of an import lost its turn to another and stopped without effects.")]
    private static partial void LogAttemptLost(ILogger logger);

    [LoggerMessage(EventId = 3917, Level = LogLevel.Warning, Message = "An attempt of validation of an import failed ({ExceptionType}); its turn given up: {Abandoned}. Hangfire retries it.")]
    private static partial void LogAbandoned(ILogger logger, string exceptionType, bool abandoned);
}

/// <summary>A validation of an import did not finish (the turn could not be taken, or its attempt failed): the job is retried.</summary>
internal sealed class ImportValidationNotFinishedException : Exception
{
    public ImportValidationNotFinishedException(string message)
        : base(message)
    {
    }

    public ImportValidationNotFinishedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
