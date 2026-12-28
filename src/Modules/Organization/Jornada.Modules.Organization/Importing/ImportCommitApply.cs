using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Encryption;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Organization.Importing;

/// <summary>A row of the job as the confirmation finds it: its number, its status and its business key (<c>import-key/v1</c>, written by the validation).</summary>
internal sealed record ImportCommitRow(int RowNumber, string Status, byte[]? BusinessKeySha256);

/// <summary>
/// What the attempt that holds the turn confirms (06 ENT-ImportJob, Confirmación y reanudación), read after the take: the job, its rows, and the
/// authorization in force of who confirms.
/// </summary>
/// <param name="Kind">The kind of import.</param>
/// <param name="FileSha256">The version validated: the confirmation works on exactly that one.</param>
/// <param name="BlobPath">The file.</param>
/// <param name="Mode"><c>ValidOnly</c> or <c>AllOrNothing</c>.</param>
/// <param name="AdmissionSequence">Its precedence of admission against the conflicts of keys.</param>
/// <param name="Author">Who confirms: <c>CommitResumedByUserId</c> if it was resumed, else <c>CommitRequestedByUserId</c>.</param>
/// <param name="DpaAccepted">Whether the tenant has the data processing agreement in force (PRV-001).</param>
/// <param name="Scope">The scope of <c>Organization.Manage</c> of the author now; null when they are not an active member holding it.</param>
/// <param name="Rows">The rows of the job, by number.</param>
/// <param name="AppliedRows">The rows applied, as the job counts them (persisted progress).</param>
internal sealed record ImportCommitSubject(
    string Kind,
    byte[] FileSha256,
    string BlobPath,
    string Mode,
    long AdmissionSequence,
    UserId Author,
    bool DpaAccepted,
    EmployeeScope? Scope,
    IReadOnlyList<ImportCommitRow> Rows,
    int AppliedRows,
    bool Enabled = true)
{
    /// <summary>Whether the job is confirmed in one transaction.</summary>
    public bool IsAllOrNothing => Mode == ImportApplyRules.AllOrNothing;
}

/// <summary>A row the confirmation registers: its number, its key as the validation wrote it (and as recomputed now) and the worker of its file row.</summary>
internal sealed record ImportRowWork(int RowNumber, byte[] BusinessKeySha256, NewEmployeeDraft Draft);

/// <summary>The evidence of an applied row (<c>import-applied/v1</c>): the ids its registration created, never a personal value.</summary>
internal sealed record ImportAppliedEvidence(Guid EmployeeId, Guid EmploymentId, Guid AssignmentId, Guid EmployerId, Guid WorkSiteId, Guid? DepartmentId);

/// <summary>
/// A row that no longer passes the revalidation: its number, its errors (<c>ErrorsJson</c>), never a value of the file, and the key the validation wrote
/// (<c>BusinessKeySha256</c>), with which the conflict with a confirmation admitted before is checked first (06, Turno liberado y conflicto de claves,
/// point 4: the conflict, and only without it the revalidation).
/// </summary>
internal sealed record ImportRowRefusal(int RowNumber, string ErrorsJson, byte[]? Key = null);

/// <summary>How a step of the application ended, and the reason when it halted the confirmation.</summary>
internal sealed record ImportApplyStep(ImportApplyOutcome Outcome, string? HaltReason = null);

/// <summary>How a step of the application ended.</summary>
internal enum ImportApplyOutcome
{
    /// <summary>The row (or every row, in <c>AllOrNothing</c>) applied with its effects and its mark.</summary>
    Applied,

    /// <summary>The row is in conflict with a confirmation admitted before: <c>Isolated</c>, without effects (06, point 4).</summary>
    Isolated,

    /// <summary>The confirmation halted in the same transaction (the reason is in the job).</summary>
    Halted,

    /// <summary>The confirmation reached <c>Committed</c> with its receipt.</summary>
    Committed,

    /// <summary>The confirmation went to <c>Failed</c> with the zero effects proven (06, Fallo de la confirmación; the reason is <c>FailureCode</c>).</summary>
    Failed,

    /// <summary>The effects already applied square with the rows <c>Applied</c> and <c>AppliedRows</c>: the confirmation may apply the rows still pending.</summary>
    Reconciled,
}

/// <summary>
/// Reads, for the attempt that holds the turn, what it confirms (<see cref="ImportCommitSubject"/>): the job in <c>Committing</c> without a halt and with
/// that attempt, its rows, and the authorization in force of who confirms (06, Confirmación y reanudación: "se revalidan los permisos y el alcance de quien
/// confirma"), from their membership and their valid roles now (<see cref="IPersonAccess"/>, as the export of a report, D54). Another attempt:
/// <see cref="ImportValidationRules.AttemptLost"/>.
/// </summary>
/// <param name="ImportId">The import.</param>
/// <param name="AttemptId">The attempt that holds the turn.</param>
internal sealed record ReadImportCommitQuery(Guid ImportId, Guid AttemptId) : IQuery<ImportCommitSubject>;

/// <summary>
/// Applies one row in <c>ValidOnly</c>, in its own transaction (06, Confirmación y reanudación; Turno liberado y conflicto de claves, point 4): a
/// compare-and-set on the attempt that renews its progress; the lock of the natural key; the conflict with a confirmation admitted before (the row goes to
/// <c>Isolated</c>, without effects); the registration of the worker with the rules of <c>POST /employees</c>; and the row in <c>Applied</c> with
/// <c>AppliedRows</c> + 1 and <c>RetakeCount</c> 0. A refusal is a failed result, so nothing of the row is written: the caller marks it.
/// </summary>
internal sealed record ApplyImportRowCommand(Guid ImportId, Guid AttemptId, string Kind, long AdmissionSequence, UserId Author, EmployeeScope Scope, ImportRowWork Row)
    : ICommand<ImportApplyStep>;

