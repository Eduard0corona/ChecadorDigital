using System.Data;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Idempotency;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Organization.Importing;

/// <summary>
/// The limits of the uploads of a tenant of the policy <c>imports</c> (07 §1.7, D57; resolution of the owner of 12-dic-2026, S-09), counted in SQL under
/// the lock of the tenant so they hold across instances, from the section <c>RateLimiting:Imports</c> (the same one where the host reads the limit of each
/// instance). Defaults are the initial operating values of 07; they are reviewed with measurement and never relaxed without evidence.
/// </summary>
internal sealed class ImportUploadLimits
{
    /// <summary>The section of the configuration.</summary>
    public const string Section = "RateLimiting:Imports";

    /// <summary>Uploads a tenant starts in an hour (07: 10).</summary>
    public int UploadsPerHour { get; set; } = 10;

    /// <summary>Uploads of a tenant streaming at the same time, with their lease in force (07: 2).</summary>
    public int UploadsInProgress { get; set; } = 2;

    /// <summary>
    /// The seconds of the lease of a reservation and of its <c>Idempotency-Key</c>, renewed while the file is read. <c>SUPUESTO</c>: 07 and 06 fix no
    /// value; 2 minutes covers a pause of the client and lets <c>ImportMaintenanceJob</c> see a dead upload soon.
    /// </summary>
    public int LeaseSeconds { get; set; } = 120;

    /// <summary>
    /// The <c>Retry-After</c> of a 429 for the uploads in progress, in seconds: an operating estimate, never a promise that a place is free (a lease can be
    /// renewed). Resolution of the owner on PA 10 (comment 8066714140): 30 s by default, configurable.
    /// </summary>
    public int InProgressRetryAfterSeconds { get; set; } = 30;

    /// <summary>The window of <see cref="UploadsPerHour"/>, sliding over the instant each reservation started.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    /// <summary>Whether the values make sense (validated when the host starts).</summary>
    public bool IsValid =>
        UploadsPerHour is >= 1 and <= 10_000 && UploadsInProgress is >= 1 and <= 100 && LeaseSeconds is >= 10 and <= 3_600
        && InProgressRetryAfterSeconds is >= 1 and <= 3_600;

    /// <summary>The lease as a span.</summary>
    public TimeSpan Lease => TimeSpan.FromSeconds(LeaseSeconds);

    /// <summary>
    /// The <c>Retry-After</c> of a 429 for the uploads of the hour (resolution of the owner on PA 10, comment 8066714140): the whole seconds until the
    /// reservation that must leave the window does, <c>max(1, ceil((StartedAtUtc + 1 h - now).TotalSeconds))</c>, with the <paramref name="nowUtc"/> of the
    /// refusal. At that instant the reservation no longer counts (the window holds those started after <c>now - 1 h</c>), so a retry then is admitted
    /// unless another request took the place first.
    /// </summary>
    /// <param name="leavingStartedAtUtc">The start of the reservation that must leave the window (<see cref="ReserveImportUploadHandler"/>).</param>
    /// <param name="nowUtc">The instant of the refusal.</param>
    public static int PerHourRetryAfterSeconds(DateTime leavingStartedAtUtc, DateTime nowUtc) =>
        (int)Math.Max(1, Math.Ceiling((leavingStartedAtUtc + Window - nowUtc).TotalSeconds));
}

/// <summary>
/// Whether <c>POST /imports</c> admits uploads, from the section <c>Imports</c> (key <c>Imports:Enabled</c>). Off by default: the resolution of the owner on
/// PA 8 (comment 8066714140) admits no kind that can only stay in <c>Uploaded</c> or <c>Validated</c> without a real commit, and puts <c>Employees</c> before
/// real users only once 9f-2b, 9f-2c and 9g are closed and the staging gate of D57 passed. No environment turns it on until then (Bicep and appsettings
/// leave it out); the tests that upload turn it on.
/// </summary>
internal sealed class ImportOptions
{
    /// <summary>The section of the configuration (the same one as <c>Imports:ContainerUri</c>).</summary>
    public const string Section = "Imports";

    /// <summary>Whether uploads are admitted. False by default.</summary>
    public bool Enabled { get; set; }
}

/// <summary>A reservation of an upload: its id and the end of its lease.</summary>
internal sealed record ImportUploadReservation(Guid UploadId, DateTime LeaseUntilUtc);

