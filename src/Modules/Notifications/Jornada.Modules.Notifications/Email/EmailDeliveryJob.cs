using System.Data;
using Hangfire;
using Jornada.Infrastructure.Identity.Accounts;
using Jornada.Modules.Notifications.Domain;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NodaTime;

namespace Jornada.Modules.Notifications.Email;

/// <summary>An e-mail delivery that is due, with what its e-mail needs from its notification (never its address: that is read when it is sent).</summary>
/// <param name="NotificationId">The notification.</param>
/// <param name="Attempts">The attempts made.</param>
/// <param name="LastErrorCode">The failure of the last attempt, when it is retried (<see cref="EmailRetryPolicy.Retryable"/>); null before the first.</param>
/// <param name="Recipient">The user it is for.</param>
/// <param name="EventCode">The event of the notification.</param>
/// <param name="TitleKey">The key of its templates in the catalog.</param>
/// <param name="DeliverAfterUtc">When the notification was delivered.</param>
internal sealed record DueEmail(
    Guid NotificationId, short Attempts, string? LastErrorCode, UserId Recipient, string EventCode, string TitleKey, DateTime DeliverAfterUtc);

/// <summary>What one run of <see cref="EmailDeliveryJob"/> did in its tenant (counts only).</summary>
/// <param name="Ran">Whether it ran: false when e-mail is off or another run held the tenant.</param>
/// <param name="Sent">E-mails the provider accepted.</param>
/// <param name="Retried">E-mails left pending for a later attempt.</param>
/// <param name="Failed">E-mails that failed for good.</param>
/// <param name="Skipped">Deliveries skipped because the recipient has no confirmed address.</param>
/// <param name="Abandoned">Attempts an earlier run claimed and never recorded, now failed with an unknown outcome.</param>
internal sealed record EmailRun(bool Ran, int Sent, int Retried, int Failed, int Skipped, int Abandoned)
{
    /// <summary>A run that did nothing.</summary>
    public static EmailRun NotRun { get; } = new(Ran: false, 0, 0, 0, 0, 0);
}

