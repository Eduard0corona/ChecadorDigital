using Jornada.Application;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// Queues the recalculation of the dates whose inputs changed (05 §11.2, 06 ENT-RecalcQueue; BLK-F1-017 part 17c-2): one row of <c>att.RecalcQueue</c> per
/// worker and date, so a burst of changes coalesces into one calculation.
/// </summary>
/// <remarks>
/// It queues the dates of the change and one more on each side (<see cref="RecalcQueuePolicy.Queued"/>; BLK-F1-019 part 19e-3): a punch can move its
/// workday to or from the date that a correction gave it, two days from its own.
/// A date that enters the queue enqueues a <see cref="RecalculateWorkdaysJob"/> of the tenant once the delivery commits, so the job never runs before the row
/// exists. A change of a date already queued refreshes its row (the reason, a later <c>EnqueuedAtUtc</c> and no attempts) and enqueues nothing: the job
/// that was enqueued with it takes it, one that holds it sees that it changed, keeps it and takes it again, and one scheduled for its wait takes it when
/// the wait ends. Only a date that had used all its attempts, which no job takes, enqueues one as if it entered.
/// <c>SUPUESTO:</c> this is the deduplication of 06 ENT-RecalcQueue. When the enqueue fails after the commit (Hangfire does not answer), the rows wait for
/// the next date of the tenant that enters the queue, whose job takes every date it finds.
/// </remarks>
internal sealed partial class WorkdayInputsChangedConsumer(
    AttendanceDbContext context, IUnitOfWork unitOfWork, IWorkdayRecalculationJobs jobs, IClock clock, ILogger<WorkdayInputsChangedConsumer> logger)
    : IIntegrationEventConsumer<WorkdayInputsChangedV1>
{
    public async Task HandleAsync(WorkdayInputsChangedV1 integrationEvent, IntegrationEventContext eventContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        ArgumentNullException.ThrowIfNull(eventContext);
        var days = RecalcQueuePolicy.Queued(integrationEvent.From, integrationEvent.To);
        var employee = integrationEvent.EmployeeId;
        var first = days[0];
        var last = days[^1];
        var queued = await context.RecalcQueue
            .Where(entry => entry.EmployeeId == employee && entry.WorkdayDate >= first && entry.WorkdayDate <= last)
            .ToDictionaryAsync(static entry => entry.WorkdayDate, cancellationToken)
            .ConfigureAwait(false);
        var now = WorkdayRecords.Utc(clock.GetCurrentInstant());
        var reason = integrationEvent.Reason.ToString();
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

        var tenant = eventContext.TenantId;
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
