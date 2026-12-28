using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Organization.Importing;

/// <summary>
/// Why a confirmation stopped in <c>Committing</c> (<c>org.ImportJob.HaltReason</c>, vc(32); 06 ENT-ImportJob, Detención en <c>Committing</c>): a closed
/// list of stable codes, never free text, a diagnostic or a value of the file. Never a <see cref="ImportFailureCodes">failure code</see>: a halt keeps the
/// confirmation admitted and is recoverable with a resumption (resolution of the owner 8073872451).
/// </summary>
internal static class ImportHaltReasons
{
    /// <summary>The takes back of a fallen attempt went past the limit (06, Retomas acotadas) and the zero effects could not be proven.</summary>
    public const string RetriesExhausted = "RetriesExhausted";

    /// <summary>Rows isolated by a conflict of keys with a confirmation admitted before (06, Turno liberado y conflicto de claves). Written from 9g-3b-1.</summary>
    public const string KeyConflict = "KeyConflict";

    /// <summary>
    /// <c>SUPUESTO</c> (BLK-F1-009 parts 9g-3a and 9g-3b-1): a row this cut cannot apply. Since 9g-3b-1 the registrations are applied; a row that would
    /// update a relation in force (06, Identidad de negocio duradera: "alta o actualización") or that names a direct manager waits for a decision of what
    /// an update changes and from when (PREGUNTA ABIERTA of §22), and an import of another kind has no confirmation. The attempt halts before applying
    /// that row instead of inventing a state or dropping a value of the row: the file, the rows and the deduplication kept, the turn released; a
    /// resumption with the same mode continues once it exists. Never a failure.
    /// </summary>
    public const string ApplyNotAvailable = "ApplyNotAvailable";

    /// <summary>
    /// The file of the job is gone, is not the version validated (<c>FileSha256</c>), cannot be read or no longer has a row the validation wrote (06,
    /// Confirmación y reanudación: "el archivo (su hash contra FileSha256)"; Detención: "la revalidación del hash ... no pasa"). <c>SUPUESTO</c> of the
    /// code (9g-3b-1): 06 names the halt, not its code.
    /// </summary>
    public const string FileNotVerified = "FileNotVerified";

    /// <summary>
    /// Who confirms (<c>CommitResumedByUserId</c>, else <c>CommitRequestedByUserId</c>) is no longer an active member with <c>Organization.Manage</c>, or
    /// their scope does not reach the units of a row (06: "la revalidación ... de los permisos no pasa"). <c>SUPUESTO</c> of the code (9g-3b-1).
    /// </summary>
    public const string AuthorNotAllowed = "AuthorNotAllowed";

    /// <summary>
    /// The tenant no longer has the data processing agreement in force (PRV-001, <c>DpaGuard</c>): no worker enters it. <c>SUPUESTO</c> (9g-3b-1), as the
    /// admission (resolution of the owner 8102966656: "revalidar autorización ... y política al ejecutar/reanudar").
    /// </summary>
    public const string DpaNotAccepted = "DpaNotAccepted";

    /// <summary>
    /// <c>SUPUESTO</c> (9g-3b-1): an <c>AllOrNothing</c> with a row that is not valid (at the validation or now), so no row applies. 06 sends it to
    /// <c>Failed</c>, but only with the proof of zero effects in the same transaction (resolution of the owner 8093441960, condition 2), which is part
    /// 9g-3b-2; until then "si la comprobación ... no se puede hacer, queda detenida".
    /// </summary>
    public const string RowsNotValid = "RowsNotValid";

    /// <summary>
    /// <c>SUPUESTO</c> (9g-3b-1): a <c>ValidOnly</c> that ended its rows without applying any and without isolated rows. 06 sends it to <c>Failed</c>
    /// with the proof of zero effects (9g-3b-2); until then it halts.
    /// </summary>
    public const string NoRowApplied = "NoRowApplied";