/// <summary>
/// Applies every pending row of an <c>AllOrNothing</c> in one transaction (06): with any row in conflict, only the evidence and the control (the rows
/// <c>Isolated</c>, the errors, the halt <c>KeyConflict</c> and its audit) and zero effects; with any row not valid, the errors and the halt
/// <c>RowsNotValid</c>; else every registration, or none (<see cref="ImportRowRefusedException"/> rolls them all back).
/// </summary>
internal sealed record ApplyAllImportRowsCommand(
    Guid ImportId,
    Guid AttemptId,
    string Kind,
    long AdmissionSequence,
    UserId Author,
    EmployeeScope Scope,
    IReadOnlyList<ImportRowWork> Rows,
    IReadOnlyList<ImportRowRefusal> Refusals,
    IReadOnlyList<ImportUnit>? Units = null)
    : ICommand<ImportApplyStep>;

/// <summary>
/// Marks rows that no longer pass the revalidation as <c>Error</c> with their errors (06: "una fila que deja de ser válida queda como error"), moving
/// <c>ValidRows</c> and <c>ErrorRows</c>, in a compare-and-set on the attempt; with <paramref name="HaltReason"/>, the confirmation halts in the same
/// transaction. A refused row whose validated key is in conflict with a confirmation admitted before becomes <c>Isolated</c> instead (06, point 4), and
/// then the halt, if any, is <c>KeyConflict</c> (point 5).
/// </summary>
internal sealed record RefuseImportRowsCommand(
    Guid ImportId,
    Guid AttemptId,
    string Kind,
    long AdmissionSequence,
    IReadOnlyList<ImportRowRefusal> Refusals,
    string? HaltReason = null,
    IReadOnlyList<ImportUnit>? Units = null)
    : ICommand<ImportApplyStep>;

/// <summary>
/// Closes the confirmation (06, Efectos parciales o inciertos, and Recibo de aplicación), under the lock of the tenant and on the attempt: reconciles the
/// rows <c>Applied</c> with their effects and <c>AppliedRows</c> with both; with every effect reconciled and no row <c>Isolated</c>, <c>Committed</c> with
/// its <c>ImportReceipt</c>, <c>ImportCommitted</c> and the request of the next import, in one transaction. Otherwise it halts (never <c>Failed</c> in this
/// cut).
/// </summary>
internal sealed record CloseImportCommitCommand(Guid ImportId, Guid AttemptId, IReadOnlyList<ImportUnit>? Units = null) : ICommand<ImportApplyStep>;

/// <summary>
/// Reconciles, before any row more, the effects a confirmation already applied (06, Confirmación y reanudación: "en una reanudación, los efectos ya
/// aplicados, con la misma reconciliación de antes de cerrar (Efectos parciales o inciertos): si no cuadra, no aplica ninguna fila más y el job se vuelve a
/// detener"), under the lock of the tenant and on the attempt: the rows <c>Applied</c> against their effects and <c>AppliedRows</c> against both. If they
/// do not square, the confirmation halts with <see cref="ImportHaltReasons.EffectsNotReconciled"/> in the same transaction; else
/// <see cref="ImportApplyOutcome.Reconciled"/>.
/// </summary>
internal sealed record ReconcileImportCommitCommand(Guid ImportId, Guid AttemptId) : ICommand<ImportApplyStep>;

/// <summary>A registration of an <c>AllOrNothing</c> refused: thrown so the transaction rolls every row back; the caller marks the row and halts.</summary>
internal sealed class ImportRowRefusedException : Exception
{
    public ImportRowRefusedException()
    {
    }

    public ImportRowRefusedException(string message)
        : base(message)
    {
    }

    public ImportRowRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>A refusal of a row, without any value of it in the message.</summary>
    public ImportRowRefusedException(int rowNumber, Error refusal)
        : base("A row of an import refused by the registration: no row of the confirmation applies.")
    {
        RowNumber = rowNumber;
        Refusal = refusal;
    }

    /// <summary>The row.</summary>
    public int RowNumber { get; }

    /// <summary>Why (an error of the registration, without values).</summary>
    public Error? Refusal { get; }
}

/// <summary>The rules of the application of the rows (BLK-F1-009 part 9g-3b-1).</summary>
internal static class ImportApplyRules
{
    /// <summary>The mode that applies every row or none.</summary>
    public const string AllOrNothing = "AllOrNothing";

    /// <summary>The mode that applies each row in its own transaction.</summary>
    public const string ValidOnly = "ValidOnly";

    /// <summary>The code of a row whose key already names a relation in force: an update, which this cut does not apply (<see cref="ImportHaltReasons.ApplyNotAvailable"/>).</summary>
    public const string RowIsUpdateCode = "ImportRowIsUpdate";

    /// <summary>The version of the evidence of an applied row (<c>NormalizedJson</c>).</summary>
    public const string EvidenceVersion = "import-applied/v1";

    /// <summary>The errors of a row whose key, recomputed with <c>import-key/v1</c>, is not the one validated (resolution of the owner 8073872451).</summary>
    public static readonly string KeyChangedErrors = ImportRowResolver.ErrorsJson(
        [new ImportCellError(null, "La clave de la fila (razón social y número de empleado) ya no es la que se validó: vuelve a subir el archivo.")]);

    /// <summary>The halt reason for an error of the registration of a row, or null when the error refuses only the row.</summary>
    public static string? HaltOf(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Type == ErrorType.Forbidden ? ImportHaltReasons.AuthorNotAllowed
            : error.Code == RowIsUpdateCode ? ImportHaltReasons.ApplyNotAvailable
            : null;
    }

