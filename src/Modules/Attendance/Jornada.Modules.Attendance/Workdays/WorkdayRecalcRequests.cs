using Jornada.Application;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// Queues the recalculation of dates of a worker (05 §11.2, 06 ENT-RecalcQueue; BLK-F1-017 part 17c-2): one row of <c>att.RecalcQueue</c> per worker and
/// date, so a burst of changes coalesces into one calculation. The consumers of the changes of the inputs of a workday use it
/// (<see cref="WorkdayInputsChangedConsumer"/>, <see cref="AgreementAcceptedConsumer"/>).
/// </summary>
/// <remarks>
/// It queues the dates named and one more on each side (<see cref="RecalcQueuePolicy.Queued"/>; BLK-F1-019 part 19e-3): a punch can move its workday to or
/// from the date that a correction gave it, two days from its own.
/// A date that enters the queue enqueues a <see cref="RecalculateWorkdaysJob"/> of the tenant once the delivery commits, so the job never runs before the row
/// exists. A change of a date already queued refreshes its row (the reason, a later <c>EnqueuedAtUtc</c> and no attempts) and enqueues nothing: the job
/// that was enqueued with it takes it, one that holds it sees that it changed, keeps it and takes it again, and one scheduled for its wait takes it when
/// the wait ends. Only a date that had used all its attempts, which no job takes, enqueues one as if it entered.
/// <c>SUPUESTO:</c> this is the deduplication of 06 ENT-RecalcQueue. When the enqueue fails after the commit (Hangfire does not answer), the rows wait for
/// the next date of the tenant that enters the queue, whose job takes every date it finds.
/// </remarks>
internal sealed partial class WorkdayRecalcRequests(
    AttendanceDbContext context, IUnitOfWork unitOfWork, IWorkdayRecalculationJobs jobs, IClock clock, ILogger<WorkdayRecalcRequests> logger)
{
    /// <summary>Queues the dates from <paramref name="first"/> to <paramref name="last"/> of <paramref name="employee"/>, and one more on each side.</summary>
    /// <param name="tenant">The tenant of the delivery, whose job is enqueued.</param>
    /// <param name="employee">The worker.</param>
    /// <param name="first">The first date whose workday may change.</param>
    /// <param name="last">The last one; the same date when only one may change.</param>
    /// <param name="reason">Why (<c>Reason</c>, then <c>LastRecalcReason</c>): a code of at most 48 ASCII letters or digits.</param>
    /// <param name="cancellationToken">Cancels the writing.</param>
    /// <exception cref="ArgumentException">The last date is before the first one, or there are more than <see cref="RecalcQueuePolicy.MaxDays"/>.</exception>
    public async Task QueueAsync(TenantId tenant, EmployeeId employee, LocalDate first, LocalDate last, string reason, CancellationToken cancellationToken)
    {
        var days = RecalcQueuePolicy.Queued(first, last);
        var from = days[0];
        var to = days[^1];
        var queued = await context.RecalcQueue
            .Where(entry => entry.EmployeeId == employee && entry.WorkdayDate >= from && entry.WorkdayDate <= to)
            .ToDictionaryAsync(static entry => entry.WorkdayDate, cancellationToken)
            .ConfigureAwait(false);
        var now = WorkdayRecords.Utc(clock.GetCurrentInstant());
        var enqueue = false;
        foreach (var day in days)
        {
            if (queued.TryGetValue(day, out var entry))
            {
                enqueue |= RecalcQueuePolicy.Exhausted(entry.Attempts);
                entry.Reason = reason;
                entry.EnqueuedAtUtc = RecalcQueuePolicy.Requeued(entry.EnqueuedAtUtc, now);
                entry.Attempts = 0;
            }
            else
            {
                context.RecalcQueue.Add(new RecalcQueueEntry { EmployeeId = employee, WorkdayDate = day, Reason = reason, EnqueuedAtUtc = now });
                enqueue = true;
            }
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        if (!enqueue)
        {
            return;
        }

        if (!unitOfWork.TryDeferToOuterTransaction(committed =>
            {
                if (committed)
                {
                    Enqueue(tenant);
                }

                return ValueTask.CompletedTask;
            }))
        {
            Enqueue(tenant);
        }
    }

    private void Enqueue(TenantId tenant)
    {
        try
        {
            jobs.Enqueue(tenant);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Thrown after the commit, it would only fail a delivery that its inbox record already marks as done: the retry would skip it.
            LogNotEnqueued(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 1701, Level = LogLevel.Error, Message = "The recalculation of the queued workdays could not be enqueued ({ExceptionType}); the next date that enters the queue of the tenant enqueues it.")]
    private static partial void LogNotEnqueued(ILogger logger, string exceptionType);
}