    /// <summary>
    /// The reconciliation before closing does not square (06, Efectos parciales o inciertos: the rows <c>Applied</c> against their effects and
    /// <c>AppliedRows</c> against both): never <c>Committed</c> without its effects. <c>SUPUESTO</c> of the code (9g-3b-1).
    /// </summary>
    public const string EffectsNotReconciled = "EffectsNotReconciled";

    /// <summary>Every reason the code writes.</summary>
    public static readonly string[] All =
        [RetriesExhausted, KeyConflict, ApplyNotAvailable, FileNotVerified, AuthorNotAllowed, DpaNotAccepted, RowsNotValid, NoRowApplied, EffectsNotReconciled];

    /// <summary>The longest reason the column keeps (<c>HaltReason</c> vc(32)).</summary>
    public const int MaxLength = 32;

    /// <summary>Whether <paramref name="reason"/> belongs to the closed list (ordinal).</summary>
    public static bool IsKnown(string? reason) => reason is not null && All.Contains(reason, StringComparer.Ordinal);
}

/// <summary>How the take of the turn of a confirmation ended (<see cref="TakeImportCommitTurnCommand"/>).</summary>
internal enum ImportCommitTurnOutcome
{
    /// <summary>A confirmation that waited without an attempt (never taken, or resumed), taken: a new attempt with <c>RetakeCount</c> 0.</summary>
    Taken,

    /// <summary>A confirmation whose attempt fell (its deadline passed without progress), taken back with <c>RetakeCount</c> + 1.</summary>
    Retaken,

    /// <summary>Another import of the tenant is in progress, or another one goes first by the order of the turn: this one keeps waiting, without effects.</summary>
    NotItsTurn,

    /// <summary>The job is not a confirmation that waits (another tenant, halted, finished, or a validation): nothing to do.</summary>
    NothingToDo,

    /// <summary>
    /// Its confirmation is in progress with an attempt whose deadline has not passed: never two confirmations of one job; the job schedules itself for when
    /// that attempt falls (<see cref="ImportCommitTurn.RetakeAt"/>), as the validation does.
    /// </summary>
    InProgress,

    /// <summary>
    /// The attempts fell more times than the limit: the confirmation halted with <see cref="ImportHaltReasons.RetriesExhausted"/>, audited, with an alert,
    /// and the next import was asked for. Never <c>Failed</c> in this cut: the proof of zero effects is part 9g-3b-2 (06: "si la comprobación no pasa o no se
    /// puede hacer, queda detenida").
    /// </summary>
    Halted,
}

/// <summary>The answer of the take of a confirmation.</summary>
/// <param name="Outcome">How the take ended.</param>
/// <param name="AttemptId">The attempt, when taken.</param>
/// <param name="RetakeAt">With <see cref="ImportCommitTurnOutcome.InProgress"/>: when the attempt in progress falls if it does not renew its progress.</param>
/// <param name="RetakeCount">When taken, the retakes of the job counting this one (0 for the first take).</param>
internal sealed record ImportCommitTurn(ImportCommitTurnOutcome Outcome, Guid? AttemptId = null, DateTimeOffset? RetakeAt = null, int RetakeCount = 0)
{
    /// <summary>Whether this request holds the turn now.</summary>
    public bool Holds => Outcome is ImportCommitTurnOutcome.Taken or ImportCommitTurnOutcome.Retaken;
}

/// <summary>
/// Takes the turn of the tenant for the confirmation of an import (06 ENT-ImportJob, Turno por tenant, Orden de toma and Retomas acotadas; 05 §9.2;
/// BLK-F1-009 part 9g-3a). In one transaction, under the lock <c>imports:{TenantId}</c>: checks that no import of the tenant is in progress and that this
/// one is the next by the order of the turn (<see cref="ImportTurn.Next"/>: what waits since earlier across kinds and resumptions; among the confirmations
/// never taken, the lowest <c>AdmissionSequence</c>), and takes it with a compare-and-set <c>WHERE Status = 'Committing' AND HaltedAtUtc IS NULL AND
/// AttemptId = &lt;the one it found&gt;</c> (null, or that of an attempt whose deadline passed) that fixes a new <c>AttemptId</c> and
/// <c>LastProgressAtUtc</c>, with <c>RetakeCount</c> 0 for one that waited without an attempt and + 1 for a take back. A take back past the limit does not
/// take the turn: the confirmation halts with <c>RetriesExhausted</c>. When the turn is another job's and none is in progress, it asks for that job in the
/// same transaction.
/// </summary>
/// <param name="ImportId">The import.</param>
internal sealed record TakeImportCommitTurnCommand(Guid ImportId) : ICommand<ImportCommitTurn>;

