using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.IntegrationEvents;
using Jornada.Modules.Platform.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Platform.Tenants;

/// <summary>
/// The provisioning step of one tenant (06 §9.3, <c>TenantProvisioningService</c>: "transacción en el alcance del tenant nuevo"; BLK-F2-004 part
/// 4h-2b-3a, resolution of the owner on <c>PA-F2-004-58</c>, option (b)). Inside the scope of its tenant (<c>TenantJobFilter</c> opens it from its
/// <see cref="TenantId"/> argument), in one transaction of the unit of work, it marks the pending row of <c>plat.TenantProvisioning</c> done and adds
/// <see cref="TenantCreatedV1"/> to the outbox: the event is written if and only if the step is marked done, and the step is done once.
/// </summary>
/// <remarks>
/// <para>
/// Idempotent: the row is claimed with a conditional <c>UPDATE</c> (pending and of a tenant in operation); a second run, its retry or a run at the same time
/// for the same tenant finds nothing to claim, writes nothing and adds no event. A process that stops after the creation of the tenant and before this
/// step leaves the row pending, and the next run of <see cref="ProvisionTenantsFanOut"/> enqueues the step again; one that stops after this commit leaves
/// the event in the outbox, which the dispatcher delivers later.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (part 4h-2b-3a): only a tenant in operation (<see cref="TenantDirectory.Operating"/>: <c>Trial</c>, <c>Active</c> and <c>Grace</c>), as
/// every job per tenant. A <c>Suspended</c> one keeps its provisioning pending and gets it when it operates again (its seeds start on its date of creation
/// all the same); one being closed (<c>Cancelled</c>, <c>Offboarding</c>, <c>Purged</c>) never gets it.
/// </para>
/// </remarks>
/// <param name="unitOfWork">The transaction of the step.</param>
/// <param name="context">The schema <c>plat</c>, over the connection of the unit of work.</param>
/// <param name="outbox">The outbox of the scope.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ProvisionTenantJob(
    IUnitOfWork unitOfWork, PlatformDbContext context, IOutbox outbox, ITenantContext tenantContext, TimeProvider timeProvider, ILogger<ProvisionTenantJob> logger)
{
    /// <summary>One run of the step for the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <remarks>Retried by Hangfire a few times; a step already done is skipped, so running it again is harmless.</remarks>
    [AutomaticRetry(Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete, ExceptOn = [typeof(JobWithoutTenantException)])]
    public Task RunAsync(TenantId tenant, CancellationToken cancellationToken) =>
        tenantContext.TenantId == tenant
            ? ProvisionAsync(cancellationToken)
            : throw new InvalidOperationException("The provisioning of a tenant runs inside the scope of that tenant (06 §9.3).");

    /// <summary>Runs the step for the tenant of the scope.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>Whether this run did the step (false when it was done already, the tenant is not in operation or has no pending row).</returns>
    internal async Task<bool> ProvisionAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.TenantId
            ?? throw new InvalidOperationException("The provisioning of a tenant runs inside the scope of that tenant (06 §9.3).");
        var result = await unitOfWork.ExecuteInTransactionAsync(
            async token =>
            {
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var claimed = await context.TenantProvisionings
                    .Where(row => row.Id == tenant.Value
                        && row.CompletedAtUtc == null
                        && context.Tenants.Any(tenantRow => tenantRow.Id == row.Id && TenantDirectory.Operating.Contains(tenantRow.Status)))
                    .ExecuteUpdateAsync(set => set.SetProperty(static row => row.CompletedAtUtc, now), token)
                    .ConfigureAwait(false);
                if (claimed == 0)
                {
                    return Result.Success(false);
                }

                // In the same transaction as the mark: the event is published if and only if the step is done (05 §9.1).
                outbox.Add(new TenantCreatedV1(tenant));
                return Result.Success(true);
            },
            cancellationToken).ConfigureAwait(false);
        if (result.Value)
        {
            // Nothing of the tenant: neither its id nor its name (D26).
            LogProvisioned(logger);
        }

        return result.Value;
    }

    [LoggerMessage(EventId = 4361, Level = LogLevel.Information, Message = "The provisioning step of the tenant in scope wrote TenantCreatedV1 to the outbox.")]
    private static partial void LogProvisioned(ILogger logger);
}

/// <summary>
/// The recurring job behind <see cref="ProvisionTenantJob"/> (BLK-F2-004 part 4h-2b-3a): it enqueues one per tenant whose provisioning is pending and
/// that is in operation, each with its <see cref="TenantId"/> as argument (05 §9.2: every job receives its tenant), in the queue <c>default</c>. It has no
/// tenant of its own (<see cref="PlatformJobAttribute"/>) and only reads identifiers of <c>plat</c>, which has no row-level security (06 §4.2).
/// </summary>
/// <param name="context">The schema <c>plat</c>.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class ProvisionTenantsFanOut(PlatformDbContext context, IBackgroundJobClient client)
{
    /// <summary>Enqueues a <see cref="ProvisionTenantJob"/> per pending provisioning of a tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <remarks>Not retried by Hangfire: the next run, a minute later, does the same.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var pending = await context.TenantProvisionings
            .AsNoTracking()
            .Where(row => row.CompletedAtUtc == null && context.Tenants.Any(tenant => tenant.Id == row.Id && TenantDirectory.Operating.Contains(tenant.Status)))
            .OrderBy(static row => row.Id)
            .Select(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        foreach (var id in pending)
        {
            var tenant = TenantId.From(id);
            client.Enqueue<ProvisionTenantJob>(JornadaQueues.Default, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}

/// <summary>
/// Registers <see cref="ProvisionTenantsFanOut"/> as a recurring job of the worker when it starts, every minute (UTC), in the queue <c>default</c>. Every
/// instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 4h-2b-3a): every minute, so a new tenant is provisioned within about a minute of its creation; a run is one read of the filtered
/// index of the pending rows, empty almost always. It is the only way the step is enqueued: the creation of a tenant enqueues nothing after its commit, so
/// no best-effort enqueue can be lost; the pending row is the durable record.
/// </remarks>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class ProvisionTenantsSchedule(IRecurringJobManager jobs, ILogger<ProvisionTenantsSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "provision-tenants";

    /// <summary>Every minute.</summary>
    public const string Cron = "* * * * *";

    /// <summary>The zone of <see cref="Cron"/> (a cron of minutes is the same in every zone).</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<ProvisionTenantsFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Default);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts, and the next start registers the job again. The rows stay
            // pending meanwhile; nothing is lost.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        EventId = 4362,
        Level = LogLevel.Error,
        Message = "The recurring provisioning of new tenants could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
