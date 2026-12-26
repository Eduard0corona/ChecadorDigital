using Hangfire;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jornada.Modules.Requests.Approvals;

/// <summary>
/// The seed of the default routes of approval of one tenant (06 ENT-ApprovalRoute «Rutas iniciales», §9.3: "la misma siembra idempotente corre en los
/// tenants existentes"; BLK-F2-004 part 4h-2b-2): <see cref="ApprovalRouteCatalog.SeedDefaultsAsync"/> from the date the tenant was created in its zone
/// (<see cref="TenantCalendar.CreatedOnAsync"/>). It inserts only the route of a kind that has no version of the scope <c>Tenant</c>, as version 1 without
/// an end, and never closes, rewrites or overwrites a version: running it again changes nothing.
/// </summary>
/// <remarks>
/// <para>
/// It runs inside its tenant (<c>TenantJobFilter</c> opens the <c>TenantScope</c> of its <see cref="TenantId"/> argument), so it only reads and
/// writes the routes of that tenant, under the filter of EF and row-level security. A zone of the tenant that is absent or not valid fails closed, with
/// the signal 1911 of <see cref="TenantCalendar"/>: nothing is written with a date that was guessed.
/// </para>
/// <para>
/// Two seeds of one tenant at once (this job and its retry, or the consumer of <c>TenantCreatedV1</c>; since part 4h-2b-3b the API no longer writes a
/// version 1 of the scope <c>Tenant</c> before the seed, <c>ApprovalRoutesNotProvisioned</c>) are kept
/// apart by the unique indexes of <c>req.ApprovalRoute</c>: the loser fails with 2601 and writes nothing, and its retry, or the next run, inserts what is
/// still missing.
/// </para>
/// <para>
/// Since part 4h-2b-3b it also reports the gaps it cannot repair (<see cref="IApprovalRoutesReadiness.GapsAsync"/>): a kind whose first version of the
/// scope <c>Tenant</c> starts after the date of creation of the tenant, which the insert-only seed skips. Each one gives a warning (<c>EventId</c> 1916)
/// with only the kind; nothing is rewritten, closed or inserted for it, and no less specific route is chosen in its place: the remedy is explicit.
/// </para>
/// </remarks>
/// <param name="catalog">The routes of the tenant of the scope.</param>
/// <param name="readiness">Whether the routes of the tenant of the scope are provisioned, and their gaps.</param>
/// <param name="calendar">The date of the tenant of the scope.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class SeedApprovalRoutesJob(
    ApprovalRouteCatalog catalog, IApprovalRoutesReadiness readiness, TenantCalendar calendar, ILogger<SeedApprovalRoutesJob> logger)
{
    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <remarks>Retried by Hangfire a few times: a kind already seeded is skipped, so running it again is harmless.</remarks>
    [AutomaticRetry(Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete, ExceptOn = [typeof(JobWithoutTenantException)])]
    public Task RunAsync(TenantId tenant, CancellationToken cancellationToken) => SeedAsync(cancellationToken);

    /// <summary>Seeds the routes that the tenant of the scope is missing.</summary>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>How many routes it inserted.</returns>
    internal async Task<int> SeedAsync(CancellationToken cancellationToken)
    {
        var validFrom = await calendar.CreatedOnAsync(cancellationToken).ConfigureAwait(false);
        var inserted = await catalog.SeedDefaultsAsync(validFrom, cancellationToken).ConfigureAwait(false);
        if (inserted > 0)
        {
            // Only a count: never the tenant, its zone or a date of it (D26).
            LogSeeded(logger, inserted);
        }

        // Part 4h-2b-3b: what the seed cannot repair is reported, never fixed here (PA-F2-004-58). Only the kind: never the tenant or a date (D26).
        foreach (var kind in await readiness.GapsAsync(validFrom, cancellationToken).ConfigureAwait(false))
        {
            LogGap(logger, kind);
        }

        return inserted;
    }

    [LoggerMessage(
        EventId = 1916,
        Level = LogLevel.Warning,
        Message = "The first route of the scope Tenant of {SubjectKind} starts after the date of creation of the tenant in scope: the days before it have no " +
            "route, the seed does not repair it and nothing is changed automatically (PA-F2-004-58).")]
    private static partial void LogGap(ILogger logger, RouteSubjectKind subjectKind);

    [LoggerMessage(EventId = 1912, Level = LogLevel.Information, Message = "The seed of the default routes of approval inserted {Inserted} routes in the tenant in scope.")]
    private static partial void LogSeeded(ILogger logger, int inserted);
}

/// <summary>
/// The recurring job behind <see cref="SeedApprovalRoutesJob"/> (06 ENT-ApprovalRoute: the seed also runs in the tenants that already exist; BLK-F2-004 part
/// 4h-2b-2): it enqueues one of them per tenant in operation (<see cref="ITenantDirectory.ListOperatingAsync"/>), each with its <see cref="TenantId"/> as
/// argument (05 §9.2: every job receives its tenant), in the queue <c>maintenance</c>. It has no tenant of its own (<see cref="PlatformJobAttribute"/>)
/// and only reads identifiers of tenants.
/// </summary>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class SeedApprovalRoutesFanOut(ITenantDirectory tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues a <see cref="SeedApprovalRoutesJob"/> per tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    /// <remarks>Not retried by Hangfire: the next run, an hour later, does the same.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListOperatingAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<SeedApprovalRoutesJob>(JornadaQueues.Maintenance, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}

/// <summary>
/// Registers <see cref="SeedApprovalRoutesFanOut"/> as a recurring job of the worker when it starts, every hour at minute 23 (UTC), in the queue
/// <c>maintenance</c>. Every instance registers it again, which Hangfire treats as the same job.
/// </summary>
/// <remarks>
/// <c>SUPUESTO</c> (part 4h-2b-2): every hour; a run per tenant is one read of the kinds it already has. The routes start on the date of creation of the
/// tenant all the same, so the hour of the seed never changes which version applies to a subject. Since part 4h-2b-3a the seed at the creation of a tenant
/// is <see cref="TenantCreatedConsumer"/> (06 §9.3), and this job stays, unchanged, as the reconciliation of the tenants that exist, of a seed that failed
/// and of a tenant that operates again.
/// </remarks>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class SeedApprovalRoutesSchedule(IRecurringJobManager jobs, ILogger<SeedApprovalRoutesSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "seed-approval-routes";

    /// <summary>Every hour at minute 23.</summary>
    public const string Cron = "23 * * * *";

    /// <summary>The zone of <see cref="Cron"/> (a cron of minutes is the same in every zone of Mexico).</summary>
    public const string TimeZone = "Etc/UTC";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<SeedApprovalRoutesFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, TimeZone, JornadaQueues.Maintenance);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The storage of Hangfire is SQL: when it does not answer, the worker still starts, and the next start registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(
        EventId = 1913,
        Level = LogLevel.Error,
        Message = "The recurring seed of the routes of approval could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
