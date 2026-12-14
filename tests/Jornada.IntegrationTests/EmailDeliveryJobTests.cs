using System.Collections.Concurrent;
using System.Security.Cryptography;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Notifications.Domain.Delivery;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Email;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Templates;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The job that sends the e-mails of the notifications (BLK-F1-021 part 21f; 05 §10.2 step 5; D58), with e-mail on, over SQL Server and a sender of the test
/// (ACS is never called): it sends each due e-mail once to the confirmed address of its recipient, which it reads only then and never stores in
/// <c>notif</c>; it retries only what the provider did not take; it never sends twice; it reads bounded batches, oldest first; and it only sees its tenant.
/// </summary>
public sealed class EmailDeliveryJobTests(SqlServerFixture sql)
{
    private static readonly Instant Start = CorrectionNotificationsTests.Now;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-115")]
    [Trait("SEC", "SEC-047")]
    public async Task A_due_email_is_sent_once_to_the_confirmed_address_of_its_recipient_recorded_as_sent_measured_and_never_logged_or_stored()
    {
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        var sender = new RecordingSender();
        await using var worker = Worker(database, sender);
        using var latency = new MetricCollector<double>(JornadaTelemetry.Meter, NotificationDeliveryMetrics.LatencyName);
        var proposal = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.CorrectionProposed, lupita, """{"fecha_jornada":"2026-11-12"}""");
        Clock(worker).Now = Start + Duration.FromSeconds(1);
        var review = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, lupita, "{}");
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldAllBe(static row => row.Status == "Pending" && row.Attempts == 0 && row.LastErrorCode == null,
            "with e-mail on, the e-mail of N-07 (default) and of N-12 (fallback of the push, which stays off) are pending");

        Clock(worker).Now = Start + Duration.FromSeconds(3);
        var run = await RunAsync(worker, TestDatabase.TenantA);

        run.ShouldBe(new EmailRun(Ran: true, Sent: 2, Retried: 0, Failed: 0, Skipped: 0, Abandoned: 0));
        sender.Sent.Select(static email => email.To.Value).ShouldBe(["lupita.test@example.com", "lupita.test@example.com"]);
        sender.Sent.Select(static email => email.OperationId).ShouldBe([EmailOperationIds.Of(proposal), EmailOperationIds.Of(review)], "oldest first");
        sender.Sent[0].PlainText.ShouldContain($"https://app.example.mx/mi/notificaciones?nid={proposal:D}");
        sender.Sent[0].Subject.ShouldBe("Tienes una corrección por revisar");
        sender.Sent[0].PlainText.ShouldNotContain("noviembre", Case.Insensitive, "the date of the workday is in-app only (TST-075)");
        sender.Sent[0].PlainText.ShouldNotContain("2026-11-12");
        var sentAt = (Start + Duration.FromSeconds(3)).ToDateTimeUtc();
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            new DeliveryRow(proposal, "Sent", 1, EmailOperationIds.Of(proposal).ToString("D"), null, sentAt),
            new DeliveryRow(review, "Sent", 1, EmailOperationIds.Of(review).ToString("D"), null, sentAt),
        ], ignoreOrder: true);

        // Again, and once more after the waits of every retry: nothing is sent twice.
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, 0, 0, 0));
        Clock(worker).Now = Start + Duration.FromHours(1);
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, 0, 0, 0));
        sender.Sent.Count.ShouldBe(2);

        // The latency by channel and event (05 §10.2 step 6), from the delivery of the notification to its acceptance, once per e-mail sent: 3 s and 2 s.
        latency.GetMeasurementSnapshot().Select(static point => (point.Value, (string)point.Tags["channel"]!, (string)point.Tags["notification.event"]!))
            .ShouldBe([(3_000d, "email", "CorrectionProposed"), (2_000d, "email", "PunchReviewed")]);

        // Neither what the worker logged nor notif holds the address (08 PRV-029; invariant 9).
        var logged = Logged(worker);
        logged.ShouldContain("E-mail of the notifications: 2 sent", Case.Sensitive, "the run logs its counts");
        logged.ShouldNotContain("lupita", Case.Insensitive);
        logged.ShouldNotContain("example.com", Case.Insensitive);
        (await CountAsync(database, TestDatabase.TenantA, """
            SELECT (SELECT COUNT(*) FROM notif.Notification WHERE PayloadJson LIKE '%@%' OR DeepLink LIKE '%@%')
                + (SELECT COUNT(*) FROM notif.NotificationDelivery WHERE ProviderMessageId LIKE '%@%' OR LastErrorCode LIKE '%@%');
            """)).ShouldBe(0);
    }

    [Fact]
    public async Task A_provider_that_does_not_take_the_email_leaves_it_pending_with_its_code_until_its_wait_is_over_and_it_fails_after_the_last_attempt()
    {
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        var sender = new RecordingSender(static _ => new EmailReceipt(EmailOutcome.Throttled, ProviderMessageId: null));
        await using var worker = Worker(database, sender);
        var notification = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.MissingPunchDetected, lupita, """{"fecha_jornada":"2026-11-12","tipo_registro":"ClockOut"}""");

        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, Retried: 1, 0, 0, 0));
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().ShouldBe(new DeliveryRow(notification, "Pending", 1, null, "ProviderThrottled", null));

        // Not due again before its wait (1 minute after the delivery), then due once per wait: 1, 6 and 21 minutes.
        Clock(worker).Now = Start + Duration.FromSeconds(59);
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, 0, 0, 0));
        foreach (var (minutes, attempts) in new[] { (1, 2), (6, 3) })
        {
            Clock(worker).Now = Start + Duration.FromMinutes(minutes);
            (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, Retried: 1, 0, 0, 0), $"attempt {attempts}");
            (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Attempts.ShouldBe((short)attempts);
        }

        Clock(worker).Now = Start + Duration.FromMinutes(20);
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, 0, 0, 0));
        Clock(worker).Now = Start + Duration.FromMinutes(21);
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, Failed: 1, 0, 0));
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().ShouldBe(new DeliveryRow(notification, "Failed", 4, null, "ProviderThrottled", null));
        sender.Sent.Count.ShouldBe(EmailRetryPolicy.MaxAttempts);

        Clock(worker).Now = Start + Duration.FromDays(1);
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, 0, 0, 0));
        sender.Sent.Count.ShouldBe(EmailRetryPolicy.MaxAttempts, "a failed e-mail is never sent again");
    }

    [Fact]
    public async Task A_backlog_whose_waits_are_over_gets_at_most_one_attempt_per_delivery_and_one_batch_of_retries_per_run()
    {
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        var sender = new RecordingSender(static _ => new EmailReceipt(EmailOutcome.Throttled, ProviderMessageId: null));
        await using var worker = Worker(database, sender, batchSize: 2, maxBatchesPerRun: 4);
        var backlog = new List<Guid>();
        for (var second = 0; second < 3; second++)
        {
            Clock(worker).Now = Start + Duration.FromSeconds(second);
            backlog.Add(await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, lupita, "{}", occurrence: $"{second}"));
        }

        // An hour later every wait (1, 6 and 21 minutes) is over: the job stopped, or e-mail was turned on late.
        Clock(worker).Now = Start + Duration.FromHours(1);
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, Retried: 3, 0, 0, 0), "one attempt each, not four");
        sender.Sent.Select(static email => email.OperationId).ShouldBe(backlog.Select(EmailOperationIds.Of));
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldAllBe(static row => row.Status == "Pending" && row.Attempts == 1);

        // The next run retries one batch (the 2 oldest), once each; the third waits for a later run.
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, Retried: 2, 0, 0, 0));
        sender.Sent.Skip(3).Select(static email => email.OperationId).ShouldBe(backlog.Take(2).Select(EmailOperationIds.Of));
        (await DeliveriesAsync(database, TestDatabase.TenantA)).OrderBy(row => backlog.IndexOf(row.NotificationId)).Select(static row => row.Attempts)
            .ShouldBe([(short)2, (short)2, (short)1]);
    }

    [Fact]
    public async Task An_unknown_outcome_fails_at_once_and_an_attempt_claimed_by_a_run_that_stopped_is_failed_and_never_sent_again()
    {
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        var sender = new RecordingSender(static _ => throw new InvalidOperationException("The connection to lupita.test@example.com broke."));
        await using var worker = Worker(database, sender);
        var unknown = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, lupita, "{}");
        var stopped = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.AgreementPending, lupita, "{}");

        // A run that claimed the e-mail of the agreement (Attempts 1, no error) and stopped before it recorded what the provider said.
        await ExecuteAsync(database, TestDatabase.TenantA, "UPDATE notif.NotificationDelivery SET Attempts = 1 WHERE NotificationId = @id AND Channel = 'Email';", stopped);

        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, Failed: 1, 0, Abandoned: 1));
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            new DeliveryRow(unknown, "Failed", 1, null, "OutcomeUnknown", null),
            new DeliveryRow(stopped, "Failed", 1, null, "OutcomeUnknown", null),
        ], ignoreOrder: true);
        sender.Sent.Select(static email => email.OperationId).ShouldBe([EmailOperationIds.Of(unknown)], "the claimed one is never sent again");
        Logged(worker).ShouldContain("The sender of e-mail threw (InvalidOperationException); the outcome of the e-mail is unknown and it is not retried.");
        Logged(worker).ShouldNotContain("example.com", Case.Insensitive, "the message of the exception, which names the address, is not logged");

        Clock(worker).Now = Start + Duration.FromDays(1);
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, 0, 0, 0));
        sender.Sent.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("TST", "TST-115")]
    public async Task A_run_cancelled_once_the_provider_accepted_the_email_records_it_as_sent_with_its_id_and_latency_and_stops_before_the_next()
    {
        // Review of #423: Hangfire stops the worker (it cancels the token of the run) right after ACS answered 202. What the provider said is known, so it is
        // recorded, not left claimed for the next run to fail as unknown without its ProviderMessageId (D42) and its latency (RNF-021).
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        using var stopping = new CancellationTokenSource();
        var sender = new RecordingSender(email =>
        {
            stopping.Cancel();
            return new EmailReceipt(EmailOutcome.Accepted, $"acs-{email.OperationId:N}");
        });
        await using var worker = Worker(database, sender);
        using var latency = new MetricCollector<double>(JornadaTelemetry.Meter, NotificationDeliveryMetrics.LatencyName);
        var accepted = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, lupita, "{}");
        Clock(worker).Now = Start + Duration.FromSeconds(1);
        var next = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.AgreementPending, lupita, "{}");
        Clock(worker).Now = Start + Duration.FromSeconds(4);

        // The run still stops, as a cancellation in flight does: after it recorded the answer, before the next e-mail.
        await Should.ThrowAsync<OperationCanceledException>(() => RunAsync(worker, TestDatabase.TenantA, stopping.Token));

        var sentAt = (Start + Duration.FromSeconds(4)).ToDateTimeUtc();
        var sent = new DeliveryRow(accepted, "Sent", 1, $"acs-{EmailOperationIds.Of(accepted):N}", null, sentAt);
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldBe([sent, new DeliveryRow(next, "Pending", 0, null, null, null)], ignoreOrder: true);
        sender.Sent.Select(static email => email.OperationId).ShouldBe([EmailOperationIds.Of(accepted)]);
        latency.GetMeasurementSnapshot().Select(static point => (point.Value, (string)point.Tags["channel"]!, (string)point.Tags["notification.event"]!))
            .ShouldBe([(4_000d, "email", "PunchReviewed")]);

        // The next run abandons nothing and never sends the accepted one again: it stays Sent, and the one left is sent now.
        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, Sent: 1, 0, 0, 0, Abandoned: 0));
        sender.Sent.Select(static email => email.OperationId).ShouldBe([EmailOperationIds.Of(accepted), EmailOperationIds.Of(next)]);
        (await DeliveriesAsync(database, TestDatabase.TenantA)).Single(row => row.NotificationId == accepted).ShouldBe(sent);
    }

    [Fact]
    public async Task A_recipient_without_a_confirmed_address_of_an_account_in_the_tenant_has_the_email_skipped_and_nothing_is_sent()
    {
        await using var database = await DatabaseAsync();
        var unconfirmed = await AddUserAsync(database, TestDatabase.TenantA, "sin.confirmar.test@example.com", confirmed: false);
        var disabled = await AddUserAsync(database, TestDatabase.TenantA, "baja.test@example.com", userStatus: "Disabled");
        var revoked = await AddUserAsync(database, TestDatabase.TenantA, "revocada.test@example.com", membership: "Revoked");
        var withoutEmail = await AddUserAsync(database, TestDatabase.TenantA, email: null);
        var ofAnotherTenant = await AddUserAsync(database, TestDatabase.TenantB, "otra.test@example.com");
        var locked = await AddUserAsync(database, TestDatabase.TenantA, "bloqueada.test@example.com", userStatus: "Locked");
        var sender = new RecordingSender();
        await using var worker = Worker(database, sender);
        var skipped = new List<Guid>();
        foreach (var user in new[] { unconfirmed, disabled, revoked, withoutEmail, ofAnotherTenant })
        {
            skipped.Add(await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, user, "{}"));
        }

        var sent = await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, locked, "{}");

        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, Sent: 1, 0, 0, Skipped: 5, 0));
        sender.Sent.ShouldHaveSingleItem().To.Value.ShouldBe("bloqueada.test@example.com", "a locked account (SEC-027) still gets its notices");
        var rows = await DeliveriesAsync(database, TestDatabase.TenantA);
        rows.Where(row => skipped.Contains(row.NotificationId)).ShouldAllBe(static row => row.Status == "Skipped" && row.LastErrorCode == "NoEmailAddress" && row.Attempts == 0);
        rows.Single(row => row.NotificationId == sent).Status.ShouldBe("Sent");
    }

    [Fact]
    public async Task With_email_off_the_emails_are_skipped_and_turning_it_on_later_sends_none_of_them()
    {
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        await using (var off = CorrectionNotificationsTests.Worker(database))
        {
            await WriteAsync(off, TestDatabase.TenantA, NotificationCatalog.CorrectionProposed, lupita, """{"fecha_jornada":"2026-11-12"}""");
            using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
            await using var scope = off.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<EmailDeliveryJob>().RunAsync(TestDatabase.TenantA, Token)).ShouldBe(EmailRun.NotRun, "e-mail off");
        }

        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            static row => row.Status.ShouldBe("Skipped"), static row => row.LastErrorCode.ShouldBe("ChannelDisabled"), static row => row.Attempts.ShouldBe((short)0));

        var sender = new RecordingSender();
        await using var on = Worker(database, sender);
        (await RunAsync(on, TestDatabase.TenantA)).ShouldBe(new EmailRun(true, 0, 0, 0, 0, 0));
        sender.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_run_reads_bounded_batches_oldest_first_and_only_the_emails_of_its_tenant()
    {
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        var pedro = await AddUserAsync(database, TestDatabase.TenantB, "pedro.test@example.com");
        var sender = new RecordingSender();
        await using var worker = Worker(database, sender, batchSize: 2, maxBatchesPerRun: 2);
        var ofA = new List<Guid>();
        for (var second = 0; second < 7; second++)
        {
            Clock(worker).Now = Start + Duration.FromSeconds(second);
            ofA.Add(await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, lupita, "{}", occurrence: $"{second}"));
        }

        var ofB = await WriteAsync(worker, TestDatabase.TenantB, NotificationCatalog.PunchReviewed, pedro, "{}");
        Clock(worker).Now = Start + Duration.FromMinutes(1);

        (await RunAsync(worker, TestDatabase.TenantA)).Sent.ShouldBe(4, "2 batches of 2");
        sender.Sent.Select(static email => email.OperationId).ShouldBe(ofA.Take(4).Select(EmailOperationIds.Of));
        (await RunAsync(worker, TestDatabase.TenantA)).Sent.ShouldBe(3);
        sender.Sent.Select(static email => email.OperationId).ShouldBe(ofA.Select(EmailOperationIds.Of));
        sender.Sent.ShouldAllBe(static email => email.To.Value == "lupita.test@example.com");
        (await DeliveriesAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().ShouldBe(new DeliveryRow(ofB, "Pending", 0, null, null, null), "row-level security");

        (await RunAsync(worker, TestDatabase.TenantB)).Sent.ShouldBe(1);
        sender.Sent[^1].ShouldSatisfyAllConditions(
            email => email.OperationId.ShouldBe(EmailOperationIds.Of(ofB)), static email => email.To.Value.ShouldBe("pedro.test@example.com"));
    }

    [Fact]
    public async Task Two_runs_of_the_same_tenant_at_once_send_each_email_once_because_the_second_finds_the_tenant_taken()
    {
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sender = new RecordingSender(_ =>
        {
            inFlight.TrySetResult();
            release.Task.Wait(TimeSpan.FromSeconds(30));
            return new EmailReceipt(EmailOutcome.Accepted, "accepted");
        });
        await using var worker = Worker(database, sender);
        await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, lupita, "{}");
        await WriteAsync(worker, TestDatabase.TenantA, NotificationCatalog.AgreementPending, lupita, "{}");

        var first = Task.Run(() => RunAsync(worker, TestDatabase.TenantA), Token);
        await inFlight.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);
        var second = await RunAsync(worker, TestDatabase.TenantA);
        release.SetResult();

        second.ShouldBe(EmailRun.NotRun, "the lock of the e-mail of the tenant is taken");
        (await first).Sent.ShouldBe(2);
        sender.Sent.Count.ShouldBe(2);
        worker.GetFakeLogCollector().GetSnapshot().ShouldContain(static record => record.Message == "Another run holds the e-mail of this tenant; this one does nothing.");
    }

    [Fact]
    public async Task Under_the_role_of_the_worker_the_address_cannot_be_read_today_so_the_run_fails_before_it_claims_or_sends_anything()
    {
        // PA-021-23: jornada_worker_role has no SELECT on identity.User (db/security/050_identity.sql). Until the owner decides how the worker reads the
        // address, a run with e-mail on fails closed: nothing is claimed, sent or skipped, and the lock is released for the next run.
        await using var database = await DatabaseAsync();
        var lupita = await AddUserAsync(database, TestDatabase.TenantA, "lupita.test@example.com");
        var sender = new RecordingSender();
        await using var owner = Worker(database, sender);
        var notification = await WriteAsync(owner, TestDatabase.TenantA, NotificationCatalog.PunchReviewed, lupita, "{}");
        await using var worker = Worker(database, sender, connectionString: await LoginAsync(database, "jornada_worker_role"));

        var denied = await Should.ThrowAsync<Exception>(() => RunAsync(worker, TestDatabase.TenantA));

        var sqlError = Chain(denied).OfType<SqlException>().FirstOrDefault().ShouldNotBeNull(denied.ToString());
        sqlError.Number.ShouldBe(229, "permission denied, not another failure");
        sqlError.Message.ShouldContain("'User'");
        sender.Sent.ShouldBeEmpty();
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().ShouldBe(new DeliveryRow(notification, "Pending", 0, null, null, null));
        (await RunAsync(owner, TestDatabase.TenantA)).Sent.ShouldBe(1, "the lock of the tenant was released");
    }

    private Task<TestDatabase> DatabaseAsync() => TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withNotifications: true);

    /// <summary>The worker with e-mail on, the sender of the test instead of ACS, and its logs captured.</summary>
    private static ServiceProvider Worker(
        TestDatabase database, RecordingSender sender, int batchSize = 50, int maxBatchesPerRun = 4, string? connectionString = null) =>
        CorrectionNotificationsTests.Worker(database, connectionString, configure: services =>
        {
            services.AddLogging(static logging => logging.AddFakeLogging());
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Notifications:Email:Enabled"] = "true",
                ["Notifications:Email:Endpoint"] = "https://acs.example.com",
                ["Notifications:Email:SenderAddress"] = "no-responder@example.com",
                ["Notifications:Email:WebOrigin"] = "https://app.example.mx",
                ["Notifications:Email:BatchSize"] = $"{batchSize}",
                ["Notifications:Email:MaxBatchesPerRun"] = $"{maxBatchesPerRun}",
            }).Build());
            services.Replace(ServiceDescriptor.Singleton<IEmailSender>(sender));
        });

    /// <summary>Everything the worker logged: the messages and the values of their parameters.</summary>
    private static string Logged(ServiceProvider worker) =>
        string.Join(
            "\n",
            worker.GetFakeLogCollector().GetSnapshot().Select(static record =>
                record.Message + " " + string.Join(" ", record.StructuredState?.Select(static pair => pair.Value) ?? [])));

    private static FieldEncryptionTests.MutableClock Clock(ServiceProvider worker) => worker.GetRequiredService<FieldEncryptionTests.MutableClock>();

    private static async Task<EmailRun> RunAsync(ServiceProvider worker, TenantId tenant, CancellationToken? cancellationToken = null)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<EmailDeliveryJob>().RunAsync(tenant, cancellationToken ?? Token);
    }

    /// <summary>A notification of <paramref name="definition"/> for <paramref name="user"/>, written by the worker now, with its e-mail as the worker plans it.</summary>
    private static async Task<Guid> WriteAsync(
        ServiceProvider worker, TenantId tenant, NotificationEventDefinition definition, Guid user, string payloadJson,
        string occurrence = "")
    {
        var draft = NotificationDraft.Of(tenant, definition, UserId.From(user), Guid.CreateVersion7(), occurrence, payloadJson, "/mi");
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<INotificationWriter>().WriteAsync(draft, Clock(worker).Now, Token)).ShouldBeTrue();
        return draft.Id;
    }

    /// <summary>An account (the schema identity has no row-level security) with a membership in <paramref name="tenant"/>.</summary>
    private static async Task<Guid> AddUserAsync(
        TestDatabase database, TenantId tenant, string? email, bool confirmed = true, string userStatus = "Active", string membership = "Active")
    {
        var user = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync();
        await CorrectionNotificationsTests.ExecuteAsync(
            connection,
            """
            INSERT INTO [identity].[User] (Id, DisplayName, Email, NormalizedEmail, Status, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled,
                AccessFailedCount)
            VALUES (@user, N'Persona', NULLIF(@email, N''), UPPER(NULLIF(@email, N'')), @userStatus, @confirmed, 0, 0, 0, 0);
            INSERT INTO [identity].TenantMembership (UserId, TenantId, Status, ActivatedAtUtc)
            VALUES (@user, @tenant, @membership, '2026-01-05T16:00:00');
            """,
            ("@user", user), ("@tenant", tenant.Value), ("@email", email ?? string.Empty), ("@userStatus", userStatus), ("@confirmed", confirmed),
            ("@membership", membership));
        return user;
    }

    private static async Task<List<DeliveryRow>> DeliveriesAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT NotificationId, Status, Attempts, ProviderMessageId, LastErrorCode, SentAtUtc FROM notif.NotificationDelivery WHERE Channel = 'Email';
            """;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<DeliveryRow>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(new DeliveryRow(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetInt16(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)));
        }

        return rows;
    }

    private static async Task<int> CountAsync(TestDatabase database, TenantId tenant, string query)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string statement, Guid id)
    {
        await using var connection = await database.OpenAsync(tenant);
        await CorrectionNotificationsTests.ExecuteAsync(connection, statement, ("@id", id));
    }

    /// <summary>A login of the database in <paramref name="role"/> (as the roles of 05 §4.4 are granted in Azure SQL).</summary>
    private static async Task<string> LoginAsync(TestDatabase database, string role)
    {
        var login = "mail_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE {role} ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    private sealed record DeliveryRow(Guid NotificationId, string Status, short Attempts, string? ProviderMessageId, string? LastErrorCode, DateTime? SentAtUtc);

    /// <summary>The sender of the test: it records each e-mail and answers what the test says (accepted with the id of its operation, by default).</summary>
    private sealed class RecordingSender(Func<OutgoingEmail, EmailReceipt>? answer = null) : IEmailSender
    {
        private readonly ConcurrentQueue<OutgoingEmail> _sent = new();

        public IReadOnlyList<OutgoingEmail> Sent => [.. _sent];

        public Task<EmailReceipt> SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
        {
            _sent.Enqueue(email);
            return Task.FromResult(answer is null ? new EmailReceipt(EmailOutcome.Accepted, email.OperationId.ToString("D")) : answer(email));
        }
    }
}