/// <summary>
/// The answer of the admission of an upload: its reservation, or the 429 of a limit of the tenant with the seconds to wait, computed under the lock and with
/// the instant of the refusal, which travel to the response (resolution of the owner on PA 10). Nothing is written when it is refused.
/// </summary>
/// <param name="Reservation">The reservation, when admitted.</param>
/// <param name="Refusal">The 429 <c>RateLimited</c>, with the reason <c>UploadsInProgress</c> or <c>UploadsPerHour</c>, when refused.</param>
/// <param name="RetryAfterSeconds">The <c>Retry-After</c> of the refusal.</param>
internal sealed record ImportUploadAdmission(ImportUploadReservation? Reservation, Error? Refusal, int RetryAfterSeconds)
{
    public static ImportUploadAdmission Admitted(ImportUploadReservation reservation) => new(reservation, null, 0);

    public static ImportUploadAdmission Refused(Error refusal, int retryAfterSeconds) => new(null, refusal, retryAfterSeconds);
}

/// <summary>
/// Reserves an upload (07 §1.11 step 2; 06 ENT-ImportJob, Reserva de subida): under the lock <c>imports:{TenantId}</c>, counts the uploads of the tenant
/// streaming with their lease in force and those started in the last hour, and inserts the reservation with the path of its future blob before the first
/// byte reaches Blob. Past a limit, 429 <c>RateLimited</c> with the reason <c>UploadsInProgress</c> or <c>UploadsPerHour</c>, before the body is read.
/// </summary>
/// <remarks>
/// Resolution of the owner on PA 9 (comment 8066714140): a persisted reservation is one admission. It counts in the hour by its <c>StartedAtUtc</c>,
/// whatever becomes of it (completed, aborted or its lease ended), and it stops counting as in progress once it is not streaming or its lease ended.
/// Renewing the lease never changes <c>StartedAtUtc</c>, and deleting the blob never deletes the reservation. A request refused before this command (no
/// authorization, a 413 declared beforehand, a 429, a key in progress) or by it (a 429) creates no admission.
/// </remarks>
/// <param name="Author">Who uploads.</param>
/// <param name="BlobPath">The path of the blob, under the prefix of the tenant.</param>
internal sealed record ReserveImportUploadCommand(UserId Author, string BlobPath) : ICommand<ImportUploadAdmission>;

/// <summary>Renews the lease of a reservation and of its <c>Idempotency-Key</c> (06: the same compare-and-set); a failure aborts the upload.</summary>
/// <param name="UploadId">The reservation.</param>
/// <param name="Key">The <c>Idempotency-Key</c> this request reserved, or null when it found the key already confirmed (it only reads to compare).</param>
/// <param name="KeyStartedAtUtc">The identity of the reservation of the key this request took.</param>
internal sealed record RenewImportUploadCommand(Guid UploadId, Guid? Key, DateTime KeyStartedAtUtc) : ICommand<DateTime>;

/// <summary>
/// Closes an upload with its job (07 §1.11 step 4): under the lock of the tenant, refuses a file that already has a live or confirmed import or a receipt
/// (409 <c>ImportAlreadyExists</c>), closes the reservation and confirms the <c>Idempotency-Key</c> as compare-and-sets on what this request took, and
/// creates the job in <c>Uploaded</c>, all in one transaction. If a compare-and-set misses (the lease ended), nothing is created.
/// </summary>
/// <param name="Author">Who uploads.</param>
/// <param name="Scope">The scope of the author with <c>Organization.Manage</c>, to decide whether a 409 may name the existing import.</param>
/// <param name="UploadId">The reservation.</param>
/// <param name="JobId">The id of the new job (the one of the stored response).</param>
/// <param name="Kind">The kind of import.</param>
/// <param name="FileSha256">The SHA-256 of the file, computed while it was written.</param>
/// <param name="Key">The <c>Idempotency-Key</c>.</param>
/// <param name="KeyStartedAtUtc">The identity of the reservation of the key this request took.</param>
/// <param name="RequestHash">The hash of the request (<see cref="ImportRequestHash"/>).</param>
/// <param name="Response">The response of the request, which the key repeats.</param>
/// <param name="UploadedAtUtc">The instant of the upload the response shows: the creation and the start of the wait of the job.</param>
internal sealed record CompleteImportUploadCommand(
    UserId Author,
    EmployeeScope Scope,
    Guid UploadId,
    Guid JobId,
    string Kind,
    byte[] FileSha256,
    Guid Key,
    DateTime KeyStartedAtUtc,
    byte[] RequestHash,
    StoredResponse Response,
    DateTime UploadedAtUtc) : ICommand<Guid>;

