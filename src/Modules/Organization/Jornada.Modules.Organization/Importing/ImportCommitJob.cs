using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Organization.Importing;

/// <summary>The jobs that confirm the imports of a tenant (<see cref="ImportCommitJob"/>).</summary>
internal interface IImportCommitJobs
{
    /// <summary>Enqueues the confirmation of an import.</summary>
    /// <param name="tenant">The tenant of the import.</param>
    /// <param name="importId">The import.</param>
    void Enqueue(TenantId tenant, Guid importId);

    /// <summary>Schedules the confirmation of an import at an instant (durable: kept by Hangfire in SQL).</summary>
    /// <param name="tenant">The tenant of the import.</param>
    /// <param name="importId">The import.</param>
    /// <param name="at">When it runs.</param>
    void Schedule(TenantId tenant, Guid importId, DateTimeOffset at);
}

/// <summary>The jobs on Hangfire, in the queue <c>imports</c> (05 §9.2, 07 §1.7), each with its <see cref="TenantId"/> as argument (<c>TenantJobFilter</c>).</summary>
internal sealed class HangfireImportCommitJobs(IBackgroundJobClient client) : IImportCommitJobs
{
    public void Enqueue(TenantId tenant, Guid importId) =>
        client.Enqueue<ImportCommitJob>(JornadaQueues.Imports, job => job.RunAsync(tenant, importId, CancellationToken.None));

    public void Schedule(TenantId tenant, Guid importId, DateTimeOffset at) =>
        client.Schedule<ImportCommitJob>(JornadaQueues.Imports, job => job.RunAsync(tenant, importId, CancellationToken.None), at);
}

/// <summary>
/// Gives each confirmation asked for (<see cref="ImportCommitRequestedV1"/>: an admission, a resumption, or the turn released to the next import) to the
/// queue <c>imports</c>. The job decides in SQL whether it is that import's turn, so a delivery repeated costs a job that ends without effects.
/// </summary>
internal sealed class ImportCommitRequestedConsumer(IImportCommitJobs jobs) : IIntegrationEventConsumer<ImportCommitRequestedV1>
{
    public Task HandleAsync(ImportCommitRequestedV1 integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(context);
        jobs.Enqueue(context.TenantId, integrationEvent.ImportJobId);
        return Task.CompletedTask;
    }
}

