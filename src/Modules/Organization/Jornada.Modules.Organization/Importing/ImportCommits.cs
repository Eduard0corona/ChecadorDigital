using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Organization.Structure;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Jornada.Modules.Organization.Importing;

/// <summary>The body of <c>POST /imports/{id}/commit</c> (07 §3 API-Admin-Organization).</summary>
/// <param name="Mode"><c>ValidOnly</c> (only the valid rows) or <c>AllOrNothing</c> (every row or none).</param>
internal sealed record ImportCommitDraft(string? Mode);

/// <summary>
/// The admission of the confirmation of an import (07 <c>POST /imports/{id}/commit</c>; 06 ENT-ImportJob, Transiciones and Admisión; RF-ADM-007 CA2;
/// BLK-F1-009 part 9g-1). In one transaction, under the lock <c>imports:{TenantId}</c>: increments the admission counter of the tenant
/// (<c>org.ImportAdmissionCounter</c>, never a <c>MAX</c> over <c>ImportJob</c>) and moves the job from <c>Validated</c> to <c>Committing</c> with a
/// compare-and-set on the state and the 24 h since the upload (<c>CreatedAtUtc &gt; now − ValidityTerm</c>), fixing <c>CommitMode</c>,
/// <c>CommitRequestedByUserId</c>, <c>CommitRequestedAtUtc</c>, <c>AdmissionSequence</c> and <c>QueuedAtUtc</c> with <c>AttemptId</c> null. If the
/// compare-and-set misses, 409 <c>InvalidStateTransition</c> and the failure rolls the whole transaction back, the increment included (the transaction
/// of the dispatcher commits only a successful result). The same transaction enqueues <c>ImportCommitJob</c> through the outbox
/// (<see cref="ImportCommitRequestedV1"/>, part 9g-3a), so the request and the admission commit or roll back together; the job takes the turn of the tenant
/// in its order (06, Orden de toma), never this request.
/// <para>
/// The same request resumes a confirmation halted in <c>Committing</c> (06 ENT-ImportJob, Detención en <c>Committing</c> and Concurrencia de la
/// reanudación; part 9g-2): a compare-and-set on the halt with the same mode (<c>Status = 'Committing' AND HaltedAtUtc IS NOT NULL AND CommitMode =
/// @mode</c>) fixes <c>CommitResumedByUserId</c> and <c>QueuedAtUtc</c>, leaves <c>AttemptId</c> null, clears <c>HaltReason</c> and <c>HaltedAtUtc</c>
/// and records <c>ImportCommitResumed</c> and enqueues <c>ImportCommitJob</c> in the same transaction (part 9g-3a); it never touches <c>AdmissionSequence</c>, <c>CommitRequestedByUserId</c>, <c>CommitRequestedAtUtc</c>,
/// <c>CommitMode</c> nor the counter, and it does not check the 24 h of the upload (they count only before <c>Committing</c>).
/// </para>
/// </summary>
/// <param name="Author">Who asks for the confirmation.</param>
/// <param name="Scope">The scope of <see cref="Author"/> with <c>Organization.Manage</c> (<see cref="ImportUploadRules.MayRead"/>).</param>
/// <param name="ImportId">The import.</param>
/// <param name="Draft">The body.</param>
internal sealed record CommitImportCommand(UserId Author, EmployeeScope Scope, Guid ImportId, ImportCommitDraft? Draft) : ICommand<ImportView>;

/// <summary>The words of the admission of a confirmation.</summary>
internal static class ImportCommitRules
{
    /// <summary>The field of the body with the mode.</summary>
    public const string ModeField = "mode";

    /// <summary>
    /// The code of a lock of the tenant that did not come in time: nothing was decided nor written. <c>SUPUESTO:</c> the endpoint answers it with a 503
    /// and <c>Retry-After</c> because the contention is transient and a retry in a moment may get the lock, not because of the keys: the idempotency store
    /// already forgets an error answer of a request whose command did not commit (<c>SqlIdempotencyStore.CompleteAsync</c> drops an in-progress record
    /// with a status of 400 or more), so a 409 without effects would not be kept for the key either. 07 names no code for it.
    /// </summary>
    public const string LockNotGrantedCode = "ImportCommitLockNotGranted";