/// <summary>
/// (A) The adjudication of an abandoned upload (resolution of the owner 8067920878 on PR #533): under the lock of the tenant, a compare-and-set of this
/// reservation from <c>Streaming</c> to <c>Aborted</c> (06). True only when it did, which is what makes the file, still without a job, this request's to
/// clean. False when the reservation is no longer streaming: <c>Completed</c> with its job (the commit of SQL went through even if its answer was lost; the
/// file and the answer are the job's, 07 §1.11 step 3), or closed by another hand. A lock that did not come in time is a failure
/// (<see cref="ImportUploadRules.Lost"/>), not a false: nothing was decided, so the caller counts it as uncertain (MINOR 5055889464 of #533). The caller
/// runs it in a unit of work of its own, on a new connection and with its own limit: an answer that does not come means nothing is cleaned.
/// </summary>
/// <param name="UploadId">The reservation.</param>
internal sealed record AbortImportUploadCommand(Guid UploadId) : ICommand<bool>;

/// <summary>
/// (B) The record that the file of an aborted upload is gone (06 ENT-ImportJob: <c>FileDeletedAtUtc</c>), as a compare-and-set of the same reservation in
/// <c>Aborted</c>, without a job and without a record yet: only after its cleanup was verified, or when nothing ever reached Storage. A file that could not be
/// cleaned keeps its reference, for <c>ImportMaintenanceJob</c> (9f-2c).
/// </summary>
/// <param name="UploadId">The reservation.</param>
/// <param name="NothingStored">True when nothing of the file ever reached Storage (no block was sent), so there was nothing to clean.</param>
internal sealed record RecordImportFileDeletedCommand(Guid UploadId, bool NothingStored = false) : ICommand<bool>;

/// <summary>The lock of the imports of a tenant and the words of its refusals.</summary>
internal static class ImportUploadRules
{
    /// <summary>How long a command waits for the lock of the tenant: its transactions are short (06: never the reading of a file).</summary>
    public const int LockTimeoutMilliseconds = 10_000;

    /// <summary>The reason of the 429 for the uploads streaming at once.</summary>
    public const string InProgressReason = "UploadsInProgress";

    /// <summary>The reason of the 429 for the uploads of the hour.</summary>
    public const string PerHourReason = "UploadsPerHour";

    /// <summary>The reason of the 409 of a reservation or a key that is no longer this request's (06: answered like a key in progress, with Retry-After).</summary>
    public const string LostReason = "UploadLeaseLost";

    /// <summary>
    /// Takes, until the end of the transaction of the command, the lock <c>imports:{TenantId}</c> of 06 ENT-ImportJob (<c>sp_getapplock</c>, exclusive,
    /// owned by the transaction): with RCSI a count without it does not see a reservation another instance has not committed yet. True when granted.
    /// </summary>
    public static async Task<bool> LockAsync(OrganizationDbContext context, ITenantContext tenantContext, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("An import is of one tenant: a command runs with its tenant in scope.");
        var resource = $"imports:{tenant.Value:D}";
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = {LockTimeoutMilliseconds};",
            cancellationToken).ConfigureAwait(false);
        return result.Value is int granted && granted >= 0;
    }

    /// <summary>The 409 of a reservation or a key lost to the lease, or of a lock that did not come in time: retry in a moment.</summary>
    public static Error Lost() =>
        Error.Conflict("Conflict", "La carga ya no está reservada para esta solicitud; reintenta en unos segundos con la misma clave.").WithReason(LostReason);

    /// <summary>The 409 of a file already imported, with the import only when the caller may read it.</summary>
    public static Error AlreadyExists(Guid? visibleImportId)
    {
        var error = Error.Conflict(
            ImportVocabulary.AlreadyExistsCode,
            "Este archivo ya se importó o se está importando en tu organización: no se puede volver a subir.");
        return visibleImportId is { } id ? error.WithReference(ImportVocabulary.ExistingImportReference, id) : error;
    }

    /// <summary>Whether a person with <paramref name="scope"/> may read an import created by <paramref name="createdBy"/> (<c>GET /imports/{id}</c>).</summary>
    /// <remarks>
    /// <c>SUPUESTO</c>: an import is a file of the whole tenant, whose rows may name workers outside a narrower scope; so the person who uploaded it reads
    /// it, and otherwise only whoever reaches the whole tenant with <c>Organization.Manage</c>. 07 §2.2 says "HR, ADM" without the scope.
    /// </remarks>
    public static bool MayRead(EmployeeScope scope, UserId? createdBy, UserId viewer) => scope.IsWholeTenant || createdBy == viewer;
}

