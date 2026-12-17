using System.Data;
using System.Runtime.ExceptionServices;
using Hangfire;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Notifications.Escalation;

/// <summary>What one part of a run of <see cref="MissingPunchNoticeReconciliationJob"/> did (counts only).</summary>
/// <param name="Read">The occurrences it read (the notices it retried, for the retries).</param>
/// <param name="Delivered">The notices it delivered.</param>
/// <param name="Unroutable">The notices it left without a recipient.</param>
/// <param name="Closed">The notices it closed because their occurrence was no longer open.</param>
/// <param name="Failed">The deliveries that failed and were rolled back on their own, the rest of their page committed: a later run attempts them again.</param>
internal sealed record ReconciliationTally(int Read, int Delivered, int Unroutable, int Closed, int Failed)
{
    /// <summary>Nothing.</summary>
    public static ReconciliationTally None { get; } = new(0, 0, 0, 0, 0);

    /// <summary>This and <paramref name="other"/>.</summary>
    /// <param name="other">Another tally.</param>
    public ReconciliationTally Plus(ReconciliationTally other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return new(Read + other.Read, Delivered + other.Delivered, Unroutable + other.Unroutable, Closed + other.Closed, Failed + other.Failed);
    }

    /// <summary>This and one delivery that did <paramref name="outcome"/>.</summary>
    /// <param name="outcome">What the delivery did.</param>
    public ReconciliationTally With(EscalationDeliveryOutcome outcome) => outcome switch
    {
        EscalationDeliveryOutcome.Delivered => this with { Delivered = Delivered + 1 },
        EscalationDeliveryOutcome.Unroutable => this with { Unroutable = Unroutable + 1 },
        EscalationDeliveryOutcome.Closed => this with { Closed = Closed + 1 },
        _ => this,
    };

    /// <summary>This and one delivery that failed.</summary>
    public ReconciliationTally WithFailure() => this with { Failed = Failed + 1 };
}

/// <summary>How a run of <see cref="MissingPunchNoticeReconciliationJob"/> ended.</summary>
internal enum ReconciliationStatus
{
    /// <summary>The switch is off: nothing was read or written.</summary>
    NotRun,

    /// <summary>Another run of the tenant held it: this one stopped where it was, and that one goes on from the checkpoints.</summary>
    Busy,

    /// <summary>It ran every part up to its limits.</summary>
    Ran,
}

/// <summary>What one run of <see cref="MissingPunchNoticeReconciliationJob"/> did in its tenant: what each part committed, counts only.</summary>
/// <param name="Status">How it ended.</param>
/// <param name="Initial">The initial part.</param>
/// <param name="Retries">The retries of the notices <c>Pending</c> and <c>Unroutable</c>.</param>
/// <param name="Periodic">The periodic part.</param>
/// <param name="Backup">The backup.</param>
/// <param name="InitialCompleted">Whether the initial part completed in this run.</param>
/// <param name="BackupPassCompleted">Whether a pass of the backup completed in this run.</param>
internal sealed record ReconciliationRun(
    ReconciliationStatus Status,
    ReconciliationTally Initial,
    ReconciliationTally Retries,
    ReconciliationTally Periodic,
    ReconciliationTally Backup,
    bool InitialCompleted,
    bool BackupPassCompleted)
{
    /// <summary>A run with the switch off.</summary>
    public static ReconciliationRun NotRun { get; } = new(
        ReconciliationStatus.NotRun, ReconciliationTally.None, ReconciliationTally.None, ReconciliationTally.None, ReconciliationTally.None, false, false);

    /// <summary>Every part together.</summary>
    public ReconciliationTally Total => Initial.Plus(Retries).Plus(Periodic).Plus(Backup);
}