/// <summary>
/// Halts the confirmation of the attempt that holds its turn (06 ENT-ImportJob, Detención en <c>Committing</c>): a compare-and-set <c>WHERE Status =
/// 'Committing' AND HaltedAtUtc IS NULL AND AttemptId = &lt;its own&gt;</c> that fixes <c>HaltReason</c> and <c>HaltedAtUtc</c> and clears
/// <c>AttemptId</c>, keeping <c>AppliedRows</c> and <c>LastProgressAtUtc</c> (the last progress); in the same transaction, under the lock of the tenant,
/// <c>ImportCommitHalted</c> in the audit log and the request of the next import that waits. If the attempt no longer holds the turn, nothing changes:
/// <see cref="ImportValidationRules.AttemptLost"/>.
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="AttemptId">The attempt that holds the turn.</param>
/// <param name="Reason">A reason of <see cref="ImportHaltReasons"/>.</param>
/// <param name="FailureCode">
/// With <c>FileNotVerified</c>, the failure of the file (<c>ImportFileMissing</c> or <c>ImportFileChanged</c>): the confirmation ends in <c>Failed</c> with
/// that code once the zero effects are proven, else it halts (06 ENT-ImportJob, Fallo de la confirmación; P-11).
/// </param>
internal sealed record HaltImportCommitCommand(Guid ImportId, Guid AttemptId, string Reason, string? FailureCode = null) : ICommand<ImportCommitEnded>;

/// <summary>
/// Gives up the turn of an attempt of confirmation that failed for a reason that may heal: a compare-and-set on its attempt that clears its
/// <c>LastProgressAtUtc</c>, so the attempt counts as fallen at once and the next run takes it back with one more <c>RetakeCount</c>. The same
/// <c>SUPUESTO</c> as <see cref="AbandonImportValidationCommand"/> (06 counts a fallen attempt by its deadline; an attempt that knows it fell may declare it).
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="AttemptId">The attempt.</param>
internal sealed record AbandonImportCommitCommand(Guid ImportId, Guid AttemptId) : ICommand<bool>;

/// <summary>How a definitive failure of the confirmation ended (<see cref="ImportCommitTurnRules.FailOrHaltAsync"/>).</summary>
/// <summary>How a terminal transition ended, with the reason really written: the <c>FailureCode</c> of a <c>Failed</c>, the <c>HaltReason</c> of a halt.</summary>
internal readonly record struct ImportCommitEnded(ImportCommitEnd End, string Reason);

internal enum ImportCommitEnd
{
    /// <summary>The zero effects proven: <c>Failed</c>, with <c>ImportCommitFailed</c>.</summary>
    Failed,

    /// <summary>The proof did not pass or could not be made: halted, with <c>ImportCommitHalted</c>.</summary>
    Halted,

    /// <summary>The attempt no longer held the turn: nothing written.</summary>
    Lost,
}

/// <summary>The metric of the confirmations.</summary>
internal static class ImportCommitTurnRules
{
    /// <summary>The outcomes of the confirmations by status; <c>halted</c> is the immediate alert to operations of 06 (Detención en <c>Committing</c>).</summary>
    internal static readonly Counter<long> Outcomes = JornadaTelemetry.Meter.CreateCounter<long>(
        "imports.commit",
        description: "Confirmations of imports by outcome (taken, retaken, not_its_turn, nothing_to_do, in_progress, retries_exhausted, halted, failed, attempt_lost, "
            + "abandoned); halted and failed are alerts to operations.");

