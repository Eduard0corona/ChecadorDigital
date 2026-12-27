using System.Diagnostics.Metrics;
using System.Text.Json.Nodes;
using Hangfire;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Organization.Auditing;
using Jornada.Modules.Organization.Persistence;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jornada.Modules.Organization.Importing;

/// <summary>What one run of the maintenance did in a tenant.</summary>
/// <param name="Expired">The jobs that became <c>Expired</c>.</param>
/// <param name="Unverifiable">The jobs past the term whose zero rows applied could not be checked: left as they are, with an alert (06).</param>
/// <param name="Requested">The import whose validation or confirmation was asked for (the turn of the tenant recovered), if any.</param>
internal sealed record ImportMaintenanceRun(int Expired, int Unverifiable, Guid? Requested);

/// <summary>
/// The maintenance of the imports of the tenant in scope (06 ENT-ImportJob, Transiciones and Turno por tenant; 05 §9.2 <c>ImportMaintenanceJob</c>;
/// BLK-F1-009 part 9f-2c-1), in one transaction under the lock <c>imports:{TenantId}</c>:
/// <list type="number">
///   <item>each job in <c>Uploaded</c>, <c>Validating</c> or <c>Validated</c> whose upload (<c>CreatedAtUtc</c>) is older than the term becomes
///   <c>Expired</c> with a compare-and-set on the state and the attempt it found and on <c>AppliedRows = 0</c>, so an attempt in progress loses its turn
///   (its writes and its end are compare-and-sets on its attempt). The term is <see cref="ImportVocabulary.ValidityTerm"/>, the same clock as the admission
///   of a confirmation. Every row stays: those of a <c>Validating</c> as an incomplete validation (they credit no result, its counters do not change and
///   the job is never presented as validated), those of a <c>Validated</c> as they were; their cleanup is R-OPS (30 days from the terminal state, under the
///   legal holds, part 9f-2c-2), so the expiry asks no legal hold and deletes nothing (resolution of the owner 8093441960, condition 3). Each expiry the
///   compare-and-set confirms is audited once (<c>ImportExpired</c>, actor the system, <c>scope.from</c> the state it won), in the same transaction as the
///   transition, the release of the turn and the request of the next. <c>Committing</c> never expires;</item>
///   <item>then the turn of the tenant: if none is in progress and one waits (an upload, a validation whose attempt fell without giving its turn up and
///   whose retries ran out or whose scheduled run was lost, or a confirmation that waits or whose attempt fell, part 9g-3a), its job is asked for through
///   the outbox, and the take decides (it takes it back, or ends it by the limit of retakes) with its own compare-and-sets (SUPUESTO of part 9f-2b-1;
///   resolution of the owner 5056844821, test iv; 06: "ImportMaintenanceJob vigila las confirmaciones tomadas sin avance").</item>
/// </list>
/// It deletes no file and no row of a finished job: the cleanup of the files under the lock of the legal holds is part 9f-2c-2 (gate 8070338663).
/// </summary>
internal sealed record MaintainImportsCommand : ICommand<ImportMaintenanceRun>;

/// <summary>The words and the metric of the maintenance.</summary>
internal static class ImportMaintenanceRules
{
    /// <summary>The outcomes of the maintenance by status (<c>expired</c>, <c>unverifiable</c>, <c>requested</c>, <c>failed</c>); <c>unverifiable</c> and
    /// <c>failed</c> are alerts to operations.</summary>
    internal static readonly Counter<long> Outcomes = JornadaTelemetry.Meter.CreateCounter<long>(
        "imports.maintenance",
        description: "Maintenance of the imports by outcome (expired, unverifiable, requested, failed); unverifiable and failed are alerts to operations.");

    /// <summary>Counts <paramref name="count"/> outcomes of a status.</summary>
    public static void Count(string status, int count = 1)
    {
        if (count > 0)
        {
            Outcomes.Add(count, new KeyValuePair<string, object?>(JornadaTelemetry.Tags.Status, status));
        }
    }
}