    public static Error LockNotGranted() =>
        Error.Conflict(LockNotGrantedCode, "Otra operación de las importaciones de tu organización sigue en curso; reintenta en unos segundos.");

    public static Error NotAdmitted() =>
        Error.Conflict(
            EmployeeVocabulary.InvalidStateTransition,
            "La importación no se puede confirmar ni reanudar: no está validada, ya se está confirmando o ya terminó, pasaron 24 horas desde que se "
            + "subió, o está detenida con otro modo.");
}

internal sealed class CommitImportValidator : IValidator<CommitImportCommand>
{
    public IReadOnlyList<Error> Validate(CommitImportCommand instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        return ImportVocabulary.CommitModes.Contains(instance.Draft?.Mode, StringComparer.Ordinal)
            ? []
            : [EmployerRules.Invalid(ImportCommitRules.ModeField, $"El modo de la confirmación es {string.Join(" o ", ImportVocabulary.CommitModes)}.")];
    }
}

internal sealed class CommitImportHandler(
    OrganizationDbContext context, ITenantContext tenantContext, IAuditTrail audit, IOutbox outbox, IDpaStatus dpa, TimeProvider timeProvider)
    : ICommandHandler<CommitImportCommand, ImportView>
{
    public async Task<Result<ImportView>> Handle(CommitImportCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // SUPUESTO: the rows of a file of workers enter the tenant with the confirmation, so it needs the agreement in force like the upload (PRV-001); 06
        // and 07 do not say it for the commit.
        if (await DpaGuard.RefusalAsync(dpa, cancellationToken).ConfigureAwait(false) is { } noDpa)
        {
            return noDpa;
        }

        // 06 Admisión: the lock first, so the admissions of a tenant are serialized and the counter is read and written by one at a time.
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportCommitRules.LockNotGranted();
        }

        // After the lock: the real hour of the admission, never adjusted to be after another one (06: it does not decide the precedence).
        var now = ImportClock.Now(timeProvider);
        var job = await context.ImportJobs.AsNoTracking()
            .Where(row => row.Id == command.ImportId)
            .Select(static row => new { row.CreatedByUserId, row.HaltReason, row.AdmissionSequence, row.CommitRequestedByUserId })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (job is null || !ImportUploadRules.MayRead(command.Scope, job.CreatedByUserId, command.Author))
        {
            return Error.NotFound(ErrorCodes.NotFound, "No existe esa importación.");
        }

        var mode = command.Draft!.Mode!;
        var author = command.Author;

        // 06 Concurrencia de la reanudación: first the compare-and-set on the halt, with the mode asked equal to the one fixed at the admission (CommitMode
        // never changes). It does not take the turn: the job waits again with a turn of its own (QueuedAtUtc now, AttemptId null) and keeps its
        // AdmissionSequence, its requester and the hour of its admission. The halt reason read above must still be the one there, so the audit names the
        // reason this request cleared (a halt is fixed only on a job not halted, and two resumptions are serialized by the lock).
        var haltReason = job.HaltReason;
        var resumed = await context.ImportJobs
            .Where(row => row.Id == command.ImportId
                && row.Status == ImportVocabulary.Committing
                && row.HaltedAtUtc != null
                && row.CommitMode == mode
                && row.HaltReason == haltReason)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.CommitResumedByUserId, author.Value)
                    .SetProperty(row => row.QueuedAtUtc, now)
                    .SetProperty(row => row.AttemptId, (Guid?)null)
                    .SetProperty(row => row.HaltReason, (string?)null)
                    .SetProperty(row => row.HaltedAtUtc, (DateTime?)null)
                    .SetProperty(row => row.UpdatedAtUtc, now)
                    .SetProperty(row => row.UpdatedByUserId, (UserId?)author),
                cancellationToken)
            .ConfigureAwait(false);
        if (resumed == 1)
        {
            // The actor is who resumes (the user of the request); the scope names the original requester, never rewriting its ImportCommitRequested.
            await audit.RecordAsync(
                    new AuditRecord(OrganizationAudit.Actions.ImportCommitResumed, OrganizationAudit.Entities.ImportJob, command.ImportId.ToString("D"))
                    {
                        Scope = new JsonObject
                        {
                            ["mode"] = mode,
                            ["admissionSequence"] = job.AdmissionSequence,
                            ["haltReason"] = haltReason,
                            ["requestedByUserId"] = job.CommitRequestedByUserId?.ToString("D"),
                        },
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            // 06 Concurrencia de la reanudación: "registra ImportCommitResumed y encola ImportCommitJob", in this same transaction (part 9g-3a). A 409 above
            // enqueues nothing, so concurrent resumptions enqueue one confirmation.
            outbox.Add(new ImportCommitRequestedV1(command.ImportId));
            return await ViewAsync(command.ImportId, cancellationToken).ConfigureAwait(false);
        }

        // Not a halted confirmation with this mode: the admission of a Validated import. The next position of the tenant from its persistent counter (06,
        // Contador de admisión), read under the lock: never a MAX over ImportJob, whose rows are purged. If the compare-and-set below misses, the failure
        // rolls this increment back with the transaction, so no job takes or loses a position (the sequence admits gaps only from purges and errors after
        // the commit).
        var last = await context.ImportAdmissionCounters.AsNoTracking()
            .Select(static counter => (long?)counter.LastAdmissionSequence)
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var sequence = (last ?? 0) + 1;
        if (last is null)
        {
            context.ImportAdmissionCounters.Add(new ImportAdmissionCounter { LastAdmissionSequence = sequence });
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await context.ImportAdmissionCounters
                .ExecuteUpdateAsync(setters => setters.SetProperty(counter => counter.LastAdmissionSequence, sequence), cancellationToken)
                .ConfigureAwait(false);
        }

        // 06 Transiciones: the compare-and-set on the state and the term (the same clock as the expiry, with the complementary side), so a commit after the
        // 24 h is refused even if ImportMaintenanceJob has not expired the job yet.
        var expiresBefore = now - ImportVocabulary.ValidityTerm;
        var admitted = await context.ImportJobs
            .Where(row => row.Id == command.ImportId && row.Status == ImportVocabulary.Validated && row.CreatedAtUtc > expiresBefore)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Status, ImportVocabulary.Committing)
                    .SetProperty(row => row.CommitMode, mode)
                    .SetProperty(row => row.CommitRequestedByUserId, author.Value)
                    .SetProperty(row => row.CommitRequestedAtUtc, now)
                    .SetProperty(row => row.AdmissionSequence, sequence)
                    .SetProperty(row => row.ProvenanceVersion, (byte?)ImportVocabulary.ProvenanceVersion)
                    .SetProperty(row => row.QueuedAtUtc, now)
                    .SetProperty(row => row.AttemptId, (Guid?)null)
                    .SetProperty(row => row.UpdatedAtUtc, now)
                    .SetProperty(row => row.UpdatedByUserId, (UserId?)author),
                cancellationToken)
            .ConfigureAwait(false);
        if (admitted != 1)
        {
            // Not Validated (committing and not halted, halted with another mode, finished, failed, expired) or past its term: no effect, the increment
            // rolls back with the failure.
            return ImportCommitRules.NotAdmitted();
        }

        await audit.RecordAsync(
                new AuditRecord(OrganizationAudit.Actions.ImportCommitRequested, OrganizationAudit.Entities.ImportJob, command.ImportId.ToString("D"))
                {
                    Scope = new JsonObject { ["mode"] = mode, ["admissionSequence"] = sequence },
                },
                cancellationToken)
            .ConfigureAwait(false);

        // 06 Concurrencia: the transition happens "antes de responder y de encolar ImportCommitJob", in this same transaction (part 9g-3a): a rollback takes
        // the request back with the admission, and a 409 enqueues nothing. The job takes the turn when it is its own (06, Orden de toma).
        outbox.Add(new ImportCommitRequestedV1(command.ImportId));
        return await ViewAsync(command.ImportId, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ImportView> ViewAsync(Guid importId, CancellationToken cancellationToken)
    {
        var updated = await context.ImportJobs.AsNoTracking().SingleAsync(row => row.Id == importId, cancellationToken).ConfigureAwait(false);
        return ImportView.Of(updated);
    }
}