/// <summary>
/// Sends the pending e-mails of the notifications of one tenant (05 §9.2, queue <c>notifications</c>; 05 §10.2 step 5; RF-NOT-001; BLK-F1-021 part 21f):
/// <see cref="EmailDeliveryFanOut"/> enqueues it every minute per tenant in operation while e-mail is on (D58), and it runs inside its tenant
/// (<c>TenantJobFilter</c>: row-level security and the filter of EF Core), so it only reads and writes the deliveries of that tenant.
/// </summary>
/// <remarks>
/// <para>
/// Each run takes the application lock of e-mail of its tenant (<c>sp_getapplock</c>, owned by the session of the scope, without waiting): a second run of
/// the same tenant at the same time (the next minute, another worker) finds it taken and does nothing. Under the lock it reads at most
/// <see cref="EmailDeliveryOptions.MaxBatchesPerRun"/> batches of <see cref="EmailDeliveryOptions.BatchSize"/> due deliveries, oldest first (retries only in
/// the first, so a run attempts each delivery at most once), and for each one: reads the confirmed address of its recipient
/// (<see cref="IAccountEmailAddresses"/>), writes the e-mail (<see cref="EmailComposer"/>), claims the attempt (<c>Attempts + 1</c> and no error, only if
/// the row is still as it was read), sends it, and records what <see cref="EmailRetryPolicy"/> decides, again only if the row is still the claimed one.
/// </para>
/// <para>
/// <c>SUPUESTO</c> (the guarantee, honestly): an e-mail is sent at most once per attempt claimed, and an attempt is claimed once. A run that stops between
/// the claim and the record (the worker stopped, the connection broke) leaves the attempt claimed without an outcome; the next run of the tenant, holding
/// the lock, finds it and records it as failed with <see cref="EmailFailure.OutcomeUnknown"/>, never sends it again. So a person may miss the e-mail of a
/// notice (it is still in-app), and never gets it twice from this job. It is not a promise of ACS (<c>PA-021-21</c>).
/// </para>
/// <para>
/// <c>SUPUESTO</c>: a recipient without a confirmed address when the e-mail is due has the delivery skipped with <see cref="SkipReason.NoEmailAddress"/>,
/// as <see cref="ChannelFallback.Plan"/> would have when the notification was created: the address is read only when it is sent (it is never stored in
/// <c>notif</c>).
/// </para>
/// </remarks>
/// <param name="context">The context of <c>notif</c>, in the tenant of the job.</param>
/// <param name="addresses">The addresses of the accounts.</param>
/// <param name="sender">The sender of e-mail.</param>
/// <param name="clock">The clock.</param>
/// <param name="options">The e-mail of this environment.</param>
/// <param name="logger">The logger.</param>
internal sealed partial class EmailDeliveryJob(
    NotificationsDbContext context,
    IAccountEmailAddresses addresses,
    IEmailSender sender,
    IClock clock,
    IOptions<EmailDeliveryOptions> options,
    ILogger<EmailDeliveryJob> logger)
{
    private static readonly string Email = nameof(NotificationChannel.Email);
    private static readonly string Pending = nameof(DeliveryStatus.Pending);
    private static readonly string Skipped = nameof(DeliveryStatus.Skipped);
    private static readonly string NoEmailAddress = nameof(SkipReason.NoEmailAddress);
    private static readonly string OutcomeUnknown = nameof(EmailFailure.OutcomeUnknown);

    /// <summary>The name of the application lock of e-mail of a tenant.</summary>
    /// <param name="tenant">The tenant.</param>
    public static string LockResource(TenantId tenant) => $"notif.NotificationDelivery/{tenant.Value:N}/email";

    /// <summary>Sends the e-mails due in <paramref name="tenant"/>.</summary>
    /// <param name="tenant">The tenant (the scope of the job, 05 §9.2).</param>
    /// <param name="cancellationToken">
    /// Cancels the run: an e-mail in flight is recorded with an unknown outcome, one whose answer is already known is recorded with that answer, and the run
    /// stops (it throws <see cref="OperationCanceledException"/>) before the next delivery.
    /// </param>
    /// <returns>What the run did.</returns>
    /// <remarks>Not retried by Hangfire: the next run, a minute later, picks up what is left.</remarks>
    [AutomaticRetry(Attempts = 0, OnAttemptsExceeded = AttemptsExceededAction.Delete)]
    public async Task<EmailRun> RunAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            // Turned off after the run was enqueued: nothing is read or sent.
            return EmailRun.NotRun;
        }

        var database = context.Database;
        await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await TryLockAsync(tenant, cancellationToken).ConfigureAwait(false))
            {
                LogBusy(logger);
                return EmailRun.NotRun;
            }

            try
            {
                var run = await SendDueAsync(settings, cancellationToken).ConfigureAwait(false);
                LogRun(logger, run.Sent, run.Retried, run.Failed, run.Skipped, run.Abandoned);
                return run;
            }
            finally
            {
                await ReleaseAsync(tenant).ConfigureAwait(false);
            }
        }
        finally
        {
            await database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    private async Task<EmailRun> SendDueAsync(EmailDeliveryOptions settings, CancellationToken cancellationToken)
    {
        var abandoned = await AbandonUnrecordedAsync(cancellationToken).ConfigureAwait(false);
        var tally = new Dictionary<DeliveryStatus, int>();
        for (var batch = 0; batch < settings.MaxBatchesPerRun; batch++)
        {
            // Only the first batch reads retries: an attempt that failed in this run is not due again in it, however old its notification.
            var due = await ReadDueAsync(clock.GetCurrentInstant(), settings.BatchSize, withRetries: batch == 0, cancellationToken).ConfigureAwait(false);
            if (due.Count == 0)
            {
                break;
            }

            var found = await addresses.FindConfirmedAsync([.. due.Select(static email => email.Recipient)], cancellationToken).ConfigureAwait(false);
            foreach (var email in due)
            {
                if (await DeliverAsync(email, found, settings.WebOrigin!, cancellationToken).ConfigureAwait(false) is { } status)
                {
                    tally[status] = tally.GetValueOrDefault(status) + 1;
                }
            }

            if (due.Count < settings.BatchSize)
            {
                break;
            }
        }

        return new EmailRun(
            Ran: true,
            tally.GetValueOrDefault(DeliveryStatus.Sent),
            tally.GetValueOrDefault(DeliveryStatus.Pending),
            tally.GetValueOrDefault(DeliveryStatus.Failed),
            tally.GetValueOrDefault(DeliveryStatus.Skipped),
            abandoned);
    }

    /// <summary>
    /// The due deliveries, oldest first: by e-mail, pending, of a notification already delivered and not expired whose template this version knows, and
    /// either never attempted or, when <paramref name="withRetries"/>, retried (<see cref="EmailRetryPolicy.Retryable"/>) with its wait over
    /// (<see cref="EmailRetryPolicy.DueAfter"/>).
    /// </summary>
    /// <param name="now">The instant of the read.</param>
    /// <param name="batchSize">The most deliveries it takes.</param>
    /// <param name="withRetries">
    /// Whether it reads retries too. Only the first read of a run does: the waits count from the delivery of the notification, so the attempt that just failed
    /// in this run would still be due (a backlog whose waits are all over) and a later read of the same run would try it again at once. A run therefore makes
    /// at most one attempt per delivery and at most one batch of retries.
    /// </param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The due deliveries.</returns>
    /// <remarks>One retry level per attempt before the last: <see cref="EmailRetryPolicy.MaxAttempts"/> is 4, and a test checks the two agree.</remarks>
    internal async Task<IReadOnlyList<DueEmail>> ReadDueAsync(Instant now, int batchSize, bool withRetries, CancellationToken cancellationToken)
    {
        var nowUtc = now.ToDateTimeUtc();
        var firstDue = (now - EmailRetryPolicy.DueAfter(0)).ToDateTimeUtc();
        var secondDue = (now - EmailRetryPolicy.DueAfter(1)).ToDateTimeUtc();
        var thirdDue = (now - EmailRetryPolicy.DueAfter(2)).ToDateTimeUtc();
        var fourthDue = (now - EmailRetryPolicy.DueAfter(3)).ToDateTimeUtc();
        List<string> retryable = [.. EmailRetryPolicy.Retryable.Select(static failure => failure.ToString())];
        List<string> keys = [.. EmailComposer.KnownTitleKeys];
        return await (
                from delivery in context.Deliveries.AsNoTracking()
                join notification in context.Notifications.AsNoTracking()
                    on new { delivery.TenantId, Id = delivery.NotificationId } equals new { notification.TenantId, notification.Id }
                where delivery.Channel == Email && delivery.Status == Pending && notification.ExpiresAtUtc > nowUtc && keys.Contains(notification.TitleKey)
                    && ((delivery.Attempts == 0 && delivery.LastErrorCode == null && notification.DeliverAfterUtc <= firstDue)
                        || (withRetries && delivery.LastErrorCode != null && retryable.Contains(delivery.LastErrorCode)
                            && ((delivery.Attempts == 1 && notification.DeliverAfterUtc <= secondDue)
                                || (delivery.Attempts == 2 && notification.DeliverAfterUtc <= thirdDue)
                                || (delivery.Attempts == 3 && notification.DeliverAfterUtc <= fourthDue))))
                orderby notification.DeliverAfterUtc, delivery.NotificationId
                select new DueEmail(
                    delivery.NotificationId,
                    delivery.Attempts,
                    delivery.LastErrorCode,
                    notification.RecipientUserId,
                    notification.EventCode,
                    notification.TitleKey,
                    notification.DeliverAfterUtc))
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    // One delivery: skipped without an address; otherwise claimed, sent and recorded. Null when another run changed it first.
    private async Task<DeliveryStatus?> DeliverAsync(DueEmail due, IReadOnlyDictionary<UserId, string> found, Uri webOrigin, CancellationToken cancellationToken)
    {
        if (!found.TryGetValue(due.Recipient, out var address))
        {
            var skipped = await AsRead(due).ExecuteUpdateAsync(
                    setters => setters.SetProperty(static row => row.Status, Skipped).SetProperty(static row => row.LastErrorCode, NoEmailAddress),
                    cancellationToken)
                .ConfigureAwait(false);
            return skipped == 1 ? DeliveryStatus.Skipped : null;
        }

        var email = EmailComposer.Compose(due.TitleKey, due.NotificationId, webOrigin, new EmailRecipientAddress(address));
        var attempt = (short)(due.Attempts + 1);
        var claimed = await AsRead(due).ExecuteUpdateAsync(
                setters => setters.SetProperty(static row => row.Attempts, attempt).SetProperty(static row => row.LastErrorCode, (string?)null),
                cancellationToken)
            .ConfigureAwait(false);
        if (claimed != 1)
        {
            return null;
        }

        EmailReceipt receipt;
        try
        {
            receipt = await sender.SendAsync(email, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RecordAsync(due, attempt, new EmailAttemptDecision(DeliveryStatus.Failed, EmailFailure.OutcomeUnknown), providerMessageId: null, CancellationToken.None)
                .ConfigureAwait(false);
            throw;
        }
#pragma warning disable CA1031 // Whatever the sender throws, the provider may have taken the e-mail: its outcome is unknown, and the batch goes on.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogSenderThrew(logger, exception.GetType().Name);
            receipt = EmailReceipt.Unknown;
        }

        var decision = EmailRetryPolicy.After(receipt.Outcome, attempt);
        var accepted = Milliseconds(clock.GetCurrentInstant());

        // The answer of the provider is known, so it is recorded even when the run is cancelled meanwhile, as the branch above records its unknown outcome:
        // with the token of the run, an e-mail the provider accepted would stay claimed, and the next run would fail it as unknown, without its
        // ProviderMessageId or its latency (review of #423).
        var recorded = await RecordAsync(due, attempt, decision, receipt.ProviderMessageId, CancellationToken.None, accepted).ConfigureAwait(false);
        if (!recorded)
        {
            LogNotRecorded(logger);
        }
        else if (decision.Status == DeliveryStatus.Sent)
        {
            NotificationDeliveryMetrics.RecordEmail(due.EventCode, Instant.FromDateTimeUtc(DateTime.SpecifyKind(due.DeliverAfterUtc, DateTimeKind.Utc)), accepted);
        }

        // Then a cancelled run stops, as after the branch above: the rest waits for the next run.
        cancellationToken.ThrowIfCancellationRequested();
        return recorded ? decision.Status : null;
    }

    // The outcome of the attempt the run claimed, only while the row is that claim (pending, its attempt, no error).
    private async Task<bool> RecordAsync(
        DueEmail due, short attempt, EmailAttemptDecision decision, string? providerMessageId, CancellationToken cancellationToken, Instant? accepted = null)
    {
        var sent = decision.Status == DeliveryStatus.Sent;
        var status = decision.Status.ToString();
        var code = decision.Failure?.ToString();
        var messageId = sent ? providerMessageId : null;
        var sentAtUtc = sent ? accepted?.ToDateTimeUtc() : null;
        var recorded = await Key(due.NotificationId)
            .Where(row => row.Status == Pending && row.Attempts == attempt && row.LastErrorCode == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(static row => row.Status, status)
                    .SetProperty(static row => row.LastErrorCode, code)
                    .SetProperty(static row => row.ProviderMessageId, messageId)
                    .SetProperty(static row => row.SentAtUtc, sentAtUtc),
                cancellationToken)
            .ConfigureAwait(false);
        return recorded == 1;
    }

    // An attempt claimed by a run that never recorded it: only a run that held the lock of the tenant before this one could have claimed it, and that run is
    // gone. Its e-mail may have left, so it fails with an unknown outcome and is never sent again.
    private Task<int> AbandonUnrecordedAsync(CancellationToken cancellationToken) =>
        context.Deliveries
            .Where(static row => row.Channel == Email && row.Status == Pending && row.Attempts >= 1 && row.LastErrorCode == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(static row => row.Status, nameof(DeliveryStatus.Failed)).SetProperty(static row => row.LastErrorCode, OutcomeUnknown),
                cancellationToken);

    // The row as it was read: pending, with the same attempts and error. Anything else means another run (or the retention) changed it.
    private IQueryable<NotificationDelivery> AsRead(DueEmail due)
    {
        var attempts = due.Attempts;
        var code = due.LastErrorCode;
        return Key(due.NotificationId).Where(row => row.Status == Pending && row.Attempts == attempts && row.LastErrorCode == code);
    }

    private IQueryable<NotificationDelivery> Key(Guid notificationId) =>
        context.Deliveries.Where(row => row.NotificationId == notificationId && row.Channel == Email);

    private async Task<bool> TryLockAsync(TenantId tenant, CancellationToken cancellationToken)
    {
        var result = new SqlParameter("@lockResult", SqlDbType.Int) { Direction = ParameterDirection.Output };
        await context.Database.ExecuteSqlAsync(
            $"EXEC {result} = sp_getapplock @Resource = {LockResource(tenant)}, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0;",
            cancellationToken).ConfigureAwait(false);

        // 0 and 1 grant the lock; a negative value (taken, cancelled, deadlock victim, bad call) does not.
        return result.Value is int granted && granted >= 0;
    }

    private async Task ReleaseAsync(TenantId tenant)
    {
        try
        {
            await context.Database.ExecuteSqlAsync(
                $"EXEC sp_releaseapplock @Resource = {LockResource(tenant)}, @LockOwner = 'Session';", CancellationToken.None).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A broken connection already released the lock with its session; the run does not fail for it.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogNotReleased(logger, exception.GetType().Name);
        }
    }

    // 06 §1: datetime2(3).
    private static Instant Milliseconds(Instant instant) => Instant.FromUnixTimeMilliseconds(instant.ToUnixTimeMilliseconds());

    [LoggerMessage(EventId = 2103, Level = LogLevel.Information, Message = "Another run holds the e-mail of this tenant; this one does nothing.")]
    private static partial void LogBusy(ILogger logger);

    [LoggerMessage(EventId = 2104, Level = LogLevel.Information,
        Message = "E-mail of the notifications: {Sent} sent, {Retried} to retry, {Failed} failed, {Skipped} without an address, {Abandoned} with an unknown outcome.")]
    private static partial void LogRun(ILogger logger, int sent, int retried, int failed, int skipped, int abandoned);

    [LoggerMessage(EventId = 2105, Level = LogLevel.Warning, Message = "The sender of e-mail threw ({ExceptionType}); the outcome of the e-mail is unknown and it is not retried.")]
    private static partial void LogSenderThrew(ILogger logger, string exceptionType);

    [LoggerMessage(EventId = 2106, Level = LogLevel.Warning, Message = "The outcome of an e-mail could not be recorded: its delivery changed while it was sent.")]
    private static partial void LogNotRecorded(ILogger logger);

    [LoggerMessage(EventId = 2107, Level = LogLevel.Warning, Message = "The lock of the e-mail of a tenant could not be released ({ExceptionType}); its session releases it.")]
    private static partial void LogNotReleased(ILogger logger, string exceptionType);
}
