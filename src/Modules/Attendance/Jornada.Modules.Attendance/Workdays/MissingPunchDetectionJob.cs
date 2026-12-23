using Hangfire;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NodaTime;

namespace Jornada.Modules.Attendance.Workdays;

/// <summary>
/// <c>MissingPunchDetectionJob</c> (05 §9.2: every 5 min, per tenant, queue <c>default</c>; RN-025 a; BLK-F1-017 part 17d-2): queues the recalculation of
/// every open workday of its tenant whose deadline passed (<see cref="WorkdayRecord.OpenUntilUtc"/>) or that has none, so that the recalculation closes it and its missing
/// exit becomes a <c>MissingPunch(ClockOut)</c> (and its open break a <c>MissingPunch(BreakEnd)</c>) with its <c>MissingPunchDetectedV1</c>
/// (<see cref="MissingPunches"/>). It never invents a punch nor estimates hours: it only asks for the recalculation that RN-005 already decides.
/// </summary>
/// <remarks>
/// <para>
/// It runs inside its tenant (<c>TenantJobFilter</c>), so it only sees and writes the rows of that tenant. A date already in <c>att.RecalcQueue</c> is left as
/// it is (its attempts and its wait are kept: a date that failed is not retried sooner, and one that used all its attempts waits for a change of its inputs);
/// a date that is not there enters with the reason <see cref="Reason"/>. Once its recalculation closes the workday, its deadline is null and the job no longer
/// finds it.
/// </para>
/// <para>
/// Then it enqueues a <see cref="RecalculateWorkdaysJob"/> of the tenant when a date entered or when the queue has a date that a job could take now: the safety
/// net of the dates whose job could not be enqueued after their commit (part 17c-2, §6 of the note).
/// </para>
/// <para>
/// Last, while the switch of the platform is on (<see cref="MissingPunchEscalationOptions"/>, off by default), it escalates the open missing punches whose
/// deadline passed (<c>missing_punch_escalation_days</c> × 24 h after their detection): it revalidates each one and publishes <c>MissingPunchEscalatedV1</c>
/// once per occurrence (<see cref="MissingPunchEscalator"/>; RN-025, D59; BLK-F1-017 part 17d-3b). Off, it escalates nothing and publishes nothing.
/// </para>
/// <para>
/// It is not retried by Hangfire: the next run, 5 minutes later, does the same, and a failed run is not kept (it is logged by Hangfire).
/// </para>
/// </remarks>
internal sealed partial class MissingPunchDetectionJob(
    AttendanceDbContext context, IWorkdayRecalculationJobs jobs, IClock clock, ILogger<MissingPunchDetectionJob> logger, MissingPunchEscalator escalator)
{
    /// <summary>The reason of the dates it queues (<c>LastRecalcReason</c> of their workdays; 1 to 48 ASCII letters or digits).</summary>
    public const string Reason = "OpenWorkdayExpired";

    /// <summary>The most dates it queues in one write; it writes again until none is left. The tests lower it.</summary>
    internal int BatchSize { get; init; } = 500;

    /// <summary>One run over the tenant.</summary>
    /// <param name="tenant">The tenant (the argument that <c>TenantJobFilter</c> opens its scope with).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        var nowUtc = WorkdayRecords.Utc(now);
        var entered = await QueueExpiredAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        if (entered > 0 || await HasTakeableAsync(nowUtc, cancellationToken).ConfigureAwait(false))
        {
            jobs.Enqueue(tenant);
        }

        await escalator.RunAsync(now, cancellationToken).ConfigureAwait(false);
    }

    // Queues the expired open workdays that are not queued yet, in batches, and returns how many dates entered. An open workday without its deadline
    // (written before the column existed, or by the code of the previous version while both run) is queued too: nothing else would recalculate it, and its
    // recalculation writes the deadline or closes it.
    private async Task<int> QueueExpiredAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        var entered = 0;
        while (true)
        {
            var expired = await context.WorkdayRecords
                .AsNoTracking()
                .Where(record => record.IsOpen && (record.OpenUntilUtc == null || record.OpenUntilUtc <= nowUtc)
                    && !context.RecalcQueue.Any(entry => entry.EmployeeId == record.EmployeeId && entry.WorkdayDate == record.WorkdayDate))
                .Select(static record => new { record.EmployeeId, record.WorkdayDate })
                .Distinct()
                .OrderBy(static key => key.WorkdayDate)
                .Take(BatchSize)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (expired.Count == 0)
            {
                return entered;
            }

            context.RecalcQueue.AddRange(expired.Select(key =>
                new RecalcQueueEntry { EmployeeId = key.EmployeeId, WorkdayDate = key.WorkdayDate, Reason = Reason, EnqueuedAtUtc = nowUtc }));
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
            {
                // A change of the same date queued it meanwhile (its consumer enqueues its job): this batch waits for the next run, and the queue now has
                // a date to take, so the job is still enqueued below.
                context.ChangeTracker.Clear();
                LogRaced(logger);
                return entered;
            }

            context.ChangeTracker.Clear();
            entered += expired.Count;
            if (expired.Count < BatchSize)
            {
                return entered;
            }
        }
    }

    // The predicate of the batches of RecalculateWorkdaysJob: free (or its lease or wait over) and with attempts left.
    private Task<bool> HasTakeableAsync(DateTime nowUtc, CancellationToken cancellationToken) =>
        context.RecalcQueue.AnyAsync(
            entry => (entry.LockedUntilUtc == null || entry.LockedUntilUtc <= nowUtc) && entry.Attempts < RecalcQueuePolicy.MaxAttempts, cancellationToken);

    [LoggerMessage(EventId = 1706, Level = LogLevel.Information, Message = "A change queued an expired open workday while it was being queued; the rest of its batch is queued in the next run.")]
    private static partial void LogRaced(ILogger logger);
}