    /// <summary>Counts an outcome.</summary>
    public static void Count(string status) => Outcomes.Add(1, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, status));

    /// <summary>
    /// A definitive failure of the confirmation (<paramref name="reason"/>: <c>RetriesExhausted</c>, <c>RowsNotValid</c> or <c>NoRowApplied</c>, or
    /// <c>FileNotVerified</c> with <paramref name="failureCode"/> <c>ImportFileMissing</c> or <c>ImportFileChanged</c>, P-11), in the
    /// transaction of the caller and under its lock <c>imports:{TenantId}</c> (06 ENT-ImportJob, Transiciones and Fallo de la confirmación; P-10). It goes
    /// to <c>Failed</c> only with the zero effects proven in this same transaction, with valid coverage (Procedencia de los efectos, condition 7): no
    /// <c>ImportJobRow</c> in <c>Applied</c> or <c>Isolated</c>, no row of the three tables with <c>SourceImportJobId</c> = the job, and, in the
    /// compare-and-set on the attempt, <c>AppliedRows = 0</c>, the kind <c>Employees</c> and the coverage of this writer. Then <c>FailureCode</c> takes the
    /// reason, <c>HaltReason</c> stays null, the rows stay, no <c>ImportReceipt</c>, <c>ImportCommitFailed</c> once, an alert to operations and the next
    /// import is asked for. Otherwise it halts with the same reason (<see cref="HaltAsync"/>). Never for a block of policy or authority: the callers only
    /// pass these three reasons.
    /// </summary>
    public static async Task<ImportCommitEnded> FailOrHaltAsync(
        OrganizationDbContext context,
        IOutbox outbox,
        IAuditTrail audit,
        ImportCommitAuthority authority,
        Guid importId,
        Guid attempt,
        DateTime? deadline,
        string reason,
        DateTime now,
        TimeSpan phaseTimeout,
        CancellationToken cancellationToken,
        string? failureCode = null,
        IReadOnlyCollection<ImportUnit>? units = null)
    {
        // The three failures of P-10 fail with their own name; the failure of the file (P-11) halts as FileNotVerified and fails with the code of the file.
        var code = (reason, failureCode) switch
        {
            (ImportHaltReasons.RetriesExhausted or ImportHaltReasons.RowsNotValid or ImportHaltReasons.NoRowApplied, null) => reason,
            (ImportHaltReasons.FileNotVerified, ImportFailureCodes.FileMissing or ImportFailureCodes.FileChanged) => failureCode,
            _ => throw new ArgumentOutOfRangeException(nameof(reason), "Only a definitive failure of the confirmation may end in Failed (06, Política vigente)."),
        };

        // The policy and the authority in force at the terminal frontier too (owner technical review 8148491884 on #574; 06, Política vigente): a block halts
        // with its own reason, never Failed, whatever the failure was.
        // Only the row this attempt holds (the tenant by RLS, the attempt, not halted, within its deadline): any other, a stale attempt, an id that does not
        // exist or one of another tenant, is lost without effects, as the compare-and-set below (owner technical review 8149211257 on #574).
        var job = await context.ImportJobs.AsNoTracking()
            .Where(row => row.Id == importId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == attempt
                && (deadline == null || row.LastProgressAtUtc == null || row.LastProgressAtUtc <= deadline))
            .Select(static row => new
            {
                row.Kind,
                row.CommitMode,
                row.CommitRequestedByUserId,
                row.CommitResumedByUserId,
                row.TotalRows,
                row.ValidRows,
                row.ErrorRows,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return new ImportCommitEnded(ImportCommitEnd.Lost, reason);
        }

        if (await authority.BlockAsync(job.Kind, job.CommitMode, reason, job.CommitRequestedByUserId, job.CommitResumedByUserId, units, cancellationToken)
                .ConfigureAwait(false) is { } block)
        {
            return await HaltedAsync(context, outbox, audit, importId, attempt, deadline, block, now, phaseTimeout, cancellationToken).ConfigureAwait(false);
        }

        // With an effect the confirmation halts with its own reason (below). Without effects, the counts of diagnosis must square with the rows (06, Fallo de
        // la confirmación (c): "si la clasificación no cuadra, no pasa a Failed"): else a reason of reconciliation, never a false diagnosis for human
        // resources (owner technical review 8148491884 on #574).
        var zero = await ZeroEffectsAsync(context, importId, cancellationToken).ConfigureAwait(false);
        if (zero && !await CountsSquareAsync(context, importId, job.TotalRows, job.ValidRows, job.ErrorRows, cancellationToken).ConfigureAwait(false))
        {
            return await HaltedAsync(
                    context, outbox, audit, importId, attempt, deadline, ImportHaltReasons.EffectsNotReconciled, now, phaseTimeout, cancellationToken)
                .ConfigureAwait(false);
        }

        if (zero)
        {
            var failed = await context.ImportJobs
                .Where(row => row.Id == importId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == attempt
                    && (deadline == null || row.LastProgressAtUtc == null || row.LastProgressAtUtc <= deadline)
                    && row.AppliedRows == 0 && row.Kind == "Employees" && row.ProvenanceVersion == ImportVocabulary.ProvenanceVersion)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, ImportVocabulary.Failed)
                        .SetProperty(row => row.FailureCode, code)
                        .SetProperty(row => row.AttemptId, (Guid?)null)
                        .SetProperty(row => row.LastProgressAtUtc, now)
                        .SetProperty(row => row.UpdatedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);
            if (failed == 1)
            {
                await audit.RecordAsync(
                        new AuditRecord(OrganizationAudit.Actions.ImportCommitFailed, OrganizationAudit.Entities.ImportJob, importId.ToString("D"))
                        {
                            Scope = new JsonObject { ["reason"] = code },
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                await ImportValidationRules.ReleaseAsync(context, outbox, now, phaseTimeout, cancellationToken).ConfigureAwait(false);
                Count("failed");
                return new ImportCommitEnded(ImportCommitEnd.Failed, code!);
            }
        }

        return await HaltedAsync(context, outbox, audit, importId, attempt, deadline, reason, now, phaseTimeout, cancellationToken).ConfigureAwait(false);
    }

    // The halt with the reason really written, so the step and the logs name it (MINOR 5073452139 on #574).
    private static async Task<ImportCommitEnded> HaltedAsync(
        OrganizationDbContext context,
        IOutbox outbox,
        IAuditTrail audit,
        Guid importId,
        Guid attempt,
        DateTime? deadline,
        string reason,
        DateTime now,
        TimeSpan phaseTimeout,
        CancellationToken cancellationToken) =>
        new(
            await HaltAsync(context, outbox, audit, importId, attempt, deadline, reason, now, phaseTimeout, cancellationToken).ConfigureAwait(false)
                ? ImportCommitEnd.Halted
                : ImportCommitEnd.Lost,
            reason);

    /// <summary>
    /// The part of the proof of zero effects read outside the compare-and-set (06, Procedencia de los efectos (a) and condition 5): no row of the job
    /// <c>Applied</c> or <c>Isolated</c>, and no row with a <c>NormalizedJson</c> (an evidence, also outside <c>Applied</c>, or a shape this cut cannot
    /// classify; owner technical recommendation 8145501588 on #569), and no row of <c>Employee</c>, <c>Employment</c> or <c>EmployeeAssignment</c> marked with
    /// the job. Read under the lock and after the compare-and-set of the attempt that holds the turn, so no writer of the job runs meanwhile.
    /// </summary>
    /// <summary>
    /// <c>TotalRows</c> = <c>ValidRows</c> + <c>ErrorRows</c>, each the count of the rows of the job in that status, and no row in another one counted as
    /// pending (owner technical review 8148491884 on #574). Read under the lock and the compare-and-set of the attempt.
    /// </summary>
    private static async Task<bool> CountsSquareAsync(
        OrganizationDbContext context, Guid importId, int totalRows, int validRows, int errorRows, CancellationToken cancellationToken)
    {
        var counts = await context.ImportJobRows.AsNoTracking().Where(row => row.ImportJobId == importId)
            .GroupBy(static row => row.Status).Select(static group => new { Status = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var valid = counts.Where(static item => item.Status == ImportVocabulary.ValidRow).Sum(static item => item.Count);
        var error = counts.Where(static item => item.Status == ImportVocabulary.ErrorRow).Sum(static item => item.Count);
        var all = counts.Sum(static item => item.Count);
        return validRows >= 0 && errorRows >= 0 && validRows == valid && errorRows == error && totalRows == validRows + errorRows && all == totalRows;
    }

    private static async Task<bool> ZeroEffectsAsync(OrganizationDbContext context, Guid importId, CancellationToken cancellationToken)
    {
        Guid? job = importId;
        return !await context.ImportJobRows.AnyAsync(
                    row => row.ImportJobId == importId
                        && (row.Status == ImportVocabulary.AppliedRow || row.Status == ImportVocabulary.IsolatedRow || row.NormalizedJson != null),
                    cancellationToken)
                .ConfigureAwait(false)
            && !await context.Employees.AnyAsync(row => row.SourceImportJobId == job, cancellationToken).ConfigureAwait(false)
            && !await context.Employments.AnyAsync(row => row.SourceImportJobId == job, cancellationToken).ConfigureAwait(false)
            && !await context.EmployeeAssignments.AnyAsync(row => row.SourceImportJobId == job, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Halts, in the transaction of the caller and under its lock: the compare-and-set on <paramref name="attempt"/>, <c>ImportCommitHalted</c> and the
    /// request of the next import. <paramref name="deadline"/>, when given, also requires the attempt to have fallen (a take back past the limit).
    /// </summary>
    /// <returns>Whether the compare-and-set halted it.</returns>
    public static async Task<bool> HaltAsync(
        OrganizationDbContext context,
        IOutbox outbox,
        IAuditTrail audit,
        Guid importId,
        Guid attempt,
        DateTime? deadline,
        string reason,
        DateTime now,
        TimeSpan phaseTimeout,
        CancellationToken cancellationToken)
    {
        var halted = await context.ImportJobs
            .Where(row => row.Id == importId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == attempt
                && (deadline == null || row.LastProgressAtUtc == null || row.LastProgressAtUtc <= deadline))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.HaltReason, reason)
                    .SetProperty(row => row.HaltedAtUtc, now)
                    .SetProperty(row => row.AttemptId, (Guid?)null)
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        if (halted != 1)
        {
            return false;
        }

        // Read in the same transaction, after the compare-and-set: the progress the halt keeps (06: "el último avance").
        var applied = await context.ImportJobs.AsNoTracking().Where(row => row.Id == importId).Select(static row => row.AppliedRows)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(
                new AuditRecord(OrganizationAudit.Actions.ImportCommitHalted, OrganizationAudit.Entities.ImportJob, importId.ToString("D"))
                {
                    Scope = new JsonObject { ["reason"] = reason, ["appliedRows"] = applied },
                },
                cancellationToken)
            .ConfigureAwait(false);

        // 06: the halt lets the turn go "y se encola al siguiente que espera".
        await ImportValidationRules.ReleaseAsync(context, outbox, now, phaseTimeout, cancellationToken).ConfigureAwait(false);
        Count("halted");
        return true;
    }
}

internal sealed partial class TakeImportCommitTurnHandler(
    OrganizationDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    ImportCommitAuthority authority,
    TimeProvider timeProvider,
    IOptions<ImportTurnOptions> options,
    ILogger<TakeImportCommitTurnHandler> logger)
    : ICommandHandler<TakeImportCommitTurnCommand, ImportCommitTurn>
{
    public async Task<Result<ImportCommitTurn>> Handle(TakeImportCommitTurnCommand command, CancellationToken cancellationToken)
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

        // 06 Concurrencia: ImportCommitJob only advances a job in Committing without a halt; another tenant (row-level security), a halted or finished job
        // and a validation end here without effects.
        if (mine is null || mine.IsValidation)
        {
            return new ImportCommitTurn(ImportCommitTurnOutcome.NothingToDo);
        }

        // Its confirmation in progress: never two confirmations of one job, but not a silent end either (the attempt may have fallen without giving its turn
        // up); the job schedules itself for its deadline.
        if (ImportTurn.IsInProgress(mine, now, settings.PhaseTimeout))
        {
            var expires = DateTime.SpecifyKind(mine.LastProgressAtUtc!.Value, DateTimeKind.Utc) + settings.PhaseTimeout;
            return new ImportCommitTurn(ImportCommitTurnOutcome.InProgress, RetakeAt: new DateTimeOffset(expires));
        }

        // 06 Orden de toma: the selection and the take are atomic, under the lock, and the compare-and-set takes exactly the job selected.
        var next = ImportTurn.Next(jobs, now, settings.PhaseTimeout);
        if (next is null)
        {
            return new ImportCommitTurn(ImportCommitTurnOutcome.NotItsTurn);
        }

        if (next.Id != mine.Id)
        {
            // None in progress, and another goes first: ask for its job now, in this transaction (06, SUPUESTO of the Orden de toma).
            ImportTurn.Request(outbox, next);
            return new ImportCommitTurn(ImportCommitTurnOutcome.NotItsTurn);
        }

        var attempt = Guid.CreateVersion7(timeProvider.GetUtcNow());
        var found = mine.AttemptId;
        if (found is null)
        {
            // Never taken, or resumed: it waited without an attempt (06, Retomas acotadas: its take sets RetakeCount to 0).
            var taken = await context.ImportJobs
                .Where(row => row.Id == mine.Id && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.AttemptId, attempt)
                        .SetProperty(row => row.LastProgressAtUtc, now)
                        .SetProperty(row => row.RetakeCount, (short)0)
                        .SetProperty(row => row.UpdatedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);
            return taken == 1
                ? new ImportCommitTurn(ImportCommitTurnOutcome.Taken, attempt, RetakeCount: 0)
                : new ImportCommitTurn(ImportCommitTurnOutcome.NotItsTurn);
        }

        // A fallen attempt (06, Retomas acotadas): the compare-and-set is on the attempt it found, with its deadline passed.
        var deadline = now - settings.PhaseTimeout;
        var retakes = await context.ImportJobs.AsNoTracking().Where(row => row.Id == mine.Id).Select(static row => row.RetakeCount)
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        if (retakes + 1 > settings.RetakeLimit)
        {
            // Past the limit it does not take the turn. 06 sends a confirmation without effects to Failed, with the zero effects proven in this same
            // transaction (P-10); with effects, or if the proof cannot be made, it halts with RetriesExhausted. Either way it lets the turn go.
            var ended = await ImportCommitTurnRules.FailOrHaltAsync(
                    context, outbox, audit, authority, mine.Id, found.Value, deadline, ImportHaltReasons.RetriesExhausted, now, settings.PhaseTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (ended.End == ImportCommitEnd.Lost)
            {
                return new ImportCommitTurn(ImportCommitTurnOutcome.NotItsTurn);
            }

            if (ended.End == ImportCommitEnd.Failed)
            {
                // The alert of a definitive failure (06, Fallo de la confirmación), never "halted": the job is terminal.
                LogRetriesExhaustedFailed(logger, settings.RetakeLimit);
            }
            else if (ended.Reason == ImportHaltReasons.RetriesExhausted)
            {
                LogRetriesExhausted(logger, settings.RetakeLimit);
            }
            else
            {
                // A block of policy or of authority, or counts that do not square, at the frontier of the failure: the alert names the reason written.
                LogRetriesExhaustedHaltedAs(logger, settings.RetakeLimit, ended.Reason);
            }

            return new ImportCommitTurn(ImportCommitTurnOutcome.Halted);
        }

        var retaken = await context.ImportJobs
            .Where(row => row.Id == mine.Id && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == found
                && (row.LastProgressAtUtc == null || row.LastProgressAtUtc <= deadline))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.AttemptId, attempt)
                    .SetProperty(row => row.LastProgressAtUtc, now)
                    .SetProperty(row => row.RetakeCount, row => (short)(row.RetakeCount + 1))
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        return retaken == 1
            ? new ImportCommitTurn(ImportCommitTurnOutcome.Retaken, attempt, RetakeCount: retakes + 1)
            : new ImportCommitTurn(ImportCommitTurnOutcome.NotItsTurn);
    }

    [LoggerMessage(EventId = 3922, Level = LogLevel.Warning, Message = "A confirmation of an import fell more than {Limit} times without progress: it halted in Committing with the reason RetriesExhausted (06 ENT-ImportJob, Retomas acotadas).")]
    private static partial void LogRetriesExhausted(ILogger logger, int limit);

    [LoggerMessage(EventId = 3929, Level = LogLevel.Warning, Message = "A confirmation of an import fell more than {Limit} times without progress and, with zero effects proven, ended in Failed with the reason RetriesExhausted (06 ENT-ImportJob, Fallo de la confirmación).")]
    private static partial void LogRetriesExhaustedFailed(ILogger logger, int limit);

    [LoggerMessage(EventId = 3930, Level = LogLevel.Warning, Message = "A confirmation of an import fell more than {Limit} times without progress and, at the frontier of the failure, halted in Committing with {Reason} (06 ENT-ImportJob, Política vigente). It waits for a resumption.")]
    private static partial void LogRetriesExhaustedHaltedAs(ILogger logger, int limit, string reason);
}

internal sealed class HaltImportCommitHandler(
    OrganizationDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    ImportCommitAuthority authority,
    TimeProvider timeProvider,
    IOptions<ImportTurnOptions> options)
    : ICommandHandler<HaltImportCommitCommand, ImportCommitEnded>
{
    public async Task<Result<ImportCommitEnded>> Handle(HaltImportCommitCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // A closed list: never free text, a diagnostic or a value of the file in the column.
        if (!ImportHaltReasons.IsKnown(command.Reason))
        {
            // Without the value: an exception may be logged.
            throw new ArgumentOutOfRangeException(nameof(command), "A halt reason outside the closed list of the imports.");
        }

        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        if (command.FailureCode is { } failure)
        {
            var ended = await ImportCommitTurnRules.FailOrHaltAsync(
                    context, outbox, audit, authority, command.ImportId, command.AttemptId, null, command.Reason, ImportClock.Now(timeProvider), options.Value.PhaseTimeout,
                    cancellationToken, failure)
                .ConfigureAwait(false);
            return ended.End == ImportCommitEnd.Lost ? ImportValidationRules.AttemptLost() : ended;
        }

        var halted = await ImportCommitTurnRules.HaltAsync(
                context,
                outbox,
                audit,
                command.ImportId,
                command.AttemptId,
                deadline: null,
                command.Reason,
                ImportClock.Now(timeProvider),
                options.Value.PhaseTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        return halted ? new ImportCommitEnded(ImportCommitEnd.Halted, command.Reason) : ImportValidationRules.AttemptLost();
    }
}

internal sealed class AbandonImportCommitHandler(OrganizationDbContext context) : ICommandHandler<AbandonImportCommitCommand, bool>
{
    public async Task<Result<bool>> Handle(AbandonImportCommitCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var abandoned = await context.ImportJobs
            .Where(row => row.Id == command.ImportId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null
                && row.AttemptId == command.AttemptId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LastProgressAtUtc, (DateTime?)null), cancellationToken)
            .ConfigureAwait(false);
        return abandoned == 1;
    }
}