internal sealed class ReserveImportUploadHandler(
    OrganizationDbContext context, ITenantContext tenantContext, TimeProvider timeProvider, IDpaStatus dpa, IOptions<ImportUploadLimits> limits)
    : ICommandHandler<ReserveImportUploadCommand, ImportUploadAdmission>
{
    public async Task<Result<ImportUploadAdmission>> Handle(ReserveImportUploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // No data of workers enters a tenant without the agreement in force (PRV-001), and a file of workers is their data.
        if (await DpaGuard.RefusalAsync(dpa, cancellationToken).ConfigureAwait(false) is { } noDpa)
        {
            return noDpa;
        }

        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportUploadRules.Lost();
        }

        var now = ImportClock.Now(timeProvider);
        var settings = limits.Value;
        var streaming = await context.ImportUploads
            .CountAsync(upload => upload.Status == ImportVocabulary.Streaming && upload.LeaseUntilUtc > now, cancellationToken).ConfigureAwait(false);
        if (streaming >= settings.UploadsInProgress)
        {
            return ImportUploadAdmission.Refused(
                Error.RateLimited(
                        ErrorCodes.RateLimited, "Tu organización ya tiene el máximo de cargas de archivos en curso: espera a que termine alguna.")
                    .WithReason(ImportUploadRules.InProgressReason),
                settings.InProgressRetryAfterSeconds);
        }

        var windowStart = now - ImportUploadLimits.Window;
        var lastHour = await context.ImportUploads.CountAsync(upload => upload.StartedAtUtc > windowStart, cancellationToken).ConfigureAwait(false);
        if (lastHour >= settings.UploadsPerHour)
        {
            // With M >= N reservations in the window, a place opens when the (M - N + 1)-th oldest leaves it: the oldest when M = N, a later one when the
            // limit went down below what the window holds. Under the same lock and with the same instant as the count.
            var leaving = await context.ImportUploads
                .Where(upload => upload.StartedAtUtc > windowStart)
                .OrderBy(static upload => upload.StartedAtUtc)
                .Skip(lastHour - settings.UploadsPerHour)
                .Select(static upload => upload.StartedAtUtc)
                .FirstAsync(cancellationToken)
                .ConfigureAwait(false);
            return ImportUploadAdmission.Refused(
                Error.RateLimited(ErrorCodes.RateLimited, "Tu organización ya subió el máximo de archivos de esta hora: intenta más tarde.")
                    .WithReason(ImportUploadRules.PerHourReason),
                ImportUploadLimits.PerHourRetryAfterSeconds(leaving, now));
        }

        var reservation = new ImportUpload
        {
            Id = Guid.CreateVersion7(),
            UserId = command.Author.Value,
            BlobPath = command.BlobPath,
            StartedAtUtc = now,
            LeaseUntilUtc = now + settings.Lease,
            Status = ImportVocabulary.Streaming,
        };
        context.ImportUploads.Add(reservation);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ImportUploadAdmission.Admitted(new ImportUploadReservation(reservation.Id, reservation.LeaseUntilUtc));
    }
}