internal sealed partial class MaintainImportsHandler(
    OrganizationDbContext context,
    ITenantContext tenantContext,
    IOutbox outbox,
    IAuditTrail audit,
    TimeProvider timeProvider,
    IOptions<ImportTurnOptions> turn,
    ILogger<MaintainImportsHandler> logger)
    : ICommandHandler<MaintainImportsCommand, ImportMaintenanceRun>
{
    public async Task<Result<ImportMaintenanceRun>> Handle(MaintainImportsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await ImportUploadRules.LockAsync(context, tenantContext, cancellationToken).ConfigureAwait(false))
        {
            return ImportValidationRules.LockNotGranted();
        }

        var now = ImportClock.Now(timeProvider);
        var cutoff = now - ImportVocabulary.ValidityTerm;
        var due = await context.ImportJobs.AsNoTracking()
            .Where(row => (row.Status == ImportVocabulary.Uploaded || row.Status == ImportVocabulary.Validating || row.Status == ImportVocabulary.Validated)
                && row.CreatedAtUtc <= cutoff)
            .OrderBy(static row => row.CreatedAtUtc)
            .ThenBy(static row => row.Id)
            .Select(static row => new { row.Id, row.Status, row.AttemptId, row.AppliedRows })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var (expired, unverifiable) = (0, 0);
        foreach (var job in due)
        {
            // 06 Transiciones: Expired only with zero rows applied, checked in the transaction of the transition. A validation never applies one, so a job
            // with rows applied here is an inconsistency: it does not change and operations is told.
            if (job.AppliedRows != 0)
            {
                unverifiable++;
                continue;
            }

            var (status, attempt) = (job.Status, job.AttemptId);
            var changed = await context.ImportJobs
                .Where(row => row.Id == job.Id && row.Status == status && row.AttemptId == attempt && row.AppliedRows == 0)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Status, ImportVocabulary.Expired)
                        .SetProperty(row => row.AttemptId, (Guid?)null)
                        .SetProperty(row => row.UpdatedAtUtc, now),
                    cancellationToken)
                .ConfigureAwait(false);
            if (changed != 1)
            {
                // Read under the lock: nobody else changes it in this transaction. Counted as unverifiable rather than lost in silence.
                unverifiable++;
                continue;
            }

            // Resolution of the owner 8093441960 (condition 3): the partial rows of a Validating stay as an incomplete validation. Discarding them belongs
            // to a retake that repeats the validation (06, Validación interrumpida), never to the expiry: purging evidence is R-OPS under the legal holds.
            // Once per transition the compare-and-set confirmed; the actor is the one of the job (the system), never an invented user.
            await audit.RecordAsync(
                    new AuditRecord(OrganizationAudit.Actions.ImportExpired, OrganizationAudit.Entities.ImportJob, job.Id.ToString("D"))
                    {
                        Scope = new JsonObject { ["from"] = status },
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            expired++;
        }

        var requested = await ImportValidationRules.ReleaseAsync(context, outbox, now, turn.Value.PhaseTimeout, cancellationToken).ConfigureAwait(false);
        if (unverifiable > 0)
        {
            LogUnverifiable(logger, unverifiable);
        }

        return new ImportMaintenanceRun(expired, unverifiable, requested);
    }

    [LoggerMessage(EventId = 3919, Level = LogLevel.Warning, Message = "{Count} imports past the term could not be checked for zero rows applied and were left as they are (06 ENT-ImportJob, Transiciones): operations must review them.")]
    private static partial void LogUnverifiable(ILogger logger, int count);
}

/// <summary>
/// <c>ImportMaintenanceJob</c> (05 §9.2; 06 ENT-ImportJob; BLK-F1-009 part 9f-2c-1): every hour, per tenant, in the queue <c>maintenance</c>, it sends
/// <see cref="MaintainImportsCommand"/>: the expiry of the jobs past the term and the recovery of the turn of the tenant. It runs inside its tenant
/// (<c>TenantJobFilter</c>), so it reads and writes only that tenant (RLS and the filter of EF). Running it again changes nothing that already changed. A
/// failure is logged with its code or the type of its exception, and the next hour tries again. Nothing of a file, a path or a row is logged: counts.
/// </summary>
internal sealed partial class ImportMaintenanceJob(IDispatcher dispatcher, ILogger<ImportMaintenanceJob> logger)
{
    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">The stop of the worker.</param>
    /// <remarks>Not retried by Hangfire: the next run, an hour later, does the same.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        try
        {
            var result = await dispatcher.Send(new MaintainImportsCommand(), cancellationToken).ConfigureAwait(false);
            if (result.IsFailure)
            {
                ImportMaintenanceRules.Count("failed");
                LogFailed(logger, result.Error?.Code ?? "");
                return;
            }

            var run = result.Value!;
            ImportMaintenanceRules.Count("expired", run.Expired);
            ImportMaintenanceRules.Count("unverifiable", run.Unverifiable);
            ImportMaintenanceRules.Count("requested", run.Requested is null ? 0 : 1);
            if (run.Expired > 0 || run.Unverifiable > 0 || run.Requested is not null)
            {
                LogRun(logger, run.Expired, run.Unverifiable, run.Requested is not null);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ImportMaintenanceRules.Count("failed");
            LogFailed(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 3918, Level = LogLevel.Information, Message = "ImportMaintenanceJob expired {Expired} imports, left {Unverifiable} that could not be checked, and asked for the job of the turn: {Requested}.")]
    private static partial void LogRun(ILogger logger, int expired, int unverifiable, bool requested);

    [LoggerMessage(EventId = 3920, Level = LogLevel.Warning, Message = "The maintenance of the imports of a tenant failed ({Failure}); the next run tries again.")]
    private static partial void LogFailed(ILogger logger, string failure);
}

/// <summary>
/// The recurring job behind <see cref="ImportMaintenanceJob"/> (05 §9.2; BLK-F1-009 part 9f-2c-1): it enqueues one per tenant in operation, each with its
/// tenant as argument, in the queue <c>maintenance</c>. It has no tenant of its own (<see cref="PlatformJobAttribute"/>).
/// </summary>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class ImportMaintenanceFanOut(ITenantDirectory tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues an <see cref="ImportMaintenanceJob"/> per tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListOperatingAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<ImportMaintenanceJob>(JornadaQueues.Maintenance, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}

/// <summary>Registers <see cref="ImportMaintenanceFanOut"/> as a recurring job of the worker when it starts, every hour (05 §9.2: "horario, por tenant").</summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ImportMaintenanceSchedule(IRecurringJobManager jobs, ILogger<ImportMaintenanceSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "import-maintenance";

    /// <summary>Every hour; the minute is apart from the jobs at the start of the hour.</summary>
    public const string Cron = "20 * * * *";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<ImportMaintenanceFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, "Etc/UTC", JornadaQueues.Maintenance);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // As the other schedules: the worker still starts, and its next start registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 3921, Level = LogLevel.Error, Message = "The recurring ImportMaintenanceJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