/// <summary>
/// The reconciliation of the notices of escalated missing punches of one tenant (RN-025 "Conciliación", D59; 05 §9.2
/// <c>MissingPunchNoticeReconciliationJob</c>, queue <c>notifications</c>; BLK-F1-021 part 21g-2): it recovers, from the open escalated occurrences of
/// Attendance (<see cref="IAttendanceQueries.ListEscalatedOccurrencesAsync"/>, never <c>att.MissingPunch</c> nor the outbox), the notice of every occurrence
/// whose event <c>MissingPunchEscalatedV1</c> did not deliver it (lost, poisoned, consumed before 21g-1, or committed behind a page), and retries the
/// notices left <c>Pending</c> or <c>Unroutable</c>. <see cref="MissingPunchNoticeReconciliationFanOut"/> enqueues it every hour per tenant in operation
/// while its switch is on (<see cref="MissingPunchReconciliationOptions"/>), and it runs inside its tenant (<c>TenantJobFilter</c>).
/// </summary>
/// <remarks>
/// <para>Its state is the row of the tenant in <c>notif.MissingPunchReconciliation</c>. A run, in order:</para>
/// <list type="number">
/// <item>The row: created the first time with the cutoff at the start of that run; a later start, or one that collides with another, never moves it.</item>
/// <item>The initial part: the occurrences escalated before the cutoff (<see cref="ReconciliationWindows.Initial"/>), by pages from its checkpoint, until
/// the last; <c>InitialCompletedAtUtc</c> only with the last page, in its transaction. <c>SUPUESTO</c>: without a limit of pages per run, because the
/// window ends at the cutoff and the open escalated occurrences of a tenant are few; a run that fails goes on from the checkpoint.</item>
/// <item>The retries: the notices <c>Pending</c> or <c>Unroutable</c> not attempted since the run started, oldest attempt first (the filtered index of
/// 06), up to <see cref="MissingPunchReconciliationOptions.RetriesPerRun"/>, each with <see cref="IEscalationNoticeDelivery.RetryAsync"/>: an
/// <c>Unroutable</c> notice whose occurrence regained a recipient is delivered, once.</item>
/// <item>The periodic part: <see cref="ReconciliationWindows.Periodic"/> from its checkpoint, up to
/// <see cref="MissingPunchReconciliationOptions.PeriodicPagesPerRun"/> pages. Its checkpoint is the position of the last occurrence it processed, so it
/// starts at <c>cutoff − margin</c> and never passes <c>now − margin</c>.</item>
/// <item>The backup: up to <see cref="MissingPunchReconciliationOptions.BackupPagesPerRun"/> pages of a pass over every open escalated occurrence, without a
/// lower bound (<see cref="ReconciliationWindows.Backup"/>), from its checkpoint; at the end of a pass, <c>BackupPassCompletedAtUtc</c> and no checkpoint, and
/// the next pass waits for the next run.</item>
/// </list>
/// <para>
/// Every page is one transaction of the unit of work, with the application lock of the reconciliation of the tenant (<c>sp_getapplock</c>, owned by the
/// transaction, without waiting): it reads the row, reads the page, delivers the occurrences of the page that have no notice
/// (<see cref="IEscalationNoticeDelivery.DeliverRecoveredAsync"/>; one that has a notice is final, or a retry's) and moves the checkpoint. So a page that
/// fails leaves its checkpoint where it was, and two runs of the tenant at once never process the same page: the second finds the lock taken, stops
/// (<see cref="ReconciliationStatus.Busy"/>) and leaves the rest to the first. A notice the event delivers at the same time is the same notice: the key and
/// the version of the notice decide which one delivers it (21g-1).
/// </para>
/// <para>
/// Each delivery of a page is isolated from the rest of the page by a savepoint of its transaction (<c>SAVE TRANSACTION</c>; the connections of the
/// application leave <c>XACT_ABORT</c> off and do not use MARS, so an error of a statement leaves the transaction able to roll back to it). A delivery that
/// throws is rolled back to its savepoint, its notice and its notifications with it, is counted as <see cref="ReconciliationTally.Failed"/> by the type of
/// its exception only, and the page goes on. So an occurrence or a notice that always fails blocks nothing: in the initial part, the periodic part and the
/// backup the checkpoint passes it, without a notice, and the next pass of the backup attempts it again (<c>SUPUESTO</c>: the initial part completes with
/// the occurrences whose delivery failed, because the backup retries them); in the retries its notice records the attempt (<c>Attempts</c> and
/// <c>LastAttemptAtUtc</c>), so the same run does not attempt it again and the next one takes it last. A failure that leaves the transaction unable to roll
/// back to the savepoint (a deadlock, which rolls it back whole; an error that dooms it; a connection that broke) fails the page with the exception of the
/// delivery, as a cancellation does; and so does every failure outside a delivery: the lock, the row, the page of Attendance, the checkpoint.
/// </para>
/// <para>
/// A run that fails records <c>LastRunAtUtc</c>, one more <c>Attempts</c> and the name of the type of its exception as <c>LastErrorCode</c> (never its
/// message) in a transaction of its own, and throws for Hangfire to retry it; one that ends records <c>LastRunAtUtc</c> and clears both. Either way the
/// notices it left without a recipient in what it committed raise one alert of the tenant (<see cref="EscalationNoticeAlerts"/>), with their count and the
/// reference of the first, not one per notice and run; and the deliveries that failed in what it committed raise another one, with their count and the code
/// of the first.
/// </para>
/// </remarks>
/// <param name="context">The context of <c>notif</c>, in the tenant of the job.</param>
/// <param name="unitOfWork">The unit of work: one transaction per page.</param>
/// <param name="attendance">The open escalated occurrences of Attendance.</param>
/// <param name="delivery">The delivery of the notices (21g-1).</param>
/// <param name="clock">The clock.</param>
/// <param name="options">The switch and the limits.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class MissingPunchNoticeReconciliationJob(
    NotificationsDbContext context,
    IUnitOfWork unitOfWork,
    IAttendanceQueries attendance,
    IEscalationNoticeDelivery delivery,
    IClock clock,
    IOptions<MissingPunchReconciliationOptions> options,
    ILogger<MissingPunchNoticeReconciliationJob> logger)
{
    /// <summary>The savepoint that isolates each delivery of a page (SQL Server: at most 32 characters).</summary>
    private const string DeliverySavepoint = "NoticeReconciliationDelivery";

    /// <summary>The name of the application lock of the reconciliation of a tenant.</summary>
    /// <param name="tenant">The tenant.</param>
    public static string LockResource(TenantId tenant) => $"notif.MissingPunchReconciliation/{tenant.Value:N}";

    /// <summary>The code of the error of a run that failed: the name of the type of its exception, its letters and digits only, never its message.</summary>
    /// <param name="exception">The exception.</param>
    public static string ErrorCode(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var code = new string([.. exception.GetType().Name.Where(char.IsAsciiLetterOrDigit)]);
        return code.Length == 0 ? nameof(Exception) : code[..Math.Min(code.Length, NotificationsVocabulary.LastErrorCodeLength)];
    }

    /// <summary>Reconciles the notices of the escalated missing punches of <paramref name="tenant"/>.</summary>
    /// <param name="tenant">The tenant (the scope of the job, 05 §9.2).</param>
    /// <param name="cancellationToken">Cancels the run between two pages, or the page in progress, which rolls back.</param>
    /// <returns>What the run committed.</returns>
    [AutomaticRetry(Attempts = 3, OnAttemptsExceeded = AttemptsExceededAction.Delete, ExceptOn = [typeof(JobWithoutTenantException)])]
    public async Task<ReconciliationRun> RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            // Turned off after the run was enqueued: nothing is read or written.
            return ReconciliationRun.NotRun;
        }

        var run = new RunState(tenant, MissingPunchReconciliation.Truncated(clock.GetCurrentInstant()));
        try
        {
            var status = await ReconcileAsync(run, settings, cancellationToken).ConfigureAwait(false);
            if (status == ReconciliationStatus.Ran)
            {
                await RecordSuccessAsync(tenant, cancellationToken).ConfigureAwait(false);
            }

            var result = run.Result(status);
            var total = result.Total;
            LogRun(logger, status, total.Read, total.Delivered, total.Unroutable, total.Closed, total.Failed, result.InitialCompleted, result.BackupPassCompleted);
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var code = ErrorCode(exception);
            LogFailed(logger, code);
            await RecordFailureAsync(tenant, code).ConfigureAwait(false);
            throw;
        }
        finally
        {
            context.ChangeTracker.Clear();
            if (run.Unroutable > 0)
            {
                EscalationNoticeAlerts.Unroutable(
                    logger, tenant, run.Unroutable, EscalationNoticeReference.Of(tenant, run.FirstUnroutable!.Value, EscalationNoticeChannel.Web));
            }

            if (run.Failed > 0)
            {
                EscalationNoticeAlerts.ReconciliationFailed(logger, tenant, run.Failed, run.FirstFailure!);
            }
        }
    }

    private async Task<ReconciliationStatus> ReconcileAsync(RunState run, MissingPunchReconciliationOptions settings, CancellationToken cancellationToken)
    {
        if (await PageAsync(run, Part.None, token => StartAsync(run, token), cancellationToken).ConfigureAwait(false) == PageEnd.Busy)
        {
            return ReconciliationStatus.Busy;
        }

        PageEnd end;
        do
        {
            end = await PageAsync(run, Part.Initial, token => InitialPageAsync(settings.PageSize, token), cancellationToken).ConfigureAwait(false);
        }
        while (end == PageEnd.More);

        if (end == PageEnd.Busy)
        {
            return ReconciliationStatus.Busy;
        }

        for (var left = settings.RetriesPerRun; left > 0; left -= settings.PageSize)
        {
            var size = Math.Min(left, settings.PageSize);
            end = await PageAsync(run, Part.Retries, token => RetryPageAsync(run.Start, size, token), cancellationToken).ConfigureAwait(false);
            if (end != PageEnd.More)
            {
                break;
            }
        }

        if (end == PageEnd.Busy)
        {
            return ReconciliationStatus.Busy;
        }

        for (var page = 0; page < settings.PeriodicPagesPerRun; page++)
        {
            end = await PageAsync(run, Part.Periodic, token => PeriodicPageAsync(run.Start, settings, token), cancellationToken).ConfigureAwait(false);
            if (end != PageEnd.More)
            {
                break;
            }
        }

        if (end == PageEnd.Busy)
        {
            return ReconciliationStatus.Busy;
        }

        for (var page = 0; page < settings.BackupPagesPerRun; page++)
        {
            end = await PageAsync(run, Part.Backup, token => BackupPageAsync(settings.PageSize, token), cancellationToken).ConfigureAwait(false);
            if (end != PageEnd.More)
            {
                break;
            }
        }

        return end == PageEnd.Busy ? ReconciliationStatus.Busy : ReconciliationStatus.Ran;
    }

    /// <summary>
    /// The row of the tenant, created the first time with the cutoff at the start of the run. A row already there is never touched; one another start
    /// inserted first (the key collides) is the one that stays, with its cutoff (RN-025: the cutoff does not change).
    /// </summary>
    private async Task<Page> StartAsync(RunState run, CancellationToken cancellationToken)
    {
        if (await context.Reconciliations.AsNoTracking().AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return Page.Ended;
        }

        context.Reconciliations.Add(MissingPunchReconciliation.Start(run.Tenant, run.Start));
        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another start inserted it and committed (the key waited for it): its cutoff stays. EF rolled the statement back to its savepoint.
            context.ChangeTracker.Clear();
        }

        return Page.Ended;
    }

    /// <summary>One page of the initial part: <c>InitialCompletedAtUtc</c> with the last one, only after it was processed, in its transaction.</summary>
    private async Task<Page> InitialPageAsync(int pageSize, CancellationToken cancellationToken)
    {
        var row = await RowAsync(cancellationToken).ConfigureAwait(false);
        if (row.InitialCompletedAtUtc is not null)
        {
            return Page.Ended;
        }

        var page = await ListAsync(ReconciliationWindows.Initial(row.Cutoff), row.InitialCheckpointJson, pageSize, cancellationToken).ConfigureAwait(false);
        var processed = await DeliverWithoutNoticeAsync(page.Occurrences, cancellationToken).ConfigureAwait(false);
        var completed = page.Next is null;
        var checkpoint = completed ? null : ReconciliationCheckpoint.Write(page.Occurrences[^1].Position);
        var completedAt = completed ? MissingPunchReconciliation.Stored(clock.GetCurrentInstant()) : (DateTime?)null;
        await UpdateAsync(
                setters => setters.SetProperty(static row => row.InitialCheckpointJson, checkpoint).SetProperty(static row => row.InitialCompletedAtUtc, completedAt),
                cancellationToken)
            .ConfigureAwait(false);
        return processed with { End = completed ? PageEnd.Ended : PageEnd.More, Completed = completed };
    }

    /// <summary>
    /// One batch of the retries: the notices <c>Pending</c> or <c>Unroutable</c> whose last attempt is before the start of the run (or that have none),
    /// oldest first, so a run attempts each one at most once. A retry that fails records its attempt (<see cref="RecordFailedAttemptAsync"/>), so it is not
    /// taken again in this run and goes behind the others in the next one.
    /// </summary>
    private async Task<Page> RetryPageAsync(Instant start, int size, CancellationToken cancellationToken)
    {
        var startUtc = MissingPunchReconciliation.Stored(start);
        var due = await context.EscalationNotices.AsNoTracking()
            .Where(notice => notice.Channel == EscalationNoticeChannel.Web
                && (notice.Status == EscalationNoticeStatus.Pending || notice.Status == EscalationNoticeStatus.Unroutable)
                && (notice.LastAttemptAtUtc == null || notice.LastAttemptAtUtc < startUtc))
            .OrderBy(static notice => notice.LastAttemptAtUtc)
            .ThenBy(static notice => notice.OccurrenceId)
            .Select(static notice => notice.OccurrenceId)
            .Take(size)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var page = new Page(due.Count < size ? PageEnd.Ended : PageEnd.More, ReconciliationTally.None with { Read = due.Count }, null, null, false);
        foreach (var occurrence in due)
        {
            var attempt = await IsolatedAsync(token => delivery.RetryAsync(occurrence, token), cancellationToken).ConfigureAwait(false);
            if (attempt.Failure is not null)
            {
                await RecordFailedAttemptAsync(occurrence, cancellationToken).ConfigureAwait(false);
            }

            page = page.With(occurrence, attempt);
        }

        return page;
    }

    /// <summary>One page of the periodic part, from its checkpoint to the position of the last occurrence it processed.</summary>
    private async Task<Page> PeriodicPageAsync(Instant start, MissingPunchReconciliationOptions settings, CancellationToken cancellationToken)
    {
        var row = await RowAsync(cancellationToken).ConfigureAwait(false);
        if (ReconciliationWindows.Periodic(row.Cutoff, start, settings.MarginDuration) is not { } window)
        {
            return Page.Ended;
        }

        var page = await ListAsync(window, row.PeriodicCheckpointJson, settings.PageSize, cancellationToken).ConfigureAwait(false);
        if (page.Occurrences.Count == 0)
        {
            return Page.Ended;
        }

        var processed = await DeliverWithoutNoticeAsync(page.Occurrences, cancellationToken).ConfigureAwait(false);
        var checkpoint = ReconciliationCheckpoint.Write(page.Occurrences[^1].Position);
        await UpdateAsync(setters => setters.SetProperty(static row => row.PeriodicCheckpointJson, checkpoint), cancellationToken).ConfigureAwait(false);
        return processed with { End = page.Next is null ? PageEnd.Ended : PageEnd.More };
    }

    /// <summary>
    /// One page of the pass of the backup in progress: at its end, the pass completes (<c>BackupPassCompletedAtUtc</c>, which bounds the next pass) and its
    /// checkpoint is cleared, so the next pass starts again from the first occurrence.
    /// </summary>
    private async Task<Page> BackupPageAsync(int pageSize, CancellationToken cancellationToken)
    {
        var row = await RowAsync(cancellationToken).ConfigureAwait(false);
        var page = await ListAsync(ReconciliationWindows.Backup(row.Cutoff, row.BackupPassCompletedAt), row.BackupCheckpointJson, pageSize, cancellationToken)
            .ConfigureAwait(false);
        var processed = await DeliverWithoutNoticeAsync(page.Occurrences, cancellationToken).ConfigureAwait(false);
        if (page.Next is null)
        {
            var completedAt = MissingPunchReconciliation.Stored(clock.GetCurrentInstant());
            await UpdateAsync(
                    setters => setters.SetProperty(static row => row.BackupCheckpointJson, (string?)null)
                        .SetProperty(static row => row.BackupPassCompletedAtUtc, completedAt),
                    cancellationToken)
                .ConfigureAwait(false);
            return processed with { End = PageEnd.Ended, Completed = true };
        }

        var checkpoint = ReconciliationCheckpoint.Write(page.Occurrences[^1].Position);
        await UpdateAsync(setters => setters.SetProperty(static row => row.BackupCheckpointJson, checkpoint), cancellationToken).ConfigureAwait(false);
        return processed with { End = PageEnd.More };
    }

    private async Task<EscalatedOccurrencePage> ListAsync(Interval window, string? checkpoint, int pageSize, CancellationToken cancellationToken)
    {
        var page = await attendance.ListEscalatedOccurrencesAsync(window, ReconciliationCheckpoint.Read(checkpoint), pageSize, cancellationToken)
            .ConfigureAwait(false);
        if (page.Occurrences.Count == 0 && page.Next is not null)
        {
            throw new InvalidOperationException("A page of escalated occurrences was empty and said more followed.");
        }

        return page;
    }

    /// <summary>
    /// Delivers the occurrences of a page that have no notice, each one isolated (<see cref="IsolatedAsync"/>). One that has a notice is left to it:
    /// delivered or closed it is final, and <c>Pending</c> or <c>Unroutable</c> it is the retries'. One whose delivery failed is left without a notice,
    /// for the backup.
    /// </summary>
    private async Task<Page> DeliverWithoutNoticeAsync(IReadOnlyList<EscalatedOccurrence> occurrences, CancellationToken cancellationToken)
    {
        var page = new Page(PageEnd.More, ReconciliationTally.None with { Read = occurrences.Count }, null, null, false);
        if (occurrences.Count == 0)
        {
            return page;
        }

        List<Guid> ids = [.. occurrences.Select(static occurrence => occurrence.OccurrenceId)];
        var noticed = (await context.EscalationNotices.AsNoTracking()
                .Where(notice => notice.Channel == EscalationNoticeChannel.Web && ids.Contains(notice.OccurrenceId))
                .Select(static notice => notice.OccurrenceId)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToHashSet();
        foreach (var occurrence in occurrences.Where(occurrence => !noticed.Contains(occurrence.OccurrenceId)))
        {
            page = page.With(
                occurrence.OccurrenceId, await IsolatedAsync(token => delivery.DeliverRecoveredAsync(occurrence, token), cancellationToken).ConfigureAwait(false));
        }

        return page;
    }

    /// <summary>
    /// One delivery of a page, isolated from the rest of the page by a savepoint of its transaction. A delivery that throws is rolled back to the savepoint,
    /// whatever it wrote with it, and comes back as failed with the code of its exception (<see cref="ErrorCode"/>), never its message. A cancellation is not
    /// isolated, and neither is a failure after which the transaction cannot roll back to the savepoint (SQL Server rolled it back whole, or doomed it, or
    /// the connection broke): the page fails with the exception of the delivery.
    /// </summary>
    private async Task<DeliveryAttempt> IsolatedAsync(Func<CancellationToken, Task<EscalationDeliveryOutcome>> deliver, CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction is { SupportsSavepoints: true } current
            ? current
            : throw new InvalidOperationException("A delivery of the reconciliation runs in the transaction of its page, which isolates it with a savepoint.");
        await transaction.CreateSavepointAsync(DeliverySavepoint, cancellationToken).ConfigureAwait(false);
        ExceptionDispatchInfo failure;
        try
        {
            return new DeliveryAttempt(await deliver(cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }

        try
        {
            await transaction.RollbackToSavepointAsync(DeliverySavepoint, CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Not swallowed: the page fails with the exception of the delivery, which matters more than the one of the rollback.
        catch (Exception)
#pragma warning restore CA1031
        {
            failure.Throw();
        }

        // The delivery may have left its notice tracked: the savepoint took it back from the database, so it goes from the tracker too.
        context.ChangeTracker.Clear();
        return new DeliveryAttempt(EscalationDeliveryOutcome.Unchanged, ErrorCode(failure.SourceException));
    }

    /// <summary>
    /// The attempt of a retry that failed, on its notice still <c>Pending</c> or <c>Unroutable</c>: one more <c>Attempts</c> (up to the largest
    /// <c>smallint</c>) and <c>LastAttemptAtUtc</c> now, in the transaction of the page, after the savepoint rolled the delivery back. Its status stays.
    /// </summary>
    private async Task RecordFailedAttemptAsync(Guid occurrence, CancellationToken cancellationToken)
    {
        var nowUtc = MissingPunchReconciliation.Stored(clock.GetCurrentInstant());
        await context.EscalationNotices
            .Where(notice => notice.OccurrenceId == occurrence
                && notice.Channel == EscalationNoticeChannel.Web
                && (notice.Status == EscalationNoticeStatus.Pending || notice.Status == EscalationNoticeStatus.Unroutable))
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(static notice => notice.Attempts, static notice => notice.Attempts == short.MaxValue ? short.MaxValue : (short)(notice.Attempts + 1))
                    .SetProperty(static notice => notice.LastAttemptAtUtc, nowUtc)
                    .SetProperty(static notice => notice.UpdatedAtUtc, nowUtc),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>The row of the tenant as it is committed now (the deliveries clear the tracker, so it is never tracked).</summary>
    private Task<MissingPunchReconciliation> RowAsync(CancellationToken cancellationToken) =>
        context.Reconciliations.AsNoTracking().SingleAsync(cancellationToken);

    /// <summary>Updates the row of the tenant in the transaction of the page, and when it changed; exactly one row.</summary>
    private async Task UpdateAsync(Action<UpdateSettersBuilder<MissingPunchReconciliation>> set, CancellationToken cancellationToken)
    {
        var nowUtc = MissingPunchReconciliation.Stored(clock.GetCurrentInstant());
        var updated = await context.Reconciliations.ExecuteUpdateAsync(
                setters =>
                {
                    set(setters);
                    setters.SetProperty(static row => row.UpdatedAtUtc, nowUtc);
                },
                cancellationToken)
            .ConfigureAwait(false);
        if (updated != 1)
        {
            throw new InvalidOperationException("The state of the reconciliation of the tenant was not there to update.");
        }
    }

    /// <summary>One page in its own transaction, under the application lock of the tenant; what it committed is added to the run.</summary>
    private async Task<PageEnd> PageAsync(RunState run, Part part, Func<CancellationToken, Task<Page>> work, CancellationToken cancellationToken)
    {
        try
        {
            var result = await unitOfWork.ExecuteInTransactionAsync<Page>(
                    async token => await TryLockAsync(run.Tenant, token).ConfigureAwait(false)
                        ? await work(token).ConfigureAwait(false)
                        : Page.Busy,
                    cancellationToken)
                .ConfigureAwait(false);
            run.Add(part, result.Value);
            if (result.Value.End == PageEnd.Busy)
            {
                LogBusy(logger);
            }

            return result.Value.End;
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    private async Task<bool> TryLockAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
                $"EXEC {result} = sp_getapplock @Resource = {LockResource(tenant)}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;",
                cancellationToken)
            .ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (taken, cancelled, deadlock victim, bad call) does not.
        return result.Value is int granted && granted >= 0;
    }

    /// <summary>The end of a run that did not fail: <c>LastRunAtUtc</c>, and no attempts nor error.</summary>
    private async Task RecordSuccessAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var nowUtc = MissingPunchReconciliation.Stored(clock.GetCurrentInstant());
        await unitOfWork.ExecuteInTransactionAsync<int>(
                async token => await context.Reconciliations.Where(row => row.TenantId == tenant)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(static row => row.LastRunAtUtc, nowUtc)
                            .SetProperty(static row => row.Attempts, (short)0)
                            .SetProperty(static row => row.LastErrorCode, (string?)null)
                            .SetProperty(static row => row.UpdatedAtUtc, nowUtc),
                        token)
                    .ConfigureAwait(false),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// The end of a run that failed, in a transaction of its own (the one of the page rolled back): <c>LastRunAtUtc</c>, one more attempt (up to the
    /// largest <c>smallint</c>) and the code. A failure here is logged and does not replace the one of the run.
    /// </summary>
    private async Task RecordFailureAsync(TenantId tenant, string code)
    {
        try
        {
            context.ChangeTracker.Clear();
            var nowUtc = MissingPunchReconciliation.Stored(clock.GetCurrentInstant());
            await unitOfWork.ExecuteInTransactionAsync<int>(
                    async token => await context.Reconciliations.Where(row => row.TenantId == tenant)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(static row => row.LastRunAtUtc, nowUtc)
                                .SetProperty(static row => row.Attempts, static row => row.Attempts == short.MaxValue ? short.MaxValue : (short)(row.Attempts + 1))
                                .SetProperty(static row => row.LastErrorCode, code)
                                .SetProperty(static row => row.UpdatedAtUtc, nowUtc),
                            token)
                        .ConfigureAwait(false),
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The failure of the run is the one rethrown; the next run records again.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogFailureNotRecorded(logger, exception.GetType().Name);
        }
    }

    [LoggerMessage(EventId = 2116, Level = LogLevel.Information,
        Message = "Reconciliation of the notices of escalated missing punches ({Status}): {Read} read, {Delivered} delivered, {Unroutable} without a recipient, "
            + "{Closed} closed, {Failed} failed; initial part completed now: {InitialCompleted}; backup pass completed: {BackupPassCompleted}.")]
    private static partial void LogRun(
        ILogger logger, ReconciliationStatus status, int read, int delivered, int unroutable, int closed, int failed, bool initialCompleted, bool backupPassCompleted);

    [LoggerMessage(EventId = 2117, Level = LogLevel.Information, Message = "Another run holds the reconciliation of the escalated notices of this tenant; this one stops.")]
    private static partial void LogBusy(ILogger logger);

    [LoggerMessage(EventId = 2118, Level = LogLevel.Warning, Message = "The reconciliation of the escalated notices of a tenant failed ({ErrorCode}); Hangfire retries it from its checkpoints.")]
    private static partial void LogFailed(ILogger logger, string errorCode);

    [LoggerMessage(EventId = 2119, Level = LogLevel.Warning, Message = "The failure of the reconciliation of the escalated notices could not be recorded ({ExceptionType}).")]
    private static partial void LogFailureNotRecorded(ILogger logger, string exceptionType);

    private enum Part
    {
        None,
        Initial,
        Retries,
        Periodic,
        Backup,
    }

    private enum PageEnd
    {
        More,
        Ended,
        Busy,
    }

    /// <summary>What one delivery of a page did, or the code of its failure (<see cref="IsolatedAsync"/>).</summary>
    private readonly record struct DeliveryAttempt(EscalationDeliveryOutcome Outcome, string? Failure);

    /// <summary>What one page committed.</summary>
    private sealed record Page(PageEnd End, ReconciliationTally Tally, Guid? FirstUnroutable, string? FirstFailure, bool Completed)
    {
        public static Page Ended { get; } = new(PageEnd.Ended, ReconciliationTally.None, null, null, false);

        public static Page Busy { get; } = new(PageEnd.Busy, ReconciliationTally.None, null, null, false);

        public Page With(Guid occurrence, DeliveryAttempt attempt) => attempt.Failure is { } failure
            ? this with { Tally = Tally.WithFailure(), FirstFailure = FirstFailure ?? failure }
            : this with
            {
                Tally = Tally.With(attempt.Outcome),
                FirstUnroutable = FirstUnroutable ?? (attempt.Outcome == EscalationDeliveryOutcome.Unroutable ? occurrence : null),
            };
    }

    /// <summary>What the run committed so far.</summary>
    private sealed class RunState(TenantId tenant, Instant start)
    {
        private readonly Dictionary<Part, ReconciliationTally> _tallies = [];
        private bool _initialCompleted;
        private bool _backupPassCompleted;

        public TenantId Tenant { get; } = tenant;

        /// <summary>The start of the run, to the millisecond: the end of the periodic window is <c>Start − margin</c>.</summary>
        public Instant Start { get; } = start;

        public int Unroutable { get; private set; }

        public Guid? FirstUnroutable { get; private set; }

        public int Failed { get; private set; }

        public string? FirstFailure { get; private set; }

        public void Add(Part part, Page page)
        {
            _tallies[part] = Tally(part).Plus(page.Tally);
            Unroutable += page.Tally.Unroutable;
            FirstUnroutable ??= page.FirstUnroutable;
            Failed += page.Tally.Failed;
            FirstFailure ??= page.FirstFailure;
            _initialCompleted |= part == Part.Initial && page.Completed;
            _backupPassCompleted |= part == Part.Backup && page.Completed;
        }

        public ReconciliationRun Result(ReconciliationStatus status) =>
            new(status, Tally(Part.Initial), Tally(Part.Retries), Tally(Part.Periodic), Tally(Part.Backup), _initialCompleted, _backupPassCompleted);

        private ReconciliationTally Tally(Part part) => _tallies.GetValueOrDefault(part) ?? ReconciliationTally.None;
    }
}