internal sealed class RenewImportUploadHandler(
    OrganizationDbContext context, IUploadIdempotencyKeys keys, TimeProvider timeProvider, IOptions<ImportUploadLimits> limits)
    : ICommandHandler<RenewImportUploadCommand, DateTime>
{
    public async Task<Result<DateTime>> Handle(RenewImportUploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = ImportClock.Now(timeProvider);
        var leaseUntil = now + limits.Value.Lease;
        var renewed = await context.ImportUploads
            .Where(upload => upload.Id == command.UploadId
                && upload.Status == ImportVocabulary.Streaming
                && upload.FileDeletedAtUtc == null
                && upload.LeaseUntilUtc > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(upload => upload.LeaseUntilUtc, leaseUntil), cancellationToken)
            .ConfigureAwait(false);

        // Both leases or neither: the transaction rolls back the first when the second is no longer this request's.
        if (renewed != 1
            || (command.Key is { } key && !await keys.RenewAsync(key, command.KeyStartedAtUtc, now, leaseUntil, cancellationToken).ConfigureAwait(false)))
        {
            return ImportUploadRules.Lost();
        }

        return leaseUntil;
    }
}

internal sealed class CompleteImportUploadHandler(
    OrganizationDbContext context, ITenantContext tenantContext, IUploadIdempotencyKeys keys, IAuditTrail audit, IOutbox outbox, TimeProvider timeProvider)
    : ICommandHandler<CompleteImportUploadCommand, Guid>
{
    // SQL Server errors of a duplicate key in a unique index or constraint.
    private const int DuplicateIndex = 2601;
    private const int DuplicateKey = 2627;

    public async Task<Result<Guid>> Handle(CompleteImportUploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportUploadRules.Lost();
        }

        // The same file again (same kind and hash): a live or confirmed job, or the receipt of one already applied (07 §1.11, RF-ADM-007 CA2).
        var sha = command.FileSha256;
        var existing = await context.ImportJobs.AsNoTracking()
            .Where(job => job.Kind == command.Kind && job.FileSha256 == sha && ImportVocabulary.Live.Contains(job.Status))
            .Select(static job => new { job.Id, job.CreatedByUserId })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return ImportUploadRules.AlreadyExists(ImportUploadRules.MayRead(command.Scope, existing.CreatedByUserId, command.Author) ? existing.Id : null);
        }

        if (await context.ImportReceipts.AnyAsync(receipt => receipt.Kind == command.Kind && receipt.FileSha256 == sha, cancellationToken).ConfigureAwait(false))
        {
            // Only the receipt is left: no datum of the job (07 §1.11).
            return ImportUploadRules.AlreadyExists(null);
        }

        // The reservation of this request, still streaming, its file not deleted and its lease in force (06 ENT-ImportJob).
        var now = ImportClock.Now(timeProvider);
        var upload = await context.ImportUploads.AsNoTracking()
            .Where(row => row.Id == command.UploadId && row.Status == ImportVocabulary.Streaming && row.FileDeletedAtUtc == null && row.LeaseUntilUtc > now)
            .Select(static row => new { row.BlobPath })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (upload is null)
        {
            return ImportUploadRules.Lost();
        }

        context.ImportJobs.Add(new ImportJob
        {
            Id = command.JobId,
            Kind = command.Kind,
            FileSha256 = sha,
            BlobPath = upload.BlobPath,
            Status = ImportVocabulary.Uploaded,
            QueuedAtUtc = command.UploadedAtUtc,
            CreatedAtUtc = command.UploadedAtUtc,
            CreatedByUserId = command.Author,
        });
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: DuplicateIndex or DuplicateKey })
        {
            // Two uploads of the same file at once: the unique index answers the second, never a 500. The transaction rolls back.
            return ImportUploadRules.AlreadyExists(null);
        }

        // The compare-and-set that closes the reservation with its job (after the job exists, for its foreign key); if it misses, everything rolls back.
        var closed = await context.ImportUploads
            .Where(row => row.Id == command.UploadId && row.Status == ImportVocabulary.Streaming && row.FileDeletedAtUtc == null && row.LeaseUntilUtc > now)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.Status, ImportVocabulary.Completed).SetProperty(row => row.ImportJobId, command.JobId),
                cancellationToken)
            .ConfigureAwait(false);
        if (closed != 1)
        {
            return ImportUploadRules.Lost();
        }

        if (!await keys.ConfirmAsync(command.Key, command.KeyStartedAtUtc, now, command.RequestHash, command.Response, cancellationToken).ConfigureAwait(false))
        {
            return ImportUploadRules.Lost();
        }

        await audit.RecordAsync(
                new AuditRecord(OrganizationAudit.Actions.ImportUploaded, OrganizationAudit.Entities.ImportJob, command.JobId.ToString("D"))
                {
                    Scope = new JsonObject { ["kind"] = command.Kind, ["fileSha256"] = Convert.ToHexStringLower(sha) },
                },
                cancellationToken)
            .ConfigureAwait(false);

        // 07 §1.11 step 4: the same transaction enqueues the validation (Outbox + Hangfire; BLK-F1-009 part 9f-2b). The worker takes the turn of the
        // tenant in SQL, so it waits there while another import of the tenant is in progress.
        outbox.Add(new ImportValidationRequestedV1(command.JobId));
        return command.JobId;
    }
}

