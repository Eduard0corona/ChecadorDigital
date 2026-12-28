using System.Security.Cryptography;
using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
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
/// The consumer of the confirmation of an import (05 §9.2 <c>ImportCommitJob</c>; 06 ENT-ImportJob; RF-ADM-007; BLK-F1-009 parts 9g-3a and 9g-3b-1) in
/// the queue <c>imports</c>, inside its tenant (<c>TenantJobFilter</c>, which fixes its <c>SESSION_CONTEXT</c>):
/// <list type="number">
///   <item>takes the turn of the tenant by the order of 06 (<see cref="TakeImportCommitTurnCommand"/>), or ends without effects when it is not its turn;
///   a take back past the limit halts the confirmation with <c>RetriesExhausted</c> instead;</item>
///   <item>revalidates (06, Confirmación y reanudación; <see cref="ReadImportCommitQuery"/>): the agreement of the tenant, who confirms (an active member
///   with <c>Organization.Manage</c>, and their scope), the file against <c>FileSha256</c>, and each pending row against the organization now, with its
///   key recomputed by <c>import-key/v1</c> and compared, never rewritten (resolution of the owner 8073872451);</item>
///   <item>applies the registrations: in <c>ValidOnly</c> each row in its transaction (<see cref="ApplyImportRowCommand"/>), in <c>AllOrNothing</c> every
///   row in one (<see cref="ApplyAllImportRowsCommand"/>), each a compare-and-set on its attempt, with the conflict of keys of 06 (<c>Isolated</c>);</item>
///   <item>closes (<see cref="CloseImportCommitCommand"/>): reconciled, <c>Committed</c> with its <c>ImportReceipt</c>; otherwise halted with a reason of
///   the closed list. <b>Never <c>Failed</c> in this cut</b>: the proof of zero effects of the resolution 8093441960 (condition 2) is part 9g-3b-2, so a
///   definitive failure halts (06: "si la comprobación no pasa o no se puede hacer, queda detenida"). An update, a direct manager and another kind halt
///   with <see cref="ImportHaltReasons.ApplyNotAvailable"/> before any effect.</item>
/// </list>
/// An attempt that loses the turn stops without effects. Any other failure gives the turn up at once (<see cref="AbandonImportCommitCommand"/>) and the job
/// schedules its take back after the same pauses as the validation; past the limit the take halts it. Hangfire retries only what could not give the turn up
/// or schedule itself. Nothing of the file, its path or its rows is logged: outcomes, reasons and types.
/// </summary>
internal sealed partial class ImportCommitJob(
    IDispatcher dispatcher, IServiceProvider services, IImportCommitJobs jobs, TimeProvider timeProvider, ILogger<ImportCommitJob> logger)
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
            await CommitAsync(tenant, importId, attempt, cancellationToken).ConfigureAwait(false);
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

    private async Task CommitAsync(TenantId tenant, Guid importId, Guid attempt, CancellationToken cancellationToken)
    {
        // 06, Confirmación y reanudación: at each take, the authorization of who confirms, the file, the rows and the effects already applied.
        var read = await dispatcher.Query(new ReadImportCommitQuery(importId, attempt), cancellationToken).ConfigureAwait(false);
        if (Lost(read.Error))
        {
            return;
        }

        if (read.IsFailure)
        {
            throw new InvalidOperationException($"The confirmation of the import could not be read ({read.Error!.Code}).");
        }

        var subject = read.Value!;
        var refusal = !subject.Enabled || !string.Equals(subject.Kind, "Employees", StringComparison.Ordinal) ? ImportHaltReasons.ApplyNotAvailable
            : !subject.DpaAccepted ? ImportHaltReasons.DpaNotAccepted
            : subject.Scope is null ? ImportHaltReasons.AuthorNotAllowed
            : null;
        if (refusal is not null)
        {
            await HaltAsync(importId, attempt, refusal, cancellationToken).ConfigureAwait(false);
            return;
        }

        // 06, Confirmación y reanudación: at every take (a first take, a resumption or a take back; also with AppliedRows = 0, owner resolution 8115711330),
        // the same reconciliation as before closing, before any row more; if it does not square, it applies none and halts again.
        var reconciled = await dispatcher.Send(new ReconcileImportCommitCommand(importId, attempt), cancellationToken).ConfigureAwait(false);
        if (Lost(reconciled.Error))
        {
            return;
        }

        if (reconciled.IsFailure)
        {
            throw new InvalidOperationException($"The effects of the import could not be reconciled ({reconciled.Error!.Code}).");
        }

        if (reconciled.Value!.Outcome == ImportApplyOutcome.Halted)
        {
            Report(reconciled.Value);
            return;
        }

        var pending = subject.Rows.Where(static row => row.Status is ImportVocabulary.ValidRow or ImportVocabulary.IsolatedRow).ToList();
        IReadOnlyList<ImportUnit>? units = null;
        if (pending.Count > 0)
        {
            var plan = await PlanAsync(tenant, subject, pending, cancellationToken).ConfigureAwait(false);
            units = plan.Units;
            if (plan.Halt is { } halt)
            {
                // Before any effect of this attempt: a file that is not the one validated (which fails without effects, P-11), or a row this cut cannot
                // apply.
                await HaltAsync(importId, attempt, halt, cancellationToken, plan.Failure).ConfigureAwait(false);
                return;
            }

            var applied = subject.IsAllOrNothing
                ? await ApplyAllAsync(importId, attempt, subject, plan, cancellationToken).ConfigureAwait(false)
                : await ApplyEachAsync(importId, attempt, subject, plan, cancellationToken).ConfigureAwait(false);
            if (!applied)
            {
                return;
            }
        }

        var closed = await dispatcher.Send(new CloseImportCommitCommand(importId, attempt, units), cancellationToken).ConfigureAwait(false);
        if (Lost(closed.Error))
        {
            return;
        }

        if (closed.IsFailure)
        {
            throw new InvalidOperationException($"The confirmation of the import could not be closed ({closed.Error!.Code}).");
        }

        Report(closed.Value!);
    }

    // The rows to apply, read again from the file of FileSha256 and resolved against the organization now (06: "las filas (los datos de negocio de cada
    // una contra los vigentes)"), with the key recomputed by import-key/v1 and compared, never rewritten (resolution of the owner 8073872451).
    private async Task<ImportCommitPlan> PlanAsync(
        TenantId tenant, ImportCommitSubject subject, IReadOnlyList<ImportCommitRow> pending, CancellationToken cancellationToken)
    {
        // SUPUESTO: without the container (Imports:ContainerUri) the worker cannot read the file: the attempt falls and is retried, as with Storage down.
        var store = services.GetService<IImportBlobStore>()
            ?? throw new InvalidOperationException("The worker has no container of the imports (Imports:ContainerUri).");
        byte[]? bytes;
        try
        {
            bytes = await store.ReadAsync(subject.BlobPath, ImportVocabulary.MaxFileBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            // Not read whole: no demonstrated failure of the file, so it halts even without effects (P-11, owner technical precision 8146996277 on #570).
            return ImportCommitPlan.Halted(ImportHaltReasons.FileNotVerified);
        }

        // P-11, only for a demonstrated failure of the file: the store answers null only when the expected blob is not found (a denied access, a timeout or a
        // missing container throws, and the attempt is retried), and a different SHA-256 after a whole read is a changed file.
        if (bytes is null)
        {
            return ImportCommitPlan.Halted(ImportHaltReasons.FileNotVerified, ImportFailureCodes.FileMissing);
        }

        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), subject.FileSha256))
        {
            return ImportCommitPlan.Halted(ImportHaltReasons.FileNotVerified, ImportFailureCodes.FileChanged);
        }

        var keys = await dispatcher.Query(new ImportKeysQuery(), cancellationToken).ConfigureAwait(false);
        if (keys.IsFailure)
        {
            throw new InvalidOperationException($"The keys of the organization could not be read ({keys.Error!.Code}).");
        }

        var (file, _) = EmployeeImportReader.Read(bytes, keys.Value!.Today);
        if (file is null)
        {
            return ImportCommitPlan.Halted(ImportHaltReasons.FileNotVerified);
        }

        var drafts = ImportRowResolver.Resolve(tenant, file, keys.Value);
        var byNumber = new Dictionary<int, (EmployeeImportRow Row, ImportRowDraft Draft)>();
        for (var index = 0; index < file.Rows.Count; index++)
        {
            byNumber[file.Rows[index].RowNumber] = (file.Rows[index], drafts[index]);
        }

        var works = new List<ImportRowWork>();
        var refusals = new List<ImportRowRefusal>();
        var unsupported = false;
        foreach (var row in pending)
        {
            if (!byNumber.TryGetValue(row.RowNumber, out var fresh))
            {
                // The same bytes give the same rows: a row the validation wrote and the file does not have, with the right hash, is an inconsistency of the
                // evidence or of the reader, never a changed file; it halts even without effects (P-11, precision 8146996277).
                return ImportCommitPlan.Halted(ImportHaltReasons.FileNotVerified);
            }

            if (fresh.Draft.Status != ImportVocabulary.ValidRow)
            {
                refusals.Add(new ImportRowRefusal(row.RowNumber, fresh.Draft.ErrorsJson!, row.BusinessKeySha256));
                continue;
            }

            if (row.BusinessKeySha256 is not { } validated || fresh.Draft.BusinessKeySha256 is not { } recomputed
                || !CryptographicOperations.FixedTimeEquals(validated, recomputed))
            {
                refusals.Add(new ImportRowRefusal(row.RowNumber, ImportApplyRules.KeyChangedErrors, row.BusinessKeySha256));
                continue;
            }

            var draft = ImportRowResolver.Draft(fresh.Row, keys.Value)
                ?? throw new InvalidOperationException("A row left valid by the resolver did not resolve its keys.");

            // SUPUESTO (9g-3b-1): a row that names a direct manager, or whose number already has a relation in force in the employer (an update, 06), is
            // not applied by this cut: the job halts before any effect instead of dropping a value of the row (PREGUNTA ABIERTA of §22).
            var employer = draft.Employment!.EmployerId!.Value;
            unsupported |= fresh.Row.ManagerEmployeeNumber is not null
                || (keys.Value.NumbersInForce.TryGetValue(employer, out var numbers) && numbers.Contains(draft.Employment.EmployeeNumber!));
            works.Add(new ImportRowWork(row.RowNumber, validated, draft));
        }

        return unsupported ? ImportCommitPlan.Halted(ImportHaltReasons.ApplyNotAvailable) : new ImportCommitPlan(works, refusals, null, Units: Units(file, keys.Value));
    }

    // The units every row of the file names, resolved now, for the authority at the frontier of the failure (owner technical review 8149211257 on #574):
    // null when a row does not resolve its employer and work site, so that authority is not demonstrable over it (it halts, never inferred).
    private static IReadOnlyList<ImportUnit>? Units(EmployeeImportFile file, ImportKeys keys)
    {
        var units = new HashSet<ImportUnit>();
        foreach (var row in file.Rows)
        {
            if (ImportRowResolver.Draft(row, keys) is not { Employment.EmployerId: { } employer, Assignment.WorkSiteId: { } site } draft)
            {
                return null;
            }

            units.Add(new ImportUnit(employer, site, draft.Assignment.DepartmentId));
        }

        return [.. units];
    }

    // ValidOnly (06): each row in its own transaction; a row that stops being valid stays as an error and the job goes on.
    private async Task<bool> ApplyEachAsync(Guid importId, Guid attempt, ImportCommitSubject subject, ImportCommitPlan plan, CancellationToken cancellationToken)
    {
        if (plan.Refusals.Count > 0 && !await RefuseAsync(importId, attempt, subject, plan.Refusals, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        foreach (var row in plan.Works)
        {
            var applied = await dispatcher.Send(
                    new ApplyImportRowCommand(importId, attempt, subject.Kind, subject.AdmissionSequence, subject.Author, subject.Scope!, row), cancellationToken)
                .ConfigureAwait(false);
            if (Lost(applied.Error))
            {
                return false;
            }

            if (applied.IsSuccess)
            {
                continue;
            }

            if (ImportApplyRules.HaltOf(applied.Error!) is { } halt)
            {
                await HaltAsync(importId, attempt, halt, cancellationToken).ConfigureAwait(false);
                return false;
            }

            if (!await RefuseAsync(importId, attempt, subject, [new ImportRowRefusal(row.RowNumber, ImportRowResolver.ErrorsJson(applied.Error!))], cancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    // AllOrNothing (06): every row in one transaction, or none.
    private async Task<bool> ApplyAllAsync(Guid importId, Guid attempt, ImportCommitSubject subject, ImportCommitPlan plan, CancellationToken cancellationToken)
    {
        Result<ImportApplyStep> applied;
        try
        {
            applied = await dispatcher.Send(
                    new ApplyAllImportRowsCommand(
                        importId, attempt, subject.Kind, subject.AdmissionSequence, subject.Author, subject.Scope!, plan.Works, plan.Refusals, plan.Units),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ImportRowRefusedException refused)
        {
            // Nothing applied (the transaction rolled back): the row stays as an error and no row applies.
            if (ImportApplyRules.HaltOf(refused.Refusal!) is { } halt)
            {
                await HaltAsync(importId, attempt, halt, cancellationToken).ConfigureAwait(false);
                return false;
            }

            var marked = await dispatcher.Send(
                    new RefuseImportRowsCommand(
                        importId,
                        attempt,
                        subject.Kind,
                        subject.AdmissionSequence,
                        [.. plan.Refusals, new ImportRowRefusal(refused.RowNumber, ImportRowResolver.ErrorsJson(refused.Refusal!))],
                        ImportHaltReasons.RowsNotValid,
                        plan.Units),
                    cancellationToken)
                .ConfigureAwait(false);
            if (!Lost(marked.Error))
            {
                Report(marked.IsSuccess ? marked.Value! : throw new InvalidOperationException($"The rows could not be refused ({marked.Error!.Code})."));
            }

            return false;
        }

        if (Lost(applied.Error))
        {
            return false;
        }

        if (applied.IsFailure)
        {
            throw new InvalidOperationException($"The rows of the import could not be applied ({applied.Error!.Code}).");
        }

        Report(applied.Value!);
        return applied.Value!.Outcome == ImportApplyOutcome.Applied;
    }

    private async Task<bool> RefuseAsync(
        Guid importId, Guid attempt, ImportCommitSubject subject, IReadOnlyList<ImportRowRefusal> refusals, CancellationToken cancellationToken)
    {
        var refused = await dispatcher.Send(new RefuseImportRowsCommand(importId, attempt, subject.Kind, subject.AdmissionSequence, refusals), cancellationToken)
            .ConfigureAwait(false);
        if (Lost(refused.Error))
        {
            return false;
        }

        return refused.IsSuccess ? true : throw new InvalidOperationException($"The rows could not be refused ({refused.Error!.Code}).");
    }

    private async Task HaltAsync(Guid importId, Guid attempt, string reason, CancellationToken cancellationToken, string? failure = null)
    {
        var halted = await dispatcher.Send(new HaltImportCommitCommand(importId, attempt, reason, failure), cancellationToken).ConfigureAwait(false);
        if (Lost(halted.Error))
        {
            return;
        }

        if (halted.IsFailure)
        {
            throw new InvalidOperationException($"The confirmation of the import could not be halted ({halted.Error!.Code}).");
        }

        // A failure of the file proven without effects ended in Failed (P-11): the alert of a failure, with its code, never "halted"; a halt names the
        // reason really written, which a block of policy or of authority at the frontier of the failure may change (MINOR 5073452139 on #574).
        if (halted.Value.End == ImportCommitEnd.Failed)
        {
            LogFailed(logger, halted.Value.Reason);
        }
        else
        {
            LogHalted(logger, halted.Value.Reason);
        }
    }

    private void Report(ImportApplyStep step)
    {
        if (step.Outcome == ImportApplyOutcome.Halted)
        {
            LogHalted(logger, step.HaltReason!);
        }
        else if (step.Outcome == ImportApplyOutcome.Committed)
        {
            LogCommitted(logger);
        }
        else if (step.Outcome == ImportApplyOutcome.Failed)
        {
            LogFailed(logger, step.HaltReason!);
        }
    }

    // Another took it back after its deadline: nothing was written by this step.
    private bool Lost(Error? error)
    {
        if (error?.Code != ImportValidationRules.AttemptLostCode)
        {
            return false;
        }

        ImportCommitTurnRules.Count("attempt_lost");
        LogAttemptLost(logger);
        return true;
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

    [LoggerMessage(EventId = 3927, Level = LogLevel.Information, Message = "A confirmation of an import ended in Committed with its receipt.")]
    private static partial void LogCommitted(ILogger logger);

    [LoggerMessage(EventId = 3928, Level = LogLevel.Warning, Message = "A confirmation of an import ended in Failed without effects: {Reason} (06 ENT-ImportJob, Fallo de la confirmación).")]
    private static partial void LogFailed(ILogger logger, string reason);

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

/// <summary>What an attempt applies: the rows to register, the rows that no longer pass the revalidation, or the halt that stops it before any effect.</summary>
/// <param name="Works">The rows to register, in the order of the file.</param>
/// <param name="Refusals">The rows that are no longer valid.</param>
/// <param name="Halt">The halt before any effect, if any.</param>
internal sealed record ImportCommitPlan(
    IReadOnlyList<ImportRowWork> Works, IReadOnlyList<ImportRowRefusal> Refusals, string? Halt, string? Failure = null, IReadOnlyList<ImportUnit>? Units = null)
{
    /// <summary>
    /// A plan that halts the confirmation before any effect; with <paramref name="failure"/>, a failure of the file (06 ENT-ImportJob, Fallo de la
    /// confirmación; P-11: <c>ImportFileMissing</c> or <c>ImportFileChanged</c>) that ends in <c>Failed</c> once the zero effects are proven.
    /// </summary>
    public static ImportCommitPlan Halted(string reason, string? failure = null) => new([], [], reason, failure);
}
