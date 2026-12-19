using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Attendance.Timesheets;

/// <summary>
/// <c>TimesheetDeadlineJob</c> (05 §9.2; RN-188, D14, D37; BLK-F1-028 part 28d-2): every hour, per tenant, it sends <see cref="ExpireTimesheetCommand"/>
/// for each version still <c>Pending</c> whose <c>ResponseDueAtUtc</c> passed (the filtered index of 06 for this job), oldest term first, each in a scope
/// and a transaction of its own. The command decides by the term of the version, not by the moment of the run, and writes <c>NoResponse</c>, never an
/// acceptance.
/// </summary>
/// <remarks>
/// <para>
/// It runs inside its tenant (<c>TenantJobFilter</c>), so it reads and writes only that tenant (RLS and the filter of EF). Running it again writes
/// nothing: a version already <c>NoResponse</c> is no longer <c>Pending</c>. A version another writer answered or superseded first (a run at the same time,
/// the issuing of a new version, or from part 28e an answer of the worker) is counted as raced. A version whose command fails is counted and the run goes on
/// with the others; the next hour tries it again. The log carries counts and the type of a failure: never a worker, a week or a version.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> an hourly sweep, as <see cref="IssueTimesheetsJob"/>: a term ends at the last millisecond of a day in the zone of the worker, and the
/// zones of Mexico are whole hours, so the run at the start of the next hour finds it. The extension of a term that ends inside a disconnection (RN-150)
/// waits for BLK-F2-007 (PA-028-9).
/// </para>
/// </remarks>
internal sealed partial class TimesheetDeadlineJob(AttendanceDbContext context, IServiceScopeFactory scopes, IClock clock, ILogger<TimesheetDeadlineJob> logger)
{
    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Stops the run between two commands.</param>
    /// <remarks>Not retried by Hangfire: the next run, an hour later, does the same.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var now = WorkdayRecords.Utc(clock.GetCurrentInstant());
        var pending = nameof(TimesheetStatus.Pending);
        var due = await context.Timesheets.AsNoTracking()
            .Where(row => row.Status == pending && row.ResponseDueAtUtc < now)
            .OrderBy(static row => row.ResponseDueAtUtc)
            .ThenBy(static row => row.Id)
            .Select(static row => row.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var (expired, raced, failed) = (0, 0, 0);
        foreach (var id in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (result, wasRaced) = await ExpireAsync(new ExpireTimesheetCommand(id), cancellationToken).ConfigureAwait(false);
            expired += result == TimesheetExpiryResult.Expired ? 1 : 0;
            raced += wasRaced || result == TimesheetExpiryResult.Closed ? 1 : 0;
            failed += result is null && !wasRaced ? 1 : 0;
        }

        if (expired > 0 || raced > 0 || failed > 0)
        {
            LogRun(logger, expired, raced, failed);
        }
    }

    // The command in a scope of its own: its result, or none when it failed or another writer changed the version first (raced).
    private async Task<(TimesheetExpiryResult? Result, bool Raced)> ExpireAsync(ExpireTimesheetCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, cancellationToken).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    return (result.Value, false);
                }

                LogFailed(logger, result.Error?.Code ?? "");
                return (null, false);
            }
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return (null, true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(logger, exception.GetType().Name);
            return (null, false);
        }
    }

    [LoggerMessage(EventId = 2804, Level = LogLevel.Information, Message = "TimesheetDeadlineJob left {Expired} weekly summaries without response (NoResponse, never an acceptance); {Raced} were answered or superseded first by another writer; {Failed} failed and wait for the next run.")]
    private static partial void LogRun(ILogger logger, int expired, int raced, int failed);

    [LoggerMessage(EventId = 2805, Level = LogLevel.Warning, Message = "The end of the term of a weekly summary failed ({Failure}); the next run tries again.")]
    private static partial void LogFailed(ILogger logger, string failure);
}

/// <summary>
/// The recurring job behind <see cref="TimesheetDeadlineJob"/> (05 §9.2; BLK-F1-028 part 28d-2): it enqueues one per tenant in operation, each with its
/// tenant as argument, in the queue <c>default</c>. It has no tenant of its own (<see cref="PlatformJobAttribute"/>).
/// </summary>
/// <param name="tenants">The tenants of the platform.</param>
/// <param name="client">The client of Hangfire.</param>
[PlatformJob]
internal sealed class TimesheetDeadlineFanOut(ITenantDirectory tenants, IBackgroundJobClient client)
{
    /// <summary>Enqueues a <see cref="TimesheetDeadlineJob"/> per tenant in operation.</summary>
    /// <param name="cancellationToken">Cancels the read of the tenants.</param>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var tenant in await tenants.ListOperatingAsync(cancellationToken).ConfigureAwait(false))
        {
            client.Enqueue<TimesheetDeadlineJob>(JornadaQueues.Default, job => job.RunAsync(tenant, CancellationToken.None));
        }
    }
}

/// <summary>Registers <see cref="TimesheetDeadlineFanOut"/> as a recurring job of the worker when it starts, every hour (BLK-F1-028 part 28d-2).</summary>
/// <param name="jobs">The recurring jobs of Hangfire.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class TimesheetDeadlineSchedule(IRecurringJobManager jobs, ILogger<TimesheetDeadlineSchedule> logger) : IHostedService
{
    /// <summary>The id of the recurring job.</summary>
    public const string RecurringJobId = "timesheet-deadline";

    /// <summary>At the start of every hour: a term ends at the end of a day in a zone of Mexico, a whole hour in UTC.</summary>
    public const string Cron = "0 * * * *";

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            jobs.AddOrUpdateInZone<TimesheetDeadlineFanOut>(RecurringJobId, job => job.RunAsync(CancellationToken.None), Cron, "Etc/UTC", JornadaQueues.Default);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // As IssueTimesheetsSchedule: the worker still starts, and its next start registers the job again.
            LogNotRegistered(logger, exception.GetType().Name);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 2806, Level = LogLevel.Error, Message = "The recurring TimesheetDeadlineJob could not be registered ({ExceptionType}); the next start of the worker registers it again.")]
    private static partial void LogNotRegistered(ILogger logger, string exceptionType);
}