/// <summary>
/// The consumer of the confirmation of an import (05 §9.2 <c>ImportCommitJob</c>; 06 ENT-ImportJob; RF-ADM-007; BLK-F1-009 part 9g-3a) in the queue
/// <c>imports</c>, inside its tenant (<c>TenantJobFilter</c>, which fixes its <c>SESSION_CONTEXT</c>):
/// <list type="number">
///   <item>takes the turn of the tenant by the order of 06 (<see cref="TakeImportCommitTurnCommand"/>), or ends without effects when it is not its turn;
///   a take back past the limit halts the confirmation with <c>RetriesExhausted</c> instead;</item>
///   <item><b>in this cut</b>, applies no row: the application (the revalidation of the author, the file and the rows; <c>ValidOnly</c> and
///   <c>AllOrNothing</c>; the conflict of keys; the reconciliation; <c>Committed</c> with its <c>ImportReceipt</c>; and <c>Failed</c> with the proof of
///   zero effects) is part 9g-3b. The attempt halts the confirmation with <see cref="ImportHaltReasons.ApplyNotAvailable"/>
///   (<see cref="HaltImportCommitCommand"/>), which keeps everything, lets the turn go and asks for the next import. It never reaches <c>Committed</c>
///   nor <c>Failed</c>.</item>
/// </list>
/// An attempt that loses the turn stops without effects. Any other failure gives the turn up at once (<see cref="AbandonImportCommitCommand"/>) and the job
/// schedules its take back after the same pauses as the validation; past the limit the take halts it. Hangfire retries only what could not give the turn up
/// or schedule itself. Nothing of the file, its path or its rows is logged: outcomes, reasons and types.
/// </summary>
internal sealed partial class ImportCommitJob(IDispatcher dispatcher, IImportCommitJobs jobs, TimeProvider timeProvider, ILogger<ImportCommitJob> logger)
{
    /// <summary>How long giving up the turn may take.</summary>
    private static readonly TimeSpan AbandonTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Confirms the import, if it is its turn.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="importId">The import.</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    /// <exception cref="ImportCommitNotFinishedException">The turn could not be taken, or the attempt failed and could not give its turn up: Hangfire retries it.</exception>
    [AutomaticRetry(Attempts = ImportValidationJob.Retries, DelaysInSeconds = [60, 300, 900], ExceptOn = [typeof(JobWithoutTenantException)])]
    public async Task RunAsync(TenantId tenant, Guid importId, CancellationToken cancellationToken)
    {
        var taken = await dispatcher.Send(new TakeImportCommitTurnCommand(importId), cancellationToken).ConfigureAwait(false);
        if (taken.IsFailure)
        {
            throw new ImportCommitNotFinishedException($"The turn of the confirmation could not be taken ({taken.Error!.Code}); Hangfire retries it.");
        }

        var turn = taken.Value!;
        ImportCommitTurnRules.Count(Status(turn.Outcome));
        if (!turn.Holds)
        {
            LogNotTaken(logger, turn.Outcome);
            if (turn.Outcome == ImportCommitTurnOutcome.InProgress)
            {
                // As the validation: a delivery repeated or an attempt that fell without giving its turn up; it schedules itself for when that attempt
                // falls and reads everything again under the lock then. If the schedule fails, the exception makes Hangfire retry.
                jobs.Schedule(tenant, importId, turn.RetakeAt!.Value + ImportValidationJob.RetakeMargin);
            }

            return;
        }

        var attempt = turn.AttemptId!.Value;
        try
        {
            await CommitAsync(importId, attempt, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var abandoned = await AbandonAsync(importId, attempt).ConfigureAwait(false);
            ImportCommitTurnRules.Count("abandoned");
            LogAbandoned(logger, exception.GetType().Name, abandoned);
            if (!abandoned)
            {
                throw new ImportCommitNotFinishedException($"The confirmation of the import failed ({exception.GetType().Name}); Hangfire retries it.", exception);
            }

            var delays = ImportValidationJob.RetakeDelays;
            jobs.Schedule(tenant, importId, timeProvider.GetUtcNow() + delays[Math.Min(turn.RetakeCount, delays.Count - 1)]);
        }
    }

    private async Task CommitAsync(Guid importId, Guid attempt, CancellationToken cancellationToken)
    {
        // SUPUESTO (part 9g-3a): the application of the rows is part 9g-3b. Until then the attempt applies nothing and halts the confirmation with a reason
        // of the closed list, never inventing a state: no Committed without its effects and no Failed without the proof of zero effects (06; resolution of
        // the owner 8093441960, condition 2).
        var halted = await dispatcher.Send(new HaltImportCommitCommand(importId, attempt, ImportHaltReasons.ApplyNotAvailable), cancellationToken)
            .ConfigureAwait(false);
        if (halted.Error?.Code == ImportValidationRules.AttemptLostCode)
        {
            // Another took it back after its deadline: nothing was written.
            ImportCommitTurnRules.Count("attempt_lost");
            LogAttemptLost(logger);
            return;
        }

        if (halted.IsFailure)
        {
            throw new InvalidOperationException($"The confirmation of the import could not be halted ({halted.Error!.Code}).");
        }

        LogHalted(logger, ImportHaltReasons.ApplyNotAvailable);
    }

    private async Task<bool> AbandonAsync(Guid importId, Guid attempt)
    {
        try
        {
            using var limit = new CancellationTokenSource(AbandonTimeout, timeProvider);
            var result = await dispatcher.Send(new AbandonImportCommitCommand(importId, attempt), limit.Token).ConfigureAwait(false);
            return result.IsSuccess && result.Value;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static string Status(ImportCommitTurnOutcome outcome) => outcome switch
    {
        ImportCommitTurnOutcome.Taken => "taken",
        ImportCommitTurnOutcome.Retaken => "retaken",
        ImportCommitTurnOutcome.NotItsTurn => "not_its_turn",
        ImportCommitTurnOutcome.InProgress => "in_progress",
        ImportCommitTurnOutcome.Halted => "retries_exhausted",
        _ => "nothing_to_do",
    };

    [LoggerMessage(EventId = 3923, Level = LogLevel.Information, Message = "Confirmation of an import not taken: {Outcome}.")]
    private static partial void LogNotTaken(ILogger logger, ImportCommitTurnOutcome outcome);

    [LoggerMessage(EventId = 3924, Level = LogLevel.Warning, Message = "A confirmation of an import halted in Committing: {Reason}. It waits for a resumption (06 ENT-ImportJob, Detención en Committing).")]
    private static partial void LogHalted(ILogger logger, string reason);

    [LoggerMessage(EventId = 3925, Level = LogLevel.Information, Message = "An attempt of confirmation of an import lost its turn to another and stopped without effects.")]
    private static partial void LogAttemptLost(ILogger logger);

    [LoggerMessage(EventId = 3926, Level = LogLevel.Warning, Message = "An attempt of confirmation of an import failed ({ExceptionType}); its turn given up: {Abandoned}. Hangfire retries it.")]
    private static partial void LogAbandoned(ILogger logger, string exceptionType, bool abandoned);
}

/// <summary>A confirmation of an import did not finish (the turn could not be taken, or its attempt failed and could not give its turn up): the job is retried.</summary>
internal sealed class ImportCommitNotFinishedException : Exception
{
    public ImportCommitNotFinishedException(string message)
        : base(message)
    {
    }

    public ImportCommitNotFinishedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