    /// <summary>
    /// The compare-and-set of every write of the confirmation (06: <c>Status = 'Committing' AND HaltedAtUtc IS NULL AND AttemptId = &lt;its own&gt;</c>),
    /// which renews its progress. False when the attempt no longer holds the turn.
    /// </summary>
    public static async Task<bool> RenewAsync(OrganizationDbContext context, Guid importId, Guid attempt, DateTime now, CancellationToken cancellationToken) =>
        await context.ImportJobs
            .Where(row => row.Id == importId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == attempt)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LastProgressAtUtc, now), cancellationToken)
            .ConfigureAwait(false) == 1;

    /// <summary>The step of a definitive failure: <see cref="ImportCommitTurnRules.FailOrHaltAsync"/>, or the attempt lost.</summary>
    public static Result<ImportApplyStep> Ended(ImportCommitEnded ended) => ended.End switch
    {
        ImportCommitEnd.Failed => new ImportApplyStep(ImportApplyOutcome.Failed, ended.Reason),
        ImportCommitEnd.Halted => new ImportApplyStep(ImportApplyOutcome.Halted, ended.Reason),
        _ => ImportValidationRules.AttemptLost(),
    };

    /// <summary>
    /// <see cref="RenewAsync"/> of a write that applies rows, with the fence of version (06, Procedencia de los efectos, condition 6): the job must carry
    /// the coverage of this writer (<see cref="ImportVocabulary.ProvenanceVersion"/>), revalidated in the compare-and-set of every transaction that
    /// applies, so a writer never applies rows of a job admitted under another contract. False, without effects, otherwise.
    /// </summary>
    public static async Task<bool> RenewCoveredAsync(OrganizationDbContext context, Guid importId, Guid attempt, DateTime now, CancellationToken cancellationToken) =>
        await context.ImportJobs
            .Where(row => row.Id == importId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == attempt
                && row.ProvenanceVersion == ImportVocabulary.ProvenanceVersion)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LastProgressAtUtc, now), cancellationToken)
            .ConfigureAwait(false) == 1;

    /// <summary>
    /// The checks of a row before its effects, in the transaction that applies it (06, Turno liberado y conflicto de claves, point 4; Identidad de negocio
    /// duradera): the lock of update on its natural key (<c>UPDLOCK, HOLDLOCK</c> over the relation in force with that number in that employer), and the
    /// conflict with another job of the tenant and the kind still in <c>Committing</c>, admitted before, with a row of the same key outside <c>Error</c>.
    /// </summary>
    /// <returns>Whether the row is in conflict, and whether its key names a relation in force (an update).</returns>
    public static async Task<(bool Conflict, bool InForce)> CheckAsync(
        OrganizationDbContext context, Guid importId, string kind, long sequence, ImportRowWork row, CancellationToken cancellationToken)
    {
        var employment = row.Draft.Employment!;
        var employerId = employment.EmployerId!.Value;
        var number = employment.EmployeeNumber!;
        var inForce = await context.Database
            .SqlQuery<int>(
                $"SELECT COUNT(*) AS [Value] FROM [org].[Employment] WITH (UPDLOCK, HOLDLOCK) WHERE [EmployerId] = {employerId} AND [EmployeeNumber] = {number} AND [TerminationDate] IS NULL")
            .SingleAsync(cancellationToken).ConfigureAwait(false) > 0;
        var conflict = await ConflictsAsync(context, importId, kind, sequence, row.BusinessKeySha256, cancellationToken).ConfigureAwait(false);
        return (conflict, inForce);
    }

    /// <summary>
    /// Whether another job of the tenant and the kind still in <c>Committing</c>, admitted before, has a row of the key outside <c>Error</c> (06, Turno
    /// liberado y conflicto de claves, point 4).
    /// </summary>
    public static Task<bool> ConflictsAsync(
        OrganizationDbContext context, Guid importId, string kind, long sequence, byte[] key, CancellationToken cancellationToken) =>
        context.ImportJobRows.AsNoTracking()
            .Where(other => other.ImportJobId != importId && other.BusinessKeySha256 == key && other.Status != ImportVocabulary.ErrorRow)
            .Join(
                context.ImportJobs.AsNoTracking().Where(job =>
                    job.Kind == kind && job.Status == ImportVocabulary.Committing && job.AdmissionSequence != null && job.AdmissionSequence < sequence),
                static other => other.ImportJobId,
                static job => job.Id,
                static (other, job) => other.RowNumber)
            .AnyAsync(cancellationToken);

    /// <summary>
    /// The refused rows whose validated key is in conflict (06, point 4: the conflict is checked before the revalidation decides), in the order given.
    /// </summary>
    public static async Task<IReadOnlyList<int>> ConflictingAsync(
        OrganizationDbContext context, Guid importId, string kind, long sequence, IReadOnlyList<ImportRowRefusal> refusals, CancellationToken cancellationToken)
    {
        var conflicting = new List<int>();
        foreach (var refusal in refusals)
        {
            if (refusal.Key is { } key && await ConflictsAsync(context, importId, kind, sequence, key, cancellationToken).ConfigureAwait(false))
            {
                conflicting.Add(refusal.RowNumber);
            }
        }

        return conflicting;
    }

    /// <summary>
    /// Marks a pending row (<c>Valid</c> or <c>Isolated</c>, without a <c>NormalizedJson</c>) with a status; false when it was not pending. A pending row
    /// that already carries a <c>NormalizedJson</c> is an evidence outside <c>Applied</c> (06, Procedencia de los efectos, condition 5): never rewritten.
    /// </summary>
    public static async Task<bool> MarkAsync(
        OrganizationDbContext context, Guid importId, int rowNumber, string status, string? errorsJson, string? normalizedJson, CancellationToken cancellationToken) =>
        await context.ImportJobRows
            .Where(row => row.ImportJobId == importId && row.RowNumber == rowNumber && (row.Status == ImportVocabulary.ValidRow || row.Status == ImportVocabulary.IsolatedRow)
                && row.NormalizedJson == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, status)
                    .SetProperty(row => row.ErrorsJson, errorsJson)
                    .SetProperty(row => row.NormalizedJson, normalizedJson),
                cancellationToken)
            .ConfigureAwait(false) == 1;

    /// <summary>
    /// Registers the worker of a row with the validator and the rules of <c>POST /employees</c> (<see cref="EmployeeRegistration"/>) and marks the row
    /// <c>Applied</c> with its evidence: the ids it created and the units it resolved (resolution of the owner 8073872451: "capturar referencia de
    /// trabajador creado al aplicar"), never a personal value.
    /// </summary>
    public static async Task<Result<bool>> RegisterAsync(
        OrganizationDbContext context,
        IFieldEncryptor encryptor,
        IAuditTrail audit,
        TimeProvider timeProvider,
        IClock clock,
        Guid importId,
        UserId author,
        EmployeeScope scope,
        ImportRowWork row,
        CancellationToken cancellationToken)
    {
        var command = new CreateEmployeeCommand(author, scope, row.Draft);
        if (new CreateEmployeeValidator().Validate(command) is { Count: > 0 } invalid)
        {
            return invalid[0];
        }

        var registered = await EmployeeRegistration.RegisterAsync(context, encryptor, audit, timeProvider, clock, command, cancellationToken, sourceImportJobId: importId)
            .ConfigureAwait(false);
        if (registered.IsFailure)
        {
            return registered.Error!;
        }

        var (employee, employment, assignment) = registered.Value!;
        var evidence = new JsonObject
        {
            ["v"] = EvidenceVersion,
            ["employeeId"] = employee.Id.ToString("D"),
            ["employmentId"] = employment.Id.ToString("D"),
            ["assignmentId"] = assignment.Id.ToString("D"),
            ["employerId"] = employment.EmployerId.ToString("D"),
            ["workSiteId"] = assignment.WorkSiteId.ToString("D"),
            ["departmentId"] = assignment.DepartmentId?.ToString("D"),
        }.ToJsonString();
        if (!await MarkAsync(context, importId, row.RowNumber, ImportVocabulary.AppliedRow, errorsJson: null, evidence, cancellationToken).ConfigureAwait(false))
        {
            // Under the compare-and-set of the attempt nobody else marks the rows of this job: a row no longer pending is an invariant broken.
            throw new InvalidOperationException("A row of the confirmation was no longer pending.");
        }

        return true;
    }

    /// <summary>
    /// Marks the refused rows as <c>Error</c>, moving <c>ValidRows</c> and <c>ErrorRows</c> of the job. <c>SUPUESTO</c> (9g-3b-1): the counts follow the
    /// rows, so <c>GET /imports/{id}</c> and <c>/errors</c> agree; 06 does not say whether they keep the counts of the validation.
    /// </summary>
    public static async Task RefuseAsync(OrganizationDbContext context, Guid importId, IReadOnlyList<ImportRowRefusal> refusals, CancellationToken cancellationToken)
    {
        var refused = 0;
        foreach (var refusal in refusals)
        {
            refused += await MarkAsync(context, importId, refusal.RowNumber, ImportVocabulary.ErrorRow, refusal.ErrorsJson, normalizedJson: null, cancellationToken)
                .ConfigureAwait(false) ? 1 : 0;
        }

        if (refused > 0)
        {
            await context.ImportJobs.Where(row => row.Id == importId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(row => row.ValidRows, row => row.ValidRows - refused).SetProperty(row => row.ErrorRows, row => row.ErrorRows + refused),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>The progress of the rows applied in this transaction: <c>AppliedRows</c> + <paramref name="applied"/> and <c>RetakeCount</c> 0 (06, Retomas acotadas).</summary>
    public static Task AdvanceAsync(OrganizationDbContext context, Guid importId, int applied, DateTime now, CancellationToken cancellationToken) =>
        context.ImportJobs.Where(row => row.Id == importId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.AppliedRows, row => row.AppliedRows + applied)
                    .SetProperty(row => row.RetakeCount, (short)0)
                    .SetProperty(row => row.LastProgressAtUtc, now)
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken);

    /// <summary>
    /// The reconciliation of 06 (Efectos parciales o inciertos; Procedencia de los efectos, conditions 3 to 6), the same before applying a row more and
    /// before closing. It squares only when:
    /// <list type="bullet">
    /// <item>the job carries the coverage of this writer (<paramref name="coverage"/> = <see cref="ImportVocabulary.ProvenanceVersion"/>): a null or
    ///   another version is uncertain coverage, never proof (condition 6);</item>
    /// <item><c>AppliedRows</c> squares with the rows <c>Applied</c> and their evidence reads fail-closed (<see cref="Evidence"/>);</item>
    /// <item>no row outside <c>Applied</c> carries a <c>NormalizedJson</c> (06, Procedencia de los efectos, condition 5: «evidencia fuera de
    ///   <c>Applied</c>»; owner technical recommendation 8145501588 on #569): only the application of a row writes it, as its evidence, and the validation
    ///   writes none, so outside <c>Applied</c> it is an evidence or something this cut cannot classify, never a row without effects. It is read, never
    ///   rewritten;</item>
    /// <item>in both directions, by job: the rows of the three tables marked with <c>SourceImportJobId</c> = the job are exactly the ids the evidence
    ///   names, one of each table by evidence, so an effect without evidence, an evidence without its marked effect or a mark repeated do not square
    ///   (condition 3);</item>
    /// <item>each marked effect is the one created for its row: the relation of that worker with that employer, and the adscription of that worker at that
    ///   work site and department. The adscription is the row the registration created, which a later change closes (<c>ValidTo</c>) but never
    ///   rewrites, so a legitimate move does not undo the proof (condition 4).</item>
    /// </list>
    /// The reconciliation decides, never the count in memory; the provenance is read by the job, never returned.
    /// </summary>
    public static async Task<bool> SquaresAsync(
        OrganizationDbContext context,
        Guid importId,
        byte? coverage,
        IReadOnlyCollection<(string Status, string? NormalizedJson)> rows,
        int appliedRows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(rows);
        var applied = rows.Where(static row => row.Status == ImportVocabulary.AppliedRow).Select(static row => row.NormalizedJson).ToList();
        if (coverage != ImportVocabulary.ProvenanceVersion || applied.Count != appliedRows
            || rows.Any(static row => row.Status != ImportVocabulary.AppliedRow && row.NormalizedJson is not null)
            || Evidence(applied) is not { } evidence)
        {
            return false;
        }

        Guid? job = importId;
        var employees = await context.Employees.AsNoTracking().Where(row => row.SourceImportJobId == job).Select(static row => row.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var employments = await context.Employments.AsNoTracking().Where(row => row.SourceImportJobId == job)
            .Select(static row => new { row.Id, row.EmployeeId, row.EmployerId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var assignments = await context.EmployeeAssignments.AsNoTracking().Where(row => row.SourceImportJobId == job)
            .Select(static row => new { row.Id, row.EmployeeId, row.WorkSiteId, row.DepartmentId })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        // The evidence has no id repeated (Evidence), so equal counts and every evidence found among the marked rows is a bijection.
        if (employees.Count != evidence.Count || employments.Count != evidence.Count || assignments.Count != evidence.Count)
        {
            return false;
        }

        var markedEmployees = employees.ToHashSet();
        var markedEmployments = employments.ToDictionary(static row => row.Id);
        var markedAssignments = assignments.ToDictionary(static row => row.Id);
        return evidence.All(row =>
            markedEmployees.Contains(row.EmployeeId)
            && markedEmployments.TryGetValue(row.EmploymentId, out var employment) && employment.EmployeeId == row.EmployeeId && employment.EmployerId == row.EmployerId
            && markedAssignments.TryGetValue(row.AssignmentId, out var assignment) && assignment.EmployeeId == row.EmployeeId
            && assignment.WorkSiteId == row.WorkSiteId && assignment.DepartmentId == row.DepartmentId);
    }

    /// <summary>
    /// Reads the evidence of the rows applied (<c>import-applied/v1</c>) fail-closed (owner technical resolution 8115711330 on #559): every row must carry
    /// an object of that version with non-empty ids of the worker, the relation, the adscription, the employer and the work site, the department either a
    /// valid id or null, and no id of a worker, relation or adscription repeated across rows. Anything else (absent, malformed, another version, another
    /// type, an empty or repeated id) is null, so the reconciliation does not square; it never throws.
    /// </summary>
    public static IReadOnlyList<ImportAppliedEvidence>? Evidence(IEnumerable<string?> evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        var rows = new List<ImportAppliedEvidence>();
        var seen = new HashSet<Guid>();
        foreach (var json in evidence)
        {
            if (Parse(json) is not { } row || !seen.Add(row.EmployeeId) || !seen.Add(row.EmploymentId) || !seen.Add(row.AssignmentId))
            {
                return null;
            }

            rows.Add(row);
        }

        return rows;
    }

    private static ImportAppliedEvidence? Parse(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.String
                || version.GetString() != EvidenceVersion)
            {
                return null;
            }

            Guid? department = null;
            if (root.TryGetProperty("departmentId", out var departmentElement) && departmentElement.ValueKind != JsonValueKind.Null)
            {
                if (Id(departmentElement) is not { } value)
                {
                    return null;
                }

                department = value;
            }

            return Id(root, "employeeId") is { } employee && Id(root, "employmentId") is { } employment && Id(root, "assignmentId") is { } assignment
                && Id(root, "employerId") is { } employer && Id(root, "workSiteId") is { } site
                ? new ImportAppliedEvidence(employee, employment, assignment, employer, site, department)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Guid? Id(JsonElement root, string name) => root.TryGetProperty(name, out var element) ? Id(element) : null;

    private static Guid? Id(JsonElement element) =>
        element.ValueKind == JsonValueKind.String && Guid.TryParseExact(element.GetString(), "D", out var id) && id != Guid.Empty ? id : null;
}

internal sealed class ReadImportCommitHandler(OrganizationDbContext context, ImportCommitAuthority authority, IDpaStatus dpa)
    : IQueryHandler<ReadImportCommitQuery, ImportCommitSubject>
{
    public async Task<Result<ImportCommitSubject>> Handle(ReadImportCommitQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var job = await context.ImportJobs.AsNoTracking()
            .Where(row => row.Id == query.ImportId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == query.AttemptId)
            .Select(static row => new
            {
                row.Kind,
                row.FileSha256,
                row.BlobPath,
                row.CommitMode,
                row.AdmissionSequence,
                row.CommitRequestedByUserId,
                row.CommitResumedByUserId,
                row.AppliedRows,
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (job is null)
        {
            return ImportValidationRules.AttemptLost();
        }

        var rows = await context.ImportJobRows.AsNoTracking().Where(row => row.ImportJobId == query.ImportId).OrderBy(static row => row.RowNumber)
            .Select(static row => new ImportCommitRow(row.RowNumber, row.Status, row.BusinessKeySha256))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        // 06: the author is who resumed it, if anybody, else who asked for it; always a real user of the admission (9g-1, 9g-2).
        var author = UserId.From((job.CommitResumedByUserId ?? job.CommitRequestedByUserId)
            ?? throw new InvalidOperationException("A confirmation without who asked for it."));
        var scope = await authority.ScopeAsync(author, cancellationToken).ConfigureAwait(false);
        var accepted = await dpa.IsAcceptedAsync(cancellationToken).ConfigureAwait(false);
        return new ImportCommitSubject(
            job.Kind, job.FileSha256, job.BlobPath, job.CommitMode!, job.AdmissionSequence!.Value, author, accepted, scope, rows, job.AppliedRows, authority.Enabled);
    }
}

/// <summary>A unit the rows of a job name: the employer, the work site and, if any, the department of each row, resolved against the organization now.</summary>
internal sealed record ImportUnit(Guid EmployerId, Guid WorkSiteId, Guid? DepartmentId);

/// <summary>
/// The policy and the authority in force of a confirmation (06, Confirmación y reanudación, Política vigente), read at the take of the turn
/// (<see cref="ReadImportCommitHandler"/>) and again at the terminal transition to <c>Failed</c> (owner technical review 8148491884 on #574): the kind,
/// the agreement in force (PRV-001) and the scope of <c>Organization.Manage</c> of who confirms. A block never leads to <c>Failed</c>: it halts with its reason.
/// </summary>
internal sealed class ImportCommitAuthority(
    OrganizationDbContext context, IPersonAccess people, IManagerReachPolicy reach, IDpaStatus dpa, IOptions<ImportOptions> options)
{
    /// <summary>The operational switch of the environment (<c>Imports:Enabled</c>; 06, Política vigente): not a policy of the tenant, never an authorization.</summary>
    public bool Enabled => options.Value.Enabled;

    /// <summary>
    /// The reason of policy or of authority that blocks the terminal transition to <c>Failed</c> now, or null when every guard of 06, Política vigente,
    /// holds (owner technical reviews 8148491884 and 8149211257 on #574): the switch of the environment, the kind, the mode admitted and the one the failure
    /// belongs to (<c>RowsNotValid</c> only in <c>AllOrNothing</c>, <c>NoRowApplied</c> only in <c>ValidOnly</c>), the agreement in force (PRV-001), and
    /// the authority of who confirms over the units the rows of the job name. A scope that is not empty does not prove that authority: unless it is the
    /// whole tenant, each unit must be in it, and without the units (<paramref name="units"/> null: a file missing or changed, P-11, or no plan) it is not
    /// demonstrable and the job halts with <c>AuthorNotAllowed</c>. Read in the transaction of the transition, under the lock and before its
    /// compare-and-set, as the proof of zero effects.
    /// </summary>
    public async Task<string?> BlockAsync(
        string kind,
        string? mode,
        string failure,
        Guid? requestedBy,
        Guid? resumedBy,
        IReadOnlyCollection<ImportUnit>? units,
        CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled || !string.Equals(kind, "Employees", StringComparison.Ordinal) || !ModeFits(mode, failure))
        {
            return ImportHaltReasons.ApplyNotAvailable;
        }

        if (!await dpa.IsAcceptedAsync(cancellationToken).ConfigureAwait(false))
        {
            return ImportHaltReasons.DpaNotAccepted;
        }

        if ((resumedBy ?? requestedBy) is not { } author || await ScopeAsync(UserId.From(author), cancellationToken).ConfigureAwait(false) is not { } scope)
        {
            return ImportHaltReasons.AuthorNotAllowed;
        }

        if (scope.IsWholeTenant)
        {
            return null;
        }

        if (units is not { Count: > 0 })
        {
            return ImportHaltReasons.AuthorNotAllowed;
        }

        foreach (var unit in units)
        {
            if (!await EmployeeRules.ReachesAsync(context, scope, unit.EmployerId, unit.WorkSiteId, unit.DepartmentId, cancellationToken).ConfigureAwait(false))
            {
                return ImportHaltReasons.AuthorNotAllowed;
            }
        }

        return null;
    }

    private static bool ModeFits(string? mode, string failure) => failure switch
    {
        ImportHaltReasons.RowsNotValid => mode == ImportApplyRules.AllOrNothing,
        ImportHaltReasons.NoRowApplied => mode == ImportApplyRules.ValidOnly,
        _ => mode is ImportApplyRules.AllOrNothing or ImportApplyRules.ValidOnly,
    };

    // The scope of Organization.Manage of the author now, from their membership and their valid roles (D54, as ReportExportGenerator). SUPUESTO: their roles
    // count as in a session with a second factor, because every role that holds Organization.Manage asks for one (SEC-024) and the admission came from such
    // a session (as ReassignApproval does for Approval.Decide).
    public async Task<EmployeeScope?> ScopeAsync(UserId author, CancellationToken cancellationToken)
    {
        var access = await people.ReadAsync(author, cancellationToken).ConfigureAwait(false);
        if (access.Status != TenantMemberStatus.Active)
        {
            return null;
        }

        var (scope, held) = await PermissionReach.ResolveAsync(
            PermissionReach.Counting(access.Roles, multiFactor: true),
            Permissions.OrganizationManage,
            PermissionCondition.None,
            audience: null,
            _ => ValueTask.FromResult(access.Employee),
            reach.GetAsync,
            cancellationToken).ConfigureAwait(false);
        return held && !scope.IsNothing ? scope : null;
    }
}

internal sealed class ApplyImportRowHandler(
    OrganizationDbContext context, IFieldEncryptor encryptor, IAuditTrail audit, TimeProvider timeProvider, IClock clock)
    : ICommandHandler<ApplyImportRowCommand, ImportApplyStep>
{
    public async Task<Result<ImportApplyStep>> Handle(ApplyImportRowCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = ImportClock.Now(timeProvider);
        if (!await ImportApplyRules.RenewCoveredAsync(context, command.ImportId, command.AttemptId, now, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.AttemptLost();
        }

        var (conflict, inForce) = await ImportApplyRules.CheckAsync(context, command.ImportId, command.Kind, command.AdmissionSequence, command.Row, cancellationToken)
            .ConfigureAwait(false);
        if (conflict)
        {
            // 06, point 4: the check and the mark commit together; no effect.
            await ImportApplyRules.MarkAsync(context, command.ImportId, command.Row.RowNumber, ImportVocabulary.IsolatedRow, null, null, cancellationToken)
                .ConfigureAwait(false);
            return new ImportApplyStep(ImportApplyOutcome.Isolated);
        }

        if (inForce)
        {
            return Error.Conflict(ImportApplyRules.RowIsUpdateCode, "La fila actualiza a un trabajador vigente: esta parte todavía no aplica actualizaciones.");
        }

        var registered = await ImportApplyRules.RegisterAsync(
                context, encryptor, audit, timeProvider, clock, command.ImportId, command.Author, command.Scope, command.Row, cancellationToken)
            .ConfigureAwait(false);
        if (registered.IsFailure)
        {
            // A failed result: the transaction rolls the row back whole (a failed save may have left part of the batch), and the context of the job forgets
            // what it tracked of it, so the next row never saves it again; the caller marks it.
            context.ChangeTracker.Clear();
            return registered.Error!;
        }

        await ImportApplyRules.AdvanceAsync(context, command.ImportId, 1, now, cancellationToken).ConfigureAwait(false);
        return new ImportApplyStep(ImportApplyOutcome.Applied);
    }
}

internal sealed class ApplyAllImportRowsHandler(
    OrganizationDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IFieldEncryptor encryptor,
    IAuditTrail audit,
    ImportCommitAuthority authority,
    TimeProvider timeProvider,
    IClock clock,
    IOptions<ImportTurnOptions> options)
    : ICommandHandler<ApplyAllImportRowsCommand, ImportApplyStep>
{
    public async Task<Result<ImportApplyStep>> Handle(ApplyAllImportRowsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = ImportClock.Now(timeProvider);

        // The checks first (they only read, and lock the natural keys): a halt takes the lock of the tenant before its first write, in the order of every
        // other writer of the turn (the lock, then the job), so it never waits for the lock while holding the row of the job.
        var conflicts = new List<int>();
        var updates = false;
        foreach (var row in command.Rows)
        {
            var (conflict, inForce) = await ImportApplyRules.CheckAsync(context, command.ImportId, command.Kind, command.AdmissionSequence, row, cancellationToken)
                .ConfigureAwait(false);
            if (conflict)
            {
                conflicts.Add(row.RowNumber);
            }

            updates |= inForce;
        }

        var refusals = command.Refusals;
        if (await ImportApplyRules.ConflictingAsync(context, command.ImportId, command.Kind, command.AdmissionSequence, refusals, cancellationToken)
                .ConfigureAwait(false) is { Count: > 0 } conflicting)
        {
            conflicts.AddRange(conflicting);
            refusals = [.. refusals.Where(refusal => !conflicting.Contains(refusal.RowNumber))];
        }

        // 06, point 5: with a row in conflict the one transaction keeps only evidence and control, and never Failed although another row stopped being
        // valid. Without conflicts, a row that is not valid (now, or since the validation) means no row applies.
        var stored = await context.ImportJobRows.AnyAsync(
            row => row.ImportJobId == command.ImportId && row.Status == ImportVocabulary.ErrorRow, cancellationToken).ConfigureAwait(false);
        var halt = conflicts.Count > 0 ? ImportHaltReasons.KeyConflict
            : stored || refusals.Count > 0 ? ImportHaltReasons.RowsNotValid
            : updates ? ImportHaltReasons.ApplyNotAvailable
            : null;
        if (halt is not null)
        {
            if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
            {
                return ImportValidationRules.LockNotGranted();
            }

            if (!await ImportApplyRules.RenewAsync(context, command.ImportId, command.AttemptId, now, cancellationToken).ConfigureAwait(false))
            {
                return ImportValidationRules.AttemptLost();
            }

            foreach (var number in conflicts)
            {
                await ImportApplyRules.MarkAsync(context, command.ImportId, number, ImportVocabulary.IsolatedRow, null, null, cancellationToken).ConfigureAwait(false);
            }

            await ImportApplyRules.RefuseAsync(context, command.ImportId, refusals, cancellationToken).ConfigureAwait(false);
            if (halt == ImportHaltReasons.RowsNotValid)
            {
                // 06, Fallo de la confirmación (P-10): an AllOrNothing without conflicts and with a row not valid applied none; with the zero effects
                // proven here it fails, keeping its rows with their errors.
                return ImportApplyRules.Ended(
                    await ImportCommitTurnRules.FailOrHaltAsync(
                            context, outbox, audit, authority, command.ImportId, command.AttemptId, null, halt, now, options.Value.PhaseTimeout, cancellationToken, units: command.Units)
                        .ConfigureAwait(false));
            }

            return await ImportCommitTurnRules.HaltAsync(
                    context, outbox, audit, command.ImportId, command.AttemptId, null, halt, now, options.Value.PhaseTimeout, cancellationToken)
                .ConfigureAwait(false)
                ? new ImportApplyStep(ImportApplyOutcome.Halted, halt)
                : ImportValidationRules.AttemptLost();
        }

        if (!await ImportApplyRules.RenewCoveredAsync(context, command.ImportId, command.AttemptId, now, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.AttemptLost();
        }

        foreach (var row in command.Rows)
        {
            var registered = await ImportApplyRules.RegisterAsync(
                    context, encryptor, audit, timeProvider, clock, command.ImportId, command.Author, command.Scope, row, cancellationToken)
                .ConfigureAwait(false);
            if (registered.IsFailure)
            {
                // Every row or none: the exception rolls back the registrations already saved in this transaction.
                context.ChangeTracker.Clear();
                throw new ImportRowRefusedException(row.RowNumber, registered.Error!);
            }
        }

        await ImportApplyRules.AdvanceAsync(context, command.ImportId, command.Rows.Count, now, cancellationToken).ConfigureAwait(false);
        return new ImportApplyStep(ImportApplyOutcome.Applied);
    }
}

internal sealed class RefuseImportRowsHandler(
    OrganizationDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    ImportCommitAuthority authority,
    TimeProvider timeProvider,
    IOptions<ImportTurnOptions> options)
    : ICommandHandler<RefuseImportRowsCommand, ImportApplyStep>
{
    public async Task<Result<ImportApplyStep>> Handle(RefuseImportRowsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.HaltReason is { } reason && !ImportHaltReasons.IsKnown(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "A halt reason outside the closed list of the imports.");
        }

        var now = ImportClock.Now(timeProvider);
        if (command.HaltReason is not null && !await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        if (!await ImportApplyRules.RenewAsync(context, command.ImportId, command.AttemptId, now, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.AttemptLost();
        }

        // 06, point 4: a refused row in conflict with a confirmation admitted before is isolated, never an error; point 5: then the halt is KeyConflict.
        var conflicting = await ImportApplyRules.ConflictingAsync(
                context, command.ImportId, command.Kind, command.AdmissionSequence, command.Refusals, cancellationToken)
            .ConfigureAwait(false);
        foreach (var number in conflicting)
        {
            await ImportApplyRules.MarkAsync(context, command.ImportId, number, ImportVocabulary.IsolatedRow, null, null, cancellationToken).ConfigureAwait(false);
        }

        await ImportApplyRules.RefuseAsync(
                context, command.ImportId, [.. command.Refusals.Where(refusal => !conflicting.Contains(refusal.RowNumber))], cancellationToken)
            .ConfigureAwait(false);
        if (command.HaltReason is null)
        {
            return new ImportApplyStep(ImportApplyOutcome.Applied);
        }

        var halt = conflicting.Count > 0 ? ImportHaltReasons.KeyConflict : command.HaltReason;
        if (halt == ImportHaltReasons.RowsNotValid)
        {
            return ImportApplyRules.Ended(
                await ImportCommitTurnRules.FailOrHaltAsync(
                        context, outbox, audit, authority, command.ImportId, command.AttemptId, null, halt, now, options.Value.PhaseTimeout, cancellationToken, units: command.Units)
                    .ConfigureAwait(false));
        }

        return await ImportCommitTurnRules.HaltAsync(
                context, outbox, audit, command.ImportId, command.AttemptId, null, halt, now, options.Value.PhaseTimeout, cancellationToken)
            .ConfigureAwait(false)
            ? new ImportApplyStep(ImportApplyOutcome.Halted, halt)
            : ImportValidationRules.AttemptLost();
    }
}

internal sealed class CloseImportCommitHandler(
    OrganizationDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    ImportCommitAuthority authority,
    TimeProvider timeProvider,
    IOptions<ImportTurnOptions> options)
    : ICommandHandler<CloseImportCommitCommand, ImportApplyStep>
{
    public async Task<Result<ImportApplyStep>> Handle(CloseImportCommitCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        var now = ImportClock.Now(timeProvider);
        if (!await ImportApplyRules.RenewAsync(context, command.ImportId, command.AttemptId, now, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.AttemptLost();
        }

        var job = await context.ImportJobs.AsNoTracking().Where(row => row.Id == command.ImportId)
            .Select(static row => new { row.Kind, row.FileSha256, row.CommitMode, row.AppliedRows, row.ProvenanceVersion })
            .SingleAsync(cancellationToken).ConfigureAwait(false);
        var rows = await context.ImportJobRows.AsNoTracking().Where(row => row.ImportJobId == command.ImportId)
            .Select(static row => new { row.Status, row.NormalizedJson }).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (rows.Exists(static row => row.Status == ImportVocabulary.ValidRow))
        {
            // The caller closes once every row was evaluated: a pending row here is a bug, never a Committed without its effects.
            throw new InvalidOperationException("A confirmation closed with rows still pending.");
        }

        // 06, Efectos parciales o inciertos: the reconciliation decides the state, not the count in memory.
        var applied = rows.Where(static row => row.Status == ImportVocabulary.AppliedRow).Select(static row => row.NormalizedJson).ToList();
        var squares = await ImportApplyRules.SquaresAsync(
                context, command.ImportId, job.ProvenanceVersion, [.. rows.Select(static row => (row.Status, row.NormalizedJson))], job.AppliedRows, cancellationToken)
            .ConfigureAwait(false);
        var halt = rows.Exists(static row => row.Status == ImportVocabulary.IsolatedRow) ? ImportHaltReasons.KeyConflict
            : !squares ? ImportHaltReasons.EffectsNotReconciled
            : applied.Count == 0 && job.CommitMode == ImportApplyRules.AllOrNothing ? ImportHaltReasons.RowsNotValid
            : applied.Count == 0 ? ImportHaltReasons.NoRowApplied
            : null;
        if (halt is ImportHaltReasons.RowsNotValid or ImportHaltReasons.NoRowApplied)
        {
            // 06, Fallo de la confirmación (P-10): nothing applied and nothing isolated; with the zero effects proven here it fails.
            return ImportApplyRules.Ended(
                await ImportCommitTurnRules.FailOrHaltAsync(
                        context, outbox, audit, authority, command.ImportId, command.AttemptId, null, halt, now, options.Value.PhaseTimeout, cancellationToken, units: command.Units)
                    .ConfigureAwait(false));
        }

        if (halt is not null)
        {
            return await ImportCommitTurnRules.HaltAsync(
                    context, outbox, audit, command.ImportId, command.AttemptId, null, halt, now, options.Value.PhaseTimeout, cancellationToken)
                .ConfigureAwait(false)
                ? new ImportApplyStep(ImportApplyOutcome.Halted, halt)
                : ImportValidationRules.AttemptLost();
        }

        var committed = await context.ImportJobs
            .Where(row => row.Id == command.ImportId && row.Status == ImportVocabulary.Committing && row.HaltedAtUtc == null && row.AttemptId == command.AttemptId
                && row.AppliedRows == applied.Count)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, ImportVocabulary.Committed)
                    .SetProperty(row => row.AttemptId, (Guid?)null)
                    .SetProperty(row => row.LastProgressAtUtc, now)
                    .SetProperty(row => row.UpdatedAtUtc, now),
                cancellationToken)
            .ConfigureAwait(false);
        if (committed != 1)
        {
            return ImportValidationRules.AttemptLost();
        }

        // 06, Recibo de aplicación: in the same transaction, without personal data, the CSV or rows; it keeps refusing the file once the job is purged.
        context.ImportReceipts.Add(new ImportReceipt
        {
            ImportJobId = command.ImportId,
            Kind = job.Kind,
            FileSha256 = job.FileSha256,
            CommitMode = job.CommitMode!,
            AppliedRows = applied.Count,
            CommittedAtUtc = now,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync(
                new AuditRecord(OrganizationAudit.Actions.ImportCommitted, OrganizationAudit.Entities.ImportJob, command.ImportId.ToString("D"))
                {
                    Scope = new JsonObject { ["mode"] = job.CommitMode, ["appliedRows"] = applied.Count },
                },
                cancellationToken)
            .ConfigureAwait(false);
        await ImportValidationRules.ReleaseAsync(context, outbox, now, options.Value.PhaseTimeout, cancellationToken).ConfigureAwait(false);
        ImportCommitTurnRules.Count("committed");
        return new ImportApplyStep(ImportApplyOutcome.Committed);
    }
}

internal sealed class ReconcileImportCommitHandler(
    OrganizationDbContext context, ITenantContext tenantContext, IOutbox outbox, IAuditTrail audit, TimeProvider timeProvider, IOptions<ImportTurnOptions> options)
    : ICommandHandler<ReconcileImportCommitCommand, ImportApplyStep>
{
    public async Task<Result<ImportApplyStep>> Handle(ReconcileImportCommitCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        var now = ImportClock.Now(timeProvider);
        if (!await ImportApplyRules.RenewAsync(context, command.ImportId, command.AttemptId, now, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.AttemptLost();
        }

        var job = await context.ImportJobs.AsNoTracking().Where(row => row.Id == command.ImportId)
            .Select(static row => new { row.AppliedRows, row.ProvenanceVersion }).SingleAsync(cancellationToken).ConfigureAwait(false);
        // Every row of the job, by status: the evidence outside Applied counts too (condition 5), whatever AppliedRows and the marks say.
        var rows = await context.ImportJobRows.AsNoTracking().Where(row => row.ImportJobId == command.ImportId)
            .Select(static row => new { row.Status, row.NormalizedJson }).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (await ImportApplyRules.SquaresAsync(
                context, command.ImportId, job.ProvenanceVersion, [.. rows.Select(static row => (row.Status, row.NormalizedJson))], job.AppliedRows, cancellationToken)
            .ConfigureAwait(false))
        {
            return new ImportApplyStep(ImportApplyOutcome.Reconciled);
        }

        return await ImportCommitTurnRules.HaltAsync(
                context, outbox, audit, command.ImportId, command.AttemptId, null, ImportHaltReasons.EffectsNotReconciled, now, options.Value.PhaseTimeout,
                cancellationToken)
            .ConfigureAwait(false)
            ? new ImportApplyStep(ImportApplyOutcome.Halted, ImportHaltReasons.EffectsNotReconciled)
            : ImportValidationRules.AttemptLost();
    }
}