internal sealed class AbortImportUploadHandler(OrganizationDbContext context, ITenantContext tenantContext) : ICommandHandler<AbortImportUploadCommand, bool>
{
    public async Task<Result<bool>> Handle(AbortImportUploadCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // Under the lock the completion takes: never between a job and the close of its reservation. A lock that did not come in time decides nothing
        // (MINOR 5055889464 of #533): a failure, so the caller counts the adjudication as uncertain (metric and warning) and never as "nothing pending".
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportUploadRules.Lost();
        }

        // Only while streaming and without a job: a reservation already closed with its job (or by another hand) is not this request's to abort.
        var aborted = await context.ImportUploads
            .Where(upload => upload.Id == command.UploadId && upload.Status == ImportVocabulary.Streaming && upload.ImportJobId == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(upload => upload.Status, ImportVocabulary.Aborted), cancellationToken)
            .ConfigureAwait(false);
        return aborted == 1;
    }
}

internal sealed class RecordImportFileDeletedHandler(OrganizationDbContext context, IAuditTrail audit, TimeProvider timeProvider)
    : ICommandHandler<RecordImportFileDeletedCommand, bool>
{
    public async Task<Result<bool>> Handle(RecordImportFileDeletedCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = ImportClock.Now(timeProvider);
        var recorded = await context.ImportUploads
            .Where(upload => upload.Id == command.UploadId
                && upload.Status == ImportVocabulary.Aborted
                && upload.ImportJobId == null
                && upload.FileDeletedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(upload => upload.FileDeletedAtUtc, now), cancellationToken)
            .ConfigureAwait(false);
        if (recorded != 1)
        {
            return false;
        }

        // In the same transaction as the record (06 ENT-ImportJob, Archivo temporal, step 3): ImportFileDeleted of the reservation. A reservation never knows
        // the SHA-256 of its file (it is computed while the file is read and kept only by its job), so it goes without it; no personal datum.
        await audit.RecordAsync(
                new AuditRecord(OrganizationAudit.Actions.ImportFileDeleted, OrganizationAudit.Entities.ImportUpload, command.UploadId.ToString("D"))
                {
                    Scope = command.NothingStored ? new JsonObject { ["nothingStored"] = true } : null,
                },
                cancellationToken)
            .ConfigureAwait(false);
        return true;
    }
}

/// <summary>The instant of the server for the imports, in whole milliseconds as <c>datetime2(3)</c> keeps it (the identity of a key is its instant).</summary>
internal static class ImportClock
{
    public static DateTime Now(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        var ticks = timeProvider.GetUtcNow().UtcTicks;
        return new DateTime(ticks - (ticks % TimeSpan.TicksPerMillisecond), DateTimeKind.Utc);
    }
}

/// <summary>
/// The keys of <c>POST /imports</c> in a host without the store of the API (the worker): never reserved, renewed nor confirmed, so no upload completes
/// there. It fails closed.
/// </summary>
internal sealed class NoUploadIdempotencyKeys : IUploadIdempotencyKeys
{
    public Task<UploadKey> ReserveAsync(Guid key, Guid subject, DateTime nowUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken) =>
        Task.FromResult(new UploadKey(UploadKeyState.InProgress));

    public Task<bool> RenewAsync(Guid key, DateTime startedAtUtc, DateTime nowUtc, DateTime leaseUntilUtc, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task<bool> ConfirmAsync(
        Guid key, DateTime startedAtUtc, DateTime nowUtc, byte[] requestHash, StoredResponse response, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public Task ReleaseAsync(Guid key, DateTime startedAtUtc, CancellationToken cancellationToken) => Task.CompletedTask;
}
