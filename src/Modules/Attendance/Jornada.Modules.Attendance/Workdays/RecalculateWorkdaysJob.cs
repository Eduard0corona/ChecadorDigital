using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// Recalculates the dates queued in <c>att.RecalcQueue</c> of a tenant (05 §9.2 and §11.2, 06 ENT-RecalcQueue; BLK-F1-017 part 17c-2), in the queue
/// <c>recalc</c>. It runs inside its tenant (<c>TenantJobFilter</c>), so it only sees the rows of that tenant.
/// </summary>
/// <remarks>
/// <para>
/// It takes batches of <see cref="RecalcQueuePolicy.BatchSize"/> dates, the oldest first, that nobody holds: each one is held for
/// <see cref="RecalcQueuePolicy.Lease"/> and counts one more attempt. Several jobs of the same tenant share the queue without taking the same date
/// (<c>UPDLOCK, READPAST</c>). Each date is recalculated by <see cref="RecalculateWorkdayCommand"/> in a scope and a transaction of its own, and then
/// deleted, unless it was queued again meanwhile (its <c>EnqueuedAtUtc</c> changed): then it is freed and the job takes it again. The job ends when it
/// finds nothing more to take.
/// </para>
/// <para>
/// A date that fails waits <see cref="RecalcQueuePolicy.Backoff"/> before it can be taken again, and the job schedules another one of the tenant for the
/// earliest of those waits. A date that failed <see cref="RecalcQueuePolicy.MaxAttempts"/> times is freed and waits for a new change of its inputs, which
/// gives it its attempts back and enqueues a job (<see cref="WorkdayInputsChangedConsumer"/>).
/// </para>
/// <para>
/// A run cut off (the worker stops, SQL fails) frees the dates of its batch it did not finish and still schedules its waits, so the next run takes them at
/// once. When even that cannot be written, Hangfire retries the job only after the lease (<see cref="AutomaticRetryAttribute"/> below), so the retry
/// finds the dates of the batch free. <c>SUPUESTO:</c> a date whose wait could not be scheduled is taken by the next job of the tenant.
/// </para>
/// </remarks>
internal sealed partial class RecalculateWorkdaysJob(
    AttendanceDbContext context, IServiceScopeFactory scopes, IWorkdayRecalculationJobs jobs, IClock clock, ILogger<RecalculateWorkdaysJob> logger)
{
    /// <summary>Recalculates the queued dates of the tenant until none is left to take.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Stops the job between two dates.</param>
    /// <remarks>The retries of Hangfire are the global ones (10, never for a job without a tenant), except that the first waits longer than the lease.</remarks>
    [AutomaticRetry(Attempts = 10, DelaysInSeconds = [180, 300, 600, 1200, 1800, 3600, 3600, 3600, 3600, 3600], ExceptOn = [typeof(JobWithoutTenantException)])]
    public async Task RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        Instant? retryAt = null;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var now = clock.GetCurrentInstant();
                var leaseUtc = WorkdayRecords.Utc(now + RecalcQueuePolicy.Lease);
                var batch = await TakeAsync(WorkdayRecords.Utc(now), leaseUtc, cancellationToken).ConfigureAwait(false);
                if (batch.Count == 0)
                {
                    break;
                }

                var done = 0;
                try
                {
                    foreach (var entry in batch)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (await RecalculateAsync(entry, cancellationToken).ConfigureAwait(false))
                        {
                            await CompleteAsync(entry, cancellationToken).ConfigureAwait(false);
                        }
                        else if (await BackOffAsync(entry, cancellationToken).ConfigureAwait(false) is { } until && (retryAt is not { } earliest || until < earliest))
                        {
                            retryAt = until;
                        }

                        done++;
                    }
                }
                catch
                {
                    await ReleaseAsync(batch.Skip(done), leaseUtc).ConfigureAwait(false);
                    throw;
                }
            }
        }
        finally
        {
            if (retryAt is { } next)
            {
                jobs.Schedule(tenant, next);
            }
        }
    }

    private Task<List<TakenEntry>> TakeAsync(DateTime nowUtc, DateTime leaseUtc, CancellationToken cancellationToken) =>
        context.Database.SqlQuery<TakenEntry>($"""
            WITH batch AS (
                SELECT TOP ({RecalcQueuePolicy.BatchSize}) EmployeeId, WorkdayDate, Reason, EnqueuedAtUtc, LockedUntilUtc, Attempts
                FROM att.RecalcQueue WITH (UPDLOCK, READPAST, ROWLOCK)
                WHERE (LockedUntilUtc IS NULL OR LockedUntilUtc <= {nowUtc}) AND Attempts < {RecalcQueuePolicy.MaxAttempts}
                ORDER BY EnqueuedAtUtc)
            UPDATE batch SET LockedUntilUtc = {leaseUtc}, Attempts = Attempts + 1
            OUTPUT inserted.EmployeeId, inserted.WorkdayDate, inserted.Reason, inserted.EnqueuedAtUtc, inserted.Attempts
            """).ToListAsync(cancellationToken);

    private async Task<bool> RecalculateAsync(TakenEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                var command = new RecalculateWorkdayCommand(EmployeeId.From(entry.EmployeeId), LocalDate.FromDateOnly(entry.WorkdayDate), entry.Reason);
                var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, cancellationToken).ConfigureAwait(false);
                if (result.IsSuccess)
                {
                    return true;
                }

                LogRejected(logger, result.Error?.Code ?? "");
                return false;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogFailed(logger, exception.GetType().Name);
            return false;
        }
    }

    // Deleted when nothing queued it again; otherwise freed, so the next batch takes it with its new inputs.
    private Task<int> CompleteAsync(TakenEntry entry, CancellationToken cancellationToken) => context.Database.ExecuteSqlAsync($"""
        DELETE FROM att.RecalcQueue WHERE EmployeeId = {entry.EmployeeId} AND WorkdayDate = {entry.WorkdayDate} AND EnqueuedAtUtc = {entry.EnqueuedAtUtc};
        IF @@ROWCOUNT = 0
            UPDATE att.RecalcQueue SET LockedUntilUtc = NULL WHERE EmployeeId = {entry.EmployeeId} AND WorkdayDate = {entry.WorkdayDate};
        """, cancellationToken);

    // Held until its wait ends, unless it was queued again meanwhile (free at once, with its new inputs). Returns when it can be taken again, or null when
    // it used all its attempts: then it is freed, and no batch takes it until a change gives it its attempts back.
    private async Task<Instant?> BackOffAsync(TakenEntry entry, CancellationToken cancellationToken)
    {
        if (RecalcQueuePolicy.Exhausted(entry.Attempts))
        {
            await context.Database.ExecuteSqlAsync(
                $"UPDATE att.RecalcQueue SET LockedUntilUtc = NULL WHERE EmployeeId = {entry.EmployeeId} AND WorkdayDate = {entry.WorkdayDate};",
                cancellationToken).ConfigureAwait(false);
            LogExhausted(logger, RecalcQueuePolicy.MaxAttempts);
            return null;
        }

        var until = clock.GetCurrentInstant() + RecalcQueuePolicy.Backoff(entry.Attempts);
        var untilUtc = WorkdayRecords.Utc(until);
        await context.Database.ExecuteSqlAsync($"""
            UPDATE att.RecalcQueue SET LockedUntilUtc = CASE WHEN EnqueuedAtUtc = {entry.EnqueuedAtUtc} THEN {untilUtc} ELSE NULL END
            WHERE EmployeeId = {entry.EmployeeId} AND WorkdayDate = {entry.WorkdayDate};
            """, cancellationToken).ConfigureAwait(false);
        return until;
    }

    // Frees the dates of a batch cut off that it still holds, so the next run takes them without waiting for the lease. It never throws: it runs while
    // another exception leaves the job, and a date it cannot free is free when its lease ends.
    private async Task ReleaseAsync(IEnumerable<TakenEntry> entries, DateTime leaseUtc)
    {
        try
        {
            foreach (var entry in entries)
            {
                await context.Database.ExecuteSqlAsync(
                    $"UPDATE att.RecalcQueue SET LockedUntilUtc = NULL WHERE EmployeeId = {entry.EmployeeId} AND WorkdayDate = {entry.WorkdayDate} AND LockedUntilUtc = {leaseUtc};",
                    CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            LogNotReleased(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 1702, Level = LogLevel.Warning, Message = "The recalculation of a queued date was rejected ({ErrorCode}); it is taken again after a wait.")]
    private static partial void LogRejected(ILogger logger, string errorCode);

    [LoggerMessage(EventId = 1703, Level = LogLevel.Error, Message = "The recalculation of a queued date failed ({ExceptionType}); it is taken again after a wait.")]
    private static partial void LogFailed(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 1704, Level = LogLevel.Error, Message = "A queued date failed {MaxAttempts} times; it waits for a new change of its inputs.")]
    private static partial void LogExhausted(ILogger logger, int maxAttempts);

    [LoggerMessage(EventId = 1705, Level = LogLevel.Warning, Message = "The dates of a batch cut off could not be freed ({ExceptionType}); they are free when their lease ends.")]
    private static partial void LogNotReleased(ILogger logger, string exceptionType);
}

/// <summary>A date a batch took: its key, its reason, the <c>EnqueuedAtUtc</c> it had and its attempts, this one included.</summary>
internal sealed class TakenEntry
{
    public Guid EmployeeId { get; set; }

    public DateOnly WorkdayDate { get; set; }

    public string Reason { get; set; } = "";

    public DateTime EnqueuedAtUtc { get; set; }

    public short Attempts { get; set; }
}
