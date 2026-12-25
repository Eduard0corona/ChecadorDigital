using System.Globalization;
using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Notifications.Domain.Templating;
using Jornada.Modules.Notifications.Escalation;
using Jornada.Modules.Notifications.Events;
using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.CorrectionNotificationsTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The notice of an escalated missing punch on the web (BLK-F1-021 part 21g-1; RN-025 "Entrega del aviso", D59, D63; 06 ENT-MissingPunchEscalationNotice)
/// over SQL Server with row-level security and <c>READ_COMMITTED_SNAPSHOT</c> on, as production runs: the worker consumes <c>MissingPunchEscalatedV1</c>
/// in the transaction of its inbox, keeps one notice per tenant, occurrence and channel, revalidates the occurrence with Attendance and the recipients with
/// Organization when it delivers it, and creates the notifications of its recipients in the same transaction as its status. Organization and the account of
/// each person are plain SQL: the direct managers, the transfers and terminations as the API leaves them, and the roles of HR with their scopes.
/// </summary>
public sealed class MissingPunchEscalationNoticeTests(SqlServerFixture sql)
{
    /// <summary>Thursday 3 December 2026, 12:00 in Mexico City.</summary>
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 3, 18, 0);

    /// <summary>Thursday 12 November 2026: a workday before the transfer of Beto and before the terminations.</summary>
    private static readonly LocalDate Before = new(2026, 11, 12);

    /// <summary>Friday 20 November 2026: a workday after the transfer of Beto.</summary>
    private static readonly LocalDate After = new(2026, 11, 20);

    private static readonly Instant Detected = Instant.FromUtc(2026, 11, 13, 4, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_escalated_missing_punch_reaches_the_manager_of_its_date_once_in_app_whatever_category_its_event_carries()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);

        // Through the outbox, as Attendance publishes it: one with the category of its escalation, one whose category says HR (a hint, never a decision).
        var first = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut");
        var second = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before.PlusDays(1), "ClockIn");
        await PublishAsync(worker, TestDatabase.TenantA,
        [
            Event(first, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager),
            Event(second, world.Ana, Before.PlusDays(1), MissingPunchKind.ClockIn, MissingPunchRecipient.Hr),
        ]);
        await DispatchAsync(worker, database);

        var stored = Now.ToDateTimeUtc();
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            new(first.Occurrence, "Web", first.Row, world.Ana.Employee, new DateOnly(2026, 11, 12), "ClockOut", "Manager", "Delivered", 1, stored, stored, null),
            new(second.Occurrence, "Web", second.Row, world.Ana.Employee, new DateOnly(2026, 11, 13), "ClockIn", "Hr", "Delivered", 1, stored, stored, null),
        ],
        ignoreOrder: true);

        var expires = (Now + Duration.FromDays(90)).ToDateTimeUtc();
        var mario = UserId.From(world.Mario.User);
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBe(
        [
            new(NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.MissingPunchEscalated, first.Occurrence, mario, string.Empty), world.Mario.User,
                "MissingPunchEscalated", false, "MissingPunchEscalated.v1", """{"fecha_jornada":"2026-11-12","tipo_registro":"ClockOut"}""",
                $"/employees/{world.Ana.Employee:D}/workdays/2026-11-12", "MissingPunchOccurrence", first.Occurrence, stored, expires, stored, null),
            new(NotificationIds.Of(TestDatabase.TenantA, NotificationEventCode.MissingPunchEscalated, second.Occurrence, mario, string.Empty), world.Mario.User,
                "MissingPunchEscalated", false, "MissingPunchEscalated.v1", """{"fecha_jornada":"2026-11-13","tipo_registro":"ClockIn"}""",
                $"/employees/{world.Ana.Employee:D}/workdays/2026-11-13", "MissingPunchOccurrence", second.Occurrence, stored, expires, stored, null),
        ],
        ignoreOrder: true);

        // By web only: no delivery by push or e-mail is planned, so none is recorded, whatever the channels of the environment.
        (await DeliveriesAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_same_event_again_or_with_the_row_moved_adds_nothing_and_each_occurrence_and_reopening_is_its_own_notice()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        var first = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut");
        var escalated = Event(first, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager);
        await DeliverAsync(worker, TestDatabase.TenantA, escalated);

        // The same event in another message (the outbox publishes at least once), and the occurrence after the recalculation moved it to another row.
        worker.GetRequiredService<FieldEncryptionTests.MutableClock>().Now = Now + Duration.FromHours(1);
        await DeliverAsync(worker, TestDatabase.TenantA, escalated);
        await DeliverAsync(worker, TestDatabase.TenantA, escalated with { MissingPunchId = Guid.CreateVersion7() });
        var notice = (await NoticesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (notice.MissingPunchId, notice.Status, notice.Attempts, notice.DeliveredAtUtc).ShouldBe((first.Row, "Delivered", (short)1, (DateTime?)Now.ToDateTimeUtc()));
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().SubjectId.ShouldBe(first.Occurrence);
        Outcomes(worker).ShouldBe(["Delivered", "Unchanged", "Unchanged"]);

        // Two missing punches of the same type and day are two occurrences, so two notices; a reopening of the first is another occurrence, so a third.
        var twin = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut");
        await DeliverAsync(worker, TestDatabase.TenantA, Event(twin, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager));
        var reopened = await ReopenAsync(database, TestDatabase.TenantA, first.Row);
        await DeliverAsync(worker, TestDatabase.TenantA, Event(reopened, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager));

        (await NoticesAsync(database, TestDatabase.TenantA)).Select(static row => (row.OccurrenceId, row.Status)).ShouldBe(
            [(first.Occurrence, "Delivered"), (twin.Occurrence, "Delivered"), (reopened.Occurrence, "Delivered")], ignoreOrder: true);
        (await NotificationsAsync(database, TestDatabase.TenantA)).Select(static row => (row.SubjectId, row.RecipientUserId)).ShouldBe(
            [(first.Occurrence, world.Mario.User), (twin.Occurrence, world.Mario.User), (reopened.Occurrence, world.Mario.User)], ignoreOrder: true);
    }

    [Fact]
    public async Task An_occurrence_no_longer_open_when_its_notice_is_delivered_closes_it_as_resolved_without_a_notification()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);

        // Resolved by a punch after it escalated, and an occurrence Attendance no longer has (its row was deleted by a recalculation).
        var resolved = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut", status: "ResolvedByPunch");
        var gone = (Row: Guid.CreateVersion7(), Occurrence: Guid.CreateVersion7());
        await DeliverAsync(worker, TestDatabase.TenantA, Event(resolved, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager));
        await DeliverAsync(worker, TestDatabase.TenantA, Event(gone, world.Ana, Before, MissingPunchKind.ClockIn, MissingPunchRecipient.Manager));

        DateTime? stored = Now.ToDateTimeUtc();
        (await NoticesAsync(database, TestDatabase.TenantA))
            .Select(static row => (row.OccurrenceId, row.Status, row.Attempts, row.LastAttemptAtUtc, row.DeliveredAtUtc, row.ClosedReason))
            .ShouldBe(
                [(resolved.Occurrence, "Closed", (short)1, stored, (DateTime?)null, "Resolved"), (gone.Occurrence, "Closed", (short)1, stored, (DateTime?)null, "Resolved")],
                ignoreOrder: true);
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // Closed is final: the event again changes nothing, not even the count of attempts.
        await DeliverAsync(worker, TestDatabase.TenantA, Event(resolved, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager));
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldAllBe(static row => row.Attempts == 1);
        Outcomes(worker).ShouldBe(["Closed", "Closed", "Unchanged"]);
    }

    [Fact]
    public async Task After_a_transfer_or_a_termination_HR_with_scope_over_the_date_gets_it_and_never_a_former_manager_a_former_worker_or_an_admin_without_HR()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        Guid[] hrOfNorte = [world.Hugo.User, world.Elena.User, world.Eva.User];

        // Beto moved from Norte (Mario) to Sur (Nora) on 16 November. A day before it: Nora sees from the transfer (D63) and Mario is no longer his manager,
        // so HR whose scope covers him today and that day: the tenant and the employer, not Norte (not his unit today) nor Sur (not his unit that day).
        // The event says Manager: a hint, never a decision.
        var transferred = await EscalatedAsync(database, TestDatabase.TenantA, world.Beto, Before, "ClockOut");
        await DeliverAsync(worker, TestDatabase.TenantA, Event(transferred, world.Beto, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager));
        (await RecipientsAsync(database, transferred.Occurrence)).ShouldBe([world.Elena.User, world.Eva.User], ignoreOrder: true);

        // A day after it: Nora, his manager now and that day.
        var afterTransfer = await EscalatedAsync(database, TestDatabase.TenantA, world.Beto, After, "ClockIn");
        await DeliverAsync(worker, TestDatabase.TenantA, Event(afterTransfer, world.Beto, After, MissingPunchKind.ClockIn, MissingPunchRecipient.Manager));
        (await RecipientsAsync(database, afterTransfer.Occurrence)).ShouldBe([world.Nora.User]);

        // Ciro left on 20 November (his account is still active): his assignments ended, so HR of his last unit, of the tenant and of the employer.
        var terminated = await EscalatedAsync(database, TestDatabase.TenantA, world.Ciro, Before, "ClockOut");
        await DeliverAsync(worker, TestDatabase.TenantA, Event(terminated, world.Ciro, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Hr));
        (await RecipientsAsync(database, terminated.Occurrence)).ShouldBe(hrOfNorte, ignoreOrder: true);

        // Dina's manager, Mateo, left on 20 November with an account still active: a former worker is nobody's manager, so HR.
        var orphan = await EscalatedAsync(database, TestDatabase.TenantA, world.Dina, Before, "BreakEnd");
        await DeliverAsync(worker, TestDatabase.TenantA, Event(orphan, world.Dina, Before, MissingPunchKind.BreakEnd, MissingPunchRecipient.Manager));
        (await RecipientsAsync(database, orphan.Occurrence)).ShouldBe(hrOfNorte, ignoreOrder: true);

        // Never the former manager, the new one for a day before the transfer, a former worker, the worker themselves, HR without scope, nor the
        // administrator of the tenant without a role of HR.
        var everyone = (await NotificationsAsync(database, TestDatabase.TenantA)).Select(static row => row.RecipientUserId).ToHashSet();
        foreach (var (person, why) in new[]
        {
            (world.Mario, "former manager"), (world.Mateo, "former worker and former manager"), (world.Ciro, "former worker"), (world.Beto, "the worker"),
            (world.Dina, "the worker"), (world.Sara, "HR of Sur, not his unit on that day"), (world.Adan, "administrator without a role of HR"),
        })
        {
            everyone.ShouldNotContain(person.User, why);
        }

        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldAllBe(static row => row.Status == "Delivered" && row.Attempts == 1);
    }

    [Fact]
    public async Task Without_an_authorized_recipient_the_notice_waits_unroutable_and_the_alert_carries_only_the_tenant_a_count_and_a_reference()
    {
        await using var database = await DatabaseAsync();
        var zoe = await TenantBWorldAsync(database);
        using var alerts = new MetricCollector<long>(JornadaTelemetry.Meter, EscalationNoticeAlerts.UnroutableName);
        await using var worker = Worker(database);

        var escalated = await EscalatedAsync(database, TestDatabase.TenantB, zoe, Before, "ClockOut");
        await DeliverAsync(worker, TestDatabase.TenantB, Event(escalated, zoe, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Hr));

        var notice = (await NoticesAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (notice.Status, notice.Attempts, notice.LastAttemptAtUtc, notice.DeliveredAtUtc, notice.ClosedReason)
            .ShouldBe(("Unroutable", (short)1, (DateTime?)Now.ToDateTimeUtc(), (DateTime?)null, (string?)null));
        (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();

        // The alert: the tenant, a count and the opaque reference, and nothing that names the worker, the occurrence, the row or the day.
        var tenantB = TestDatabase.TenantB.Value.ToString("D", CultureInfo.InvariantCulture);
        var reference = EscalationNoticeReference.Of(TestDatabase.TenantB, escalated.Occurrence, EscalationNoticeChannel.Web);
        var records = worker.GetFakeLogCollector().GetSnapshot();
        var alert = records.Where(static record => record.Id.Id == EscalationNoticeAlerts.UnroutableEventId).ShouldHaveSingleItem();
        alert.Level.ShouldBe(LogLevel.Warning);
        alert.Message.ShouldBe($"Notices of an escalated missing punch without an authorized recipient in tenant {tenantB}: 1; reference {reference}.");
        var measurement = alerts.GetMeasurementSnapshot().Where(measurement => Equals(measurement.Tags["tenant.id"], tenantB)).ShouldHaveSingleItem();
        measurement.Value.ShouldBe(1);
        measurement.Tags["notification.event"].ShouldBe("MissingPunchEscalated");

        var everything = string.Join('\n', records.Select(static record =>
            record.Message + " " + string.Join(' ', record.StructuredState?.Select(static pair => pair.Value) ?? [])));
        foreach (var personal in new[] { zoe.Employee, zoe.User, escalated.Occurrence, escalated.Row }.SelectMany(Written).Append("2026-11-12").Append("ClockOut"))
        {
            everything.ShouldNotContain(personal, Case.Insensitive, "no log of the delivery names the worker, the occurrence, the row or the day");
        }

        // An HR of the tenant later: the next attempt (the event again, or the reconciliation of part 21g-2) delivers it once, without a second alert.
        var uma = await AddTenantHrAsync(database, TestDatabase.TenantB);
        await DeliverAsync(worker, TestDatabase.TenantB, Event(escalated, zoe, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Hr));
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().ShouldBe(
            notice with { Status = "Delivered", Attempts = 2, DeliveredAtUtc = Now.ToDateTimeUtc() });
        (await RecipientsAsync(database, escalated.Occurrence, TestDatabase.TenantB)).ShouldBe([uma.User]);
        worker.GetFakeLogCollector().GetSnapshot().Count(static record => record.Id.Id == EscalationNoticeAlerts.UnroutableEventId).ShouldBe(1);
    }

    [Fact]
    public async Task Two_deliveries_that_create_the_notice_at_once_leave_one_notice_and_one_set_of_notifications()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        RacingAttendanceQueries.Race race = null!;
        await using var worker = Worker(database, services => race = RacingAttendanceQueries.Register(services));
        var transport = worker.GetRequiredService<IIntegrationEventTransport>();
        var escalated = Event(await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut"), world.Ana, Before, MissingPunchKind.ClockOut,
            MissingPunchRecipient.Manager);
        var message = Envelope(TestDatabase.TenantA, escalated);

        // The consumer has created its notice (uncommitted) and revalidated the occurrence when a second delivery starts in its own unit of work, as the
        // reconciliation of part 21g-2 will (outside the inbox, whose lock on the range of keys would make it wait before it reaches the notice): under row
        // versions it does not see the notice, inserts it, and waits on the key until the consumer commits; then it fails on the key and reads what the
        // consumer left.
        Task<EscalationDeliveryOutcome>? second = null;
        race.Arm(async () =>
        {
            second = Task.Run(() => InUnitOfWorkAsync(worker, TestDatabase.TenantA, escalated), Token);
            await WaitUntilBlockedAsync(database, second);
        });
        await transport.DeliverAsync(message, Token);
        (await second.ShouldNotBeNull()).ShouldBe(EscalationDeliveryOutcome.Unchanged, "it lost the key and found the notice delivered");

        var notice = (await NoticesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (notice.Status, notice.Attempts).ShouldBe(("Delivered", (short)1));
        (await RecipientsAsync(database, notice.OccurrenceId)).ShouldBe([world.Mario.User]);
        Outcomes(worker).ShouldBe(["Delivered", "Unchanged"]);
        (await InboxAsync(database, message.MessageId)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_delivery_that_another_one_overtook_writes_nothing_because_of_the_version_of_the_notice()
    {
        await using var database = await DatabaseAsync();
        var zoe = await TenantBWorldAsync(database);
        RacingAttendanceQueries.Race race = null!;
        await using var worker = Worker(database, services => race = RacingAttendanceQueries.Register(services));
        var transport = worker.GetRequiredService<IIntegrationEventTransport>();
        var escalated = Event(await EscalatedAsync(database, TestDatabase.TenantB, zoe, Before, "ClockOut"), zoe, Before, MissingPunchKind.ClockOut,
            MissingPunchRecipient.Hr);
        await transport.DeliverAsync(Envelope(TestDatabase.TenantB, escalated), Token);
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().Status.ShouldBe("Unroutable");
        var uma = await AddTenantHrAsync(database, TestDatabase.TenantB);

        // Both read the notice unroutable; the second one (in its own unit of work, as the reconciliation of part 21g-2 will) delivers it and commits while
        // the consumer revalidates the occurrence. The consumer finds the same recipient, and its change of the notice fails the check of its version: it
        // writes no notification and leaves the notice as it is.
        var second = EscalationDeliveryOutcome.Unchanged;
        race.Arm(async () => second = await InUnitOfWorkAsync(worker, TestDatabase.TenantB, escalated));
        await transport.DeliverAsync(Envelope(TestDatabase.TenantB, escalated), Token);
        second.ShouldBe(EscalationDeliveryOutcome.Delivered);

        var notice = (await NoticesAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (notice.Status, notice.Attempts).ShouldBe(("Delivered", (short)2), "the unroutable attempt and the one delivery, never a third");
        (await RecipientsAsync(database, notice.OccurrenceId, TestDatabase.TenantB)).ShouldBe([uma.User]);
        Outcomes(worker).ShouldBe(["Unroutable", "Delivered", "Unchanged"]);
    }

    [Fact]
    public async Task A_failure_while_the_notifications_are_written_rolls_the_notice_back_with_them_and_the_retry_delivers_it()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var failure = new WriterFailure { Armed = true };
        await using var worker = Worker(database, services =>
        {
            services.AddSingleton(failure);
            services.Replace(ServiceDescriptor.Scoped<INotificationWriter>(provider =>
                new FailingWriter(ActivatorUtilities.CreateInstance<NotificationWriter>(provider), provider.GetRequiredService<WriterFailure>())));
        });
        var escalated = Event(await EscalatedAsync(database, TestDatabase.TenantA, world.Beto, Before, "ClockOut"), world.Beto, Before, MissingPunchKind.ClockOut,
            MissingPunchRecipient.Hr);
        var message = Envelope(TestDatabase.TenantA, escalated);

        // The notifications were written and then the transaction failed: neither they nor the notice, nor the record of the inbox, remain.
        await Should.ThrowAsync<InvalidOperationException>(() => worker.GetRequiredService<IIntegrationEventTransport>().DeliverAsync(message, Token));
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await InboxAsync(database, message.MessageId)).ShouldBeEmpty();

        // The retry of the same message delivers it.
        failure.Armed = false;
        await worker.GetRequiredService<IIntegrationEventTransport>().DeliverAsync(message, Token);
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("Delivered");
        (await RecipientsAsync(database, escalated.OccurrenceId)).ShouldBe([world.Elena.User, world.Eva.User], ignoreOrder: true);
    }

    [Fact]
    public async Task The_notices_of_a_tenant_are_invisible_to_another_one_and_its_events_never_reach_them()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        var occurrence = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut");
        var escalated = Event(occurrence, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager);
        await DeliverAsync(worker, TestDatabase.TenantA, escalated);

        // Row-level security and the filter of EF: tenant B sees no notice of A, and a session without a tenant sees none at all.
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await CountAsync(worker, TestDatabase.TenantA)).ShouldBe(1);
        (await CountAsync(worker, TestDatabase.TenantB)).ShouldBe(0);
        await using (var connection = await database.OpenAsync())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM notif.MissingPunchEscalationNotice;";
            ((int)(await command.ExecuteScalarAsync(Token))!).ShouldBe(0, "without SESSION_CONTEXT no row is visible");
        }

        // The same event sent in tenant B: Attendance of B has no such occurrence, so B closes a notice of its own and nobody is notified in either.
        await DeliverAsync(worker, TestDatabase.TenantB, escalated);
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().Status.ShouldBe("Closed");
        (await NotificationsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Attempts.ShouldBe((short)1);
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().RecipientUserId.ShouldBe(world.Mario.User);
    }

    [Fact]
    public async Task When_the_notifications_go_at_their_term_the_notice_stays_so_the_event_again_gives_no_second_notice_and_the_handler_deletes_nothing_without_its_boundary()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        var occurrence = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut");
        var escalated = Event(occurrence, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager);
        await DeliverAsync(worker, TestDatabase.TenantA, escalated);

        // The handler of notif.Notification as the pipeline of Compliance calls it, 91 days later: since BLK-F1-033 part 33g-1f-2b (open question 120) it
        // goes to the signed boundary first. This database does not deploy it, so the call ends in 2812 (no such procedure) before any read or deletion
        // and the notification stays; the refusal of the boundary itself (52002 until BLK-F2-001) is NotificationRetentionTests.PA_120_….
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = worker.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Single(static handler => handler.Store.Name == "notif.Notification");
            var retention = new RetentionContext(
                TestDatabase.TenantA, Guid.CreateVersion7(), RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Now + Duration.FromDays(91)), false, new NoHolds());
            var failure = await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(
                async _ => await handler.ExpireAsync(retention, Token),
                Token));
            failure.Number.ShouldBe(2812, "the handler calls retention.usp_SuppressNotifications first, which this database does not deploy");
        }

        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem("nothing is deleted by the handler");

        // What the deletion at the term will leave, written as the owner of the database (not a path of the product): the notification and its deliveries go,
        // the notice stays, and the same event again gives no reminder and no second notice of the same occurrence.
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM notif.NotificationDelivery; DELETE FROM notif.Notification;";
            await command.ExecuteNonQueryAsync(Token);
        }

        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Status.ShouldBe("Delivered");

        await DeliverAsync(worker, TestDatabase.TenantA, escalated);
        (await NotificationsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty("no reminder and no second notice of the same occurrence");
    }

    [Fact]
    public async Task The_ARCO_handler_of_the_notice_delivers_it_to_its_worker_and_no_operation_of_ARCO_or_of_the_term_moves_it_so_the_event_again_gives_no_second_notice()
    {
        // BLK-F1-033 part 33i-1d-2a: the handler of notif.MissingPunchEscalationNotice as the pipeline of Compliance calls it, in the unit of work of its scope.
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        var occurrence = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut");
        var escalated = Event(occurrence, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager);
        await DeliverAsync(worker, TestDatabase.TenantA, escalated);
        var notices = await NoticesAsync(database, TestDatabase.TenantA);
        notices.ShouldHaveSingleItem().Status.ShouldBe("Delivered");
        (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User]);

        var ana = PersonalDataSubject.Of(EmployeeId.From(world.Ana.Employee));
        var mario = PersonalDataSubject.Of(EmployeeId.From(world.Mario.Employee));
        var records = new Records();
        var access = await NoticeHandlerAsync(worker, handler => handler.DeliverAsync(Personal(ana), records, Token));
        access.Outcomes.ShouldHaveSingleItem().ItemCount.ShouldBe(1);
        records.Written.ShouldHaveSingleItem().Id.ShouldBe($"{occurrence.Occurrence:D}/Web", "the worker of the missing punch gets the notice");
        (await NoticeHandlerAsync(worker, handler => handler.AccessAsync(Personal(mario), Token))).Outcomes.ShouldBeEmpty("the manager received it; it is not his");

        foreach (var subject in new[] { ana, mario })
        {
            (await NoticeHandlerAsync(worker, handler => handler.SuppressAsync(Personal(subject), Token))).NotApplicableGround.ShouldBe(PersonalDataGround.LegalObligation);
            (await NoticeHandlerAsync(worker, handler => handler.BlockAsync(Personal(subject), Token))).Outcomes.ShouldBeEmpty();
            foreach (var selection in new RetentionSelection[] { new RetentionSelection.OfSubjects(subject), new RetentionSelection.RecordedBefore(Now + Duration.FromDays(3650)) })
            {
                (await NoticeHandlerAsync(worker, handler => handler.ExpireAsync(Term(RetentionMeasure.Dissociate, selection), Token))).Outcomes.ShouldBeEmpty();
                foreach (var measure in new[] { RetentionMeasure.Block, RetentionMeasure.Delete })
                {
                    await Should.ThrowAsync<InvalidOperationException>(() => NoticeHandlerAsync(worker, handler => handler.ExpireAsync(Term(measure, selection), Token)));
                }
            }
        }

        // The notice is where it was: the reconciliation and the event again find it, so the occurrence is never notified twice.
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldBe(notices);
        await DeliverAsync(worker, TestDatabase.TenantA, escalated);
        (await InUnitOfWorkAsync(worker, TestDatabase.TenantA, escalated)).ShouldBe(EscalationDeliveryOutcome.Unchanged, "as the reconciliation retries it: final already");
        (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User], "no reminder and no second notice of the same occurrence");
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldBe(notices);
    }

    [Fact]
    public async Task A_delivery_runs_only_in_the_scope_of_a_tenant_and_inside_the_transaction_of_a_unit_of_work()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        var occurrence = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Before, "ClockOut");
        var escalated = EscalatedMissingPunch.Of(Event(occurrence, world.Ana, Before, MissingPunchKind.ClockOut, MissingPunchRecipient.Manager));

        await using (var scope = worker.CreateAsyncScope())
        {
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IEscalationNoticeDelivery>().DeliverAsync(escalated, Token));
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = worker.CreateAsyncScope();
            await Should.ThrowAsync<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IEscalationNoticeDelivery>().DeliverAsync(escalated, Token));
        }

        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();

        // As the reconciliation of part 21g-2 will call it: in its own unit of work, in the tenant of the occurrence.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = worker.CreateAsyncScope();
            var delivery = scope.ServiceProvider.GetRequiredService<IEscalationNoticeDelivery>();
            var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
                async token => Result.Success(await delivery.DeliverAsync(escalated, token)),
                Token);
            result.Value.ShouldBe(EscalationDeliveryOutcome.Delivered);
        }

        (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User]);
    }

    private Task<TestDatabase> DatabaseAsync() => TestDatabase.CreateAsync(
        sql, withRoles: true, withIdentity: true, withNotifications: true, withOutbox: true, withAttendance: true, readCommittedSnapshot: true);

    /// <summary>
    /// The worker of <see cref="CorrectionNotificationsTests.Worker"/> (which composes Attendance, the port the delivery revalidates the occurrence with),
    /// its logs collected, and the clock at <see cref="Now"/>.
    /// </summary>
    private static ServiceProvider Worker(TestDatabase database, Action<IServiceCollection>? configure = null)
    {
        var worker = CorrectionNotificationsTests.Worker(database, configure: services =>
        {
            services.AddLogging(static logging => logging.AddFakeLogging());
            configure?.Invoke(services);
        });
        worker.GetRequiredService<FieldEncryptionTests.MutableClock>().Now = Now;
        return worker;
    }

    private static Task DeliverAsync(ServiceProvider worker, TenantId tenant, MissingPunchEscalatedV1 escalated) =>
        worker.GetRequiredService<IIntegrationEventTransport>().DeliverAsync(Envelope(tenant, escalated), Token);

    private static MissingPunchEscalatedV1 Event(
        (Guid Row, Guid Occurrence) occurrence, Person worker, LocalDate workday, MissingPunchKind kind, MissingPunchRecipient category) =>
        new(occurrence.Row, occurrence.Occurrence, EmployeeId.From(worker.Employee), workday, kind, Detected, category);

    // A call of the handler of the notice as the pipeline of Compliance makes it: in the tenant of A, in the transaction of the unit of work of its scope.
    private static async Task<PersonalDataResult> NoticeHandlerAsync(ServiceProvider worker, Func<IPersonalDataHandler, Task<PersonalDataResult>> call)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = worker.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Single(static handler => handler.Store.Name == "notif.MissingPunchEscalationNotice");
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<PersonalDataResult>(async _ => await call(handler), Token);
        return result.Value;
    }

    private static PersonalDataContext Personal(PersonalDataSubject subject) => new(TestDatabase.TenantA, Guid.CreateVersion7(), subject, false, new NoHolds());

    private static RetentionContext Term(RetentionMeasure measure, RetentionSelection selection) =>
        new(TestDatabase.TenantA, Guid.CreateVersion7(), measure, selection, false, new NoHolds());

    /// <summary>What each delivery did, in order (the event 2115, by its code only).</summary>
    /// <summary>A delivery in its own unit of work in the tenant, outside the inbox, as the reconciliation of part 21g-2 will call it.</summary>
    private static async Task<EscalationDeliveryOutcome> InUnitOfWorkAsync(ServiceProvider worker, TenantId tenant, MissingPunchEscalatedV1 escalated)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        var delivery = scope.ServiceProvider.GetRequiredService<IEscalationNoticeDelivery>();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            async token => Result.Success(await delivery.DeliverAsync(EscalatedMissingPunch.Of(escalated), token)),
            Token);
        return result.Value;
    }

    private static List<string> Outcomes(ServiceProvider worker) =>
        [.. worker.GetFakeLogCollector().GetSnapshot().Where(static record => record.Id.Id == 2115).Select(static record => record.GetStructuredStateValue("Outcome")!)];

    private static IEnumerable<string> Written(Guid value) =>
        [value.ToString("D", CultureInfo.InvariantCulture), value.ToString("N", CultureInfo.InvariantCulture), value.ToString("D", CultureInfo.InvariantCulture)[^12..]];

    private static async Task<int> CountAsync(ServiceProvider worker, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationsDbContext>().EscalationNotices.CountAsync(Token);
    }

    /// <summary>A missing punch of <paramref name="worker"/> that escalated, open unless <paramref name="status"/> says otherwise, in a new occurrence.</summary>
    private static async Task<(Guid Row, Guid Occurrence)> EscalatedAsync(
        TestDatabase database, TenantId tenant, Person worker, LocalDate workday, string kind, string status = "Open")
    {
        var seeded = (Row: Guid.CreateVersion7(), Occurrence: Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(tenant);
        await ExecuteAsync(
            connection,
            """
            INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status, EscalatedAtUtc, OccurrenceId)
            VALUES (@id, @tenant, @employee, @workday, @kind, @detected, @status, @escalated, @occurrence);
            """,
            ("@id", seeded.Row), ("@tenant", tenant.Value), ("@employee", worker.Employee), ("@workday", workday.ToDateOnly()), ("@kind", kind),
            ("@detected", Detected.ToDateTimeUtc()), ("@status", status), ("@escalated", (Detected + Duration.FromHours(48)).ToDateTimeUtc()),
            ("@occurrence", seeded.Occurrence));
        return seeded;
    }

    /// <summary>The row resolved and then opened again, as the recalculation does when its punch stops counting: a new occurrence that escalates again.</summary>
    private static async Task<(Guid Row, Guid Occurrence)> ReopenAsync(TestDatabase database, TenantId tenant, Guid row)
    {
        var occurrence = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await ExecuteAsync(
            connection,
            "UPDATE att.MissingPunch SET Status = 'Open', OccurrenceId = @occurrence, EscalatedAtUtc = @escalated WHERE Id = @row;",
            ("@occurrence", occurrence), ("@escalated", Now.ToDateTimeUtc()), ("@row", row));
        return (row, occurrence);
    }

    internal static async Task<List<NoticeRow>> NoticesAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT OccurrenceId, Channel, MissingPunchId, EmployeeId, WorkdayDate, MissingType, RecipientCategory, Status, Attempts, LastAttemptAtUtc,
                DeliveredAtUtc, ClosedReason
            FROM notif.MissingPunchEscalationNotice;
            """;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<NoticeRow>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(new(
                reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.GetGuid(3), DateOnly.FromDateTime(reader.GetDateTime(4)), reader.GetString(5),
                reader.GetString(6), reader.GetString(7), reader.GetInt16(8), reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                reader.IsDBNull(10) ? null : reader.GetDateTime(10), reader.IsDBNull(11) ? null : reader.GetString(11)));
        }

        return rows;
    }

    /// <summary>The users notified of <paramref name="occurrence"/> in <paramref name="tenant"/> (A unless given).</summary>
    internal static async Task<List<Guid>> RecipientsAsync(TestDatabase database, Guid occurrence, TenantId? tenant = null) =>
        [.. (await NotificationsAsync(database, tenant ?? TestDatabase.TenantA))
            .Where(row => row.SubjectId == occurrence && row.EventCode == "MissingPunchEscalated")
            .Select(static row => row.RecipientUserId)];

    /// <summary>Waits until a request of this database waits on a lock (as <c>LedgerTests</c>): the insert of the second delivery, in the gap of the race.</summary>
    internal static async Task WaitUntilBlockedAsync(TestDatabase database, Task racer)
    {
        await using var observer = await database.OpenAsync();
        await using var command = observer.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id <> 0 AND database_id = DB_ID();";
        for (var attempt = 0; attempt < 300; attempt++)
        {
            racer.IsCompleted.ShouldBeFalse("the second delivery ended before it reached the insert of the notice: it did not go through the race");
            if ((int)(await command.ExecuteScalarAsync(Token))! > 0)
            {
                return;
            }

            await Task.Delay(50, Token);
        }

        throw new TimeoutException("The second delivery never waited on the uncommitted notice of the first.");
    }

    /// <summary>
    /// Tenant A: the employer Alfa with the work sites Norte and Sur; the workers Ana (Mario her manager), Beto (Mario at Norte until his transfer to Sur
    /// on 16 November, Nora since), Ciro (Mario, until he left on 20 November) and Dina (Mateo, until Mateo left on 20 November); HR of Norte (Hugo), of
    /// Sur (Sara), of the tenant (Elena) and of Alfa (Eva); an administrator of the tenant without HR (Adán). Every account active, the former workers' too.
    /// </summary>
    internal static async Task<WorldA> TenantAWorldAsync(TestDatabase database)
    {
        var world = new WorldA();
        var tenant = TestDatabase.TenantA;
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        await using (var connection = await database.OpenAsync(tenant))
        {
            await ExecuteAsync(
                connection,
                """
                INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
                VALUES (@alfa, @tenant, N'Alfa', @rfc, 'Moral', 'Federal', N'{}', 'Active');
                INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
                VALUES (@norte, @tenant, @codeN, N'Norte', 'Office', N'{}', 'America/Mexico_City', 'Active'),
                       (@sur, @tenant, @codeS, N'Sur', 'Office', N'{}', 'America/Mexico_City', 'Active');
                """,
                ("@tenant", tenant.Value), ("@alfa", world.Alfa), ("@rfc", "ALF990101" + suffix[..3]), ("@norte", world.Norte), ("@sur", world.Sur),
                ("@codeN", "NTE-" + suffix[..8]), ("@codeS", "SUR-" + suffix[..8]));

            var number = 0;
            foreach (var person in world.Everyone)
            {
                var terminated = person == world.Ciro || person == world.Mateo;
                await ExecuteAsync(
                    connection,
                    """
                    INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                    VALUES (@employee, @tenant, N'Persona', N'Prueba', N'Persona', 1, 0, 'Active');
                    INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode,
                        IsTrustedPosition, PayPeriodFrequency)
                    VALUES (NEWID(), @tenant, @employee, @alfa, @number, '2026-01-01', '2026-01-01', @terminationDate, @terminationReason, 0, 'Weekly');
                    """,
                    ("@tenant", tenant.Value), ("@employee", person.Employee), ("@alfa", world.Alfa),
                    ("@number", string.Create(CultureInfo.InvariantCulture, $"A-{++number}")),
                    ("@terminationDate", terminated ? new DateOnly(2026, 11, 20) : DBNull.Value), ("@terminationReason", terminated ? "Resignation" : DBNull.Value));
            }

            // The adscriptions and the direct managers as the API leaves them: a transfer ends the old row the day it starts the new one; a termination ends
            // the open rows of whom leaves, as a worker and as a manager, the day after their last day.
            await ExecuteAsync(
                connection,
                """
                INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
                VALUES (NEWID(), @tenant, @ana, @norte, '2026-01-01', NULL),
                       (NEWID(), @tenant, @beto, @norte, '2026-01-01', '2026-11-16'), (NEWID(), @tenant, @beto, @sur, '2026-11-16', NULL),
                       (NEWID(), @tenant, @ciro, @norte, '2026-01-01', '2026-11-21'), (NEWID(), @tenant, @dina, @norte, '2026-01-01', NULL),
                       (NEWID(), @tenant, @mario, @norte, '2026-01-01', NULL), (NEWID(), @tenant, @nora, @sur, '2026-01-01', NULL),
                       (NEWID(), @tenant, @mateo, @norte, '2026-01-01', '2026-11-21'), (NEWID(), @tenant, @hugo, @norte, '2026-01-01', NULL),
                       (NEWID(), @tenant, @sara, @sur, '2026-01-01', NULL), (NEWID(), @tenant, @elena, @norte, '2026-01-01', NULL),
                       (NEWID(), @tenant, @eva, @norte, '2026-01-01', NULL), (NEWID(), @tenant, @adan, @norte, '2026-01-01', NULL);
                INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom, ValidTo)
                VALUES (NEWID(), @tenant, @ana, @mario, '2026-01-01', NULL),
                       (NEWID(), @tenant, @beto, @mario, '2026-01-01', '2026-11-16'), (NEWID(), @tenant, @beto, @nora, '2026-11-16', NULL),
                       (NEWID(), @tenant, @ciro, @mario, '2026-01-01', '2026-11-21'), (NEWID(), @tenant, @dina, @mateo, '2026-01-01', '2026-11-21');
                INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
                VALUES (NEWID(), @tenant, @hugoUser, 'HrGeneralist', 'WorkSite', @norte, '2026-01-01', NULL, @adanUser, SYSUTCDATETIME()),
                       (NEWID(), @tenant, @saraUser, 'HrGeneralist', 'WorkSite', @sur, '2026-01-01', NULL, @adanUser, SYSUTCDATETIME()),
                       (NEWID(), @tenant, @elenaUser, 'HrGeneralist', 'Tenant', NULL, '2026-01-01', NULL, @adanUser, SYSUTCDATETIME()),
                       (NEWID(), @tenant, @evaUser, 'HrGeneralist', 'Employer', @alfa, '2026-01-01', NULL, @adanUser, SYSUTCDATETIME()),
                       (NEWID(), @tenant, @adanUser, 'TenantAdmin', 'Tenant', NULL, '2026-01-01', NULL, @adanUser, SYSUTCDATETIME());
                """,
                ("@tenant", tenant.Value), ("@norte", world.Norte), ("@sur", world.Sur), ("@alfa", world.Alfa), ("@ana", world.Ana.Employee),
                ("@beto", world.Beto.Employee), ("@ciro", world.Ciro.Employee), ("@dina", world.Dina.Employee), ("@mario", world.Mario.Employee),
                ("@nora", world.Nora.Employee), ("@mateo", world.Mateo.Employee), ("@hugo", world.Hugo.Employee), ("@sara", world.Sara.Employee),
                ("@elena", world.Elena.Employee), ("@eva", world.Eva.Employee), ("@adan", world.Adan.Employee), ("@hugoUser", world.Hugo.User),
                ("@saraUser", world.Sara.User), ("@elenaUser", world.Elena.User), ("@evaUser", world.Eva.User), ("@adanUser", world.Adan.User));
        }

        // The accounts (the schema identity has no row-level security).
        await using (var connection = await database.OpenAsync())
        {
            foreach (var person in world.Everyone)
            {
                await AddAccountAsync(connection, tenant, person.User, person.Employee, "Active");
            }
        }

        return world;
    }

    /// <summary>Tenant B: Zoe, a worker with an active account and neither a manager nor anyone of HR.</summary>
    internal static async Task<Person> TenantBWorldAsync(TestDatabase database)
    {
        var zoe = Person.New();
        var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
        await using (var connection = await database.OpenAsync(TestDatabase.TenantB))
        {
            await ExecuteAsync(
                connection,
                """
                INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
                VALUES (@employer, @tenant, N'Gama', @rfc, 'Moral', 'Federal', N'{}', 'Active');
                INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
                VALUES (@site, @tenant, @code, N'Centro', 'Office', N'{}', 'America/Mexico_City', 'Active');
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                VALUES (@zoe, @tenant, N'Persona', N'Prueba', N'Persona', 1, 0, 'Active');
                INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode,
                    IsTrustedPosition, PayPeriodFrequency)
                VALUES (NEWID(), @tenant, @zoe, @employer, 'G-1', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly');
                INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, ValidTo)
                VALUES (NEWID(), @tenant, @zoe, @site, '2026-01-01', NULL);
                """,
                ("@tenant", TestDatabase.TenantB.Value), ("@employer", Guid.CreateVersion7()), ("@rfc", "GAM990101" + suffix[..3]), ("@site", Guid.CreateVersion7()),
                ("@code", "GAM-" + suffix[..8]), ("@zoe", zoe.Employee));
        }

        await using (var connection = await database.OpenAsync())
        {
            await AddAccountAsync(connection, TestDatabase.TenantB, zoe.User, zoe.Employee, "Active");
        }

        return zoe;
    }

    /// <summary>A person of HR of the whole tenant, with an active account.</summary>
    internal static async Task<Person> AddTenantHrAsync(TestDatabase database, TenantId tenant)
    {
        var uma = Person.New();
        await using (var connection = await database.OpenAsync(tenant))
        {
            await ExecuteAsync(
                connection,
                """
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                VALUES (@uma, @tenant, N'Persona', N'Prueba', N'Persona', 1, 0, 'Active');
                INSERT INTO org.RoleAssignment (Id, TenantId, UserId, Role, ScopeType, ScopeId, ValidFrom, ValidTo, GrantedByUserId, CreatedAtUtc)
                VALUES (NEWID(), @tenant, @user, 'HrGeneralist', 'Tenant', NULL, '2026-01-01', NULL, @user, SYSUTCDATETIME());
                """,
                ("@tenant", tenant.Value), ("@uma", uma.Employee), ("@user", uma.User));
        }

        await using (var connection = await database.OpenAsync())
        {
            await AddAccountAsync(connection, tenant, uma.User, uma.Employee, "Active");
        }

        return uma;
    }

    internal sealed record NoticeRow(
        Guid OccurrenceId,
        string Channel,
        Guid MissingPunchId,
        Guid EmployeeId,
        DateOnly WorkdayDate,
        string MissingType,
        string RecipientCategory,
        string Status,
        short Attempts,
        DateTime? LastAttemptAtUtc,
        DateTime? DeliveredAtUtc,
        string? ClosedReason);

    /// <summary>A person: their employee record and their user.</summary>
    internal sealed record Person(Guid Employee, Guid User)
    {
        public static Person New() => new(Guid.CreateVersion7(), Guid.CreateVersion7());
    }

    internal sealed class WorldA
    {
        public Guid Alfa { get; } = Guid.CreateVersion7();

        public Guid Norte { get; } = Guid.CreateVersion7();

        public Guid Sur { get; } = Guid.CreateVersion7();

        public Person Ana { get; } = Person.New();

        public Person Beto { get; } = Person.New();

        public Person Ciro { get; } = Person.New();

        public Person Dina { get; } = Person.New();

        public Person Mario { get; } = Person.New();

        public Person Nora { get; } = Person.New();

        public Person Mateo { get; } = Person.New();

        public Person Hugo { get; } = Person.New();

        public Person Sara { get; } = Person.New();

        public Person Elena { get; } = Person.New();

        public Person Eva { get; } = Person.New();

        public Person Adan { get; } = Person.New();

        public IEnumerable<Person> Everyone => [Ana, Beto, Ciro, Dina, Mario, Nora, Mateo, Hugo, Sara, Elena, Eva, Adan];
    }

    /// <summary>What a handler writes to the package.</summary>
    private sealed class Records : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Written { get; } = [];

        public void Write(PersonalDataRecord record) => Written.Add(record);
    }

    /// <summary>No legal hold covers anyone.</summary>
    private sealed class NoHolds : ILegalHoldFilter
    {
        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken) =>
            ValueTask.FromResult(LegalHoldVerdict.NotHeld);
    }

    /// <summary>Whether the writer of the test fails after it has written.</summary>
    private sealed class WriterFailure
    {
        public bool Armed { get; set; }
    }

    /// <summary>The writer of the module, which fails after each batch it wrote while <see cref="WriterFailure.Armed"/>: a failure between the notifications and the commit.</summary>
    private sealed class FailingWriter(INotificationWriter inner, WriterFailure failure) : INotificationWriter
    {
        public Task<bool> WriteAsync(NotificationDraft draft, Instant now, CancellationToken cancellationToken) => inner.WriteAsync(draft, now, cancellationToken);

        public async Task<int> WriteAllAsync(IReadOnlyCollection<NotificationDraft> drafts, Instant now, CancellationToken cancellationToken)
        {
            var written = await inner.WriteAllAsync(drafts, now, cancellationToken);
            return failure.Armed ? throw new InvalidOperationException("The test fails the delivery after its notifications were written.") : written;
        }
    }
}
