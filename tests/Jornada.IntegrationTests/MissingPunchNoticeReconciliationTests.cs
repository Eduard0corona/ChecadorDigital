using System.Data.SqlTypes;
using System.Globalization;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Notifications.Escalation;
using Jornada.Modules.Notifications.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.CorrectionNotificationsTests;
using static Jornada.IntegrationTests.MissingPunchEscalationNoticeTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reconciliation of the notices of escalated missing punches (BLK-F1-021 part 21g-2; RN-025 "Conciliación", D59; 06 ENT-MissingPunchReconciliation;
/// 05 §9.2 <c>MissingPunchNoticeReconciliationJob</c>) over SQL Server with row-level security and <c>READ_COMMITTED_SNAPSHOT</c> on, as production runs.
/// The occurrences of Attendance are plain SQL in <c>att.MissingPunch</c>, with the instant of escalation each case needs, committed when the case says;
/// Notifications reads them only through <c>IAttendanceQueries</c>. The cutoff of every case is the first run, at <see cref="T0"/>, with a margin of 15
/// minutes.
/// </summary>
public sealed class MissingPunchNoticeReconciliationTests(SqlServerFixture sql)
{
    /// <summary>Thursday 3 December 2026, 12:00 in Mexico City: the first run, so the cutoff.</summary>
    private static readonly Instant T0 = Instant.FromUtc(2026, 12, 3, 18, 0);

    private static readonly Duration Minute = Duration.FromMinutes(1);

    /// <summary>A workday of Ana, whose manager Mario was and is.</summary>
    private static readonly LocalDate Workday = new(2026, 11, 12);

    private static readonly Instant Detected = Instant.FromUtc(2026, 11, 13, 4, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_run_fixes_the_cutoff_and_delivers_once_what_escalated_before_it_and_a_later_start_keeps_the_cutoff()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        var first = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday, T0 - Duration.FromDays(3));
        var second = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(1), T0 - Duration.FromDays(2));

        // The event delivered the third one before the reconciliation existed: it has its notice, which the reconciliation leaves as it is.
        var third = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(2), T0 - Duration.FromDays(1));
        await DeliverEventAsync(worker, TestDatabase.TenantA, third, world.Ana, Workday.PlusDays(2));
        (await RecipientsAsync(database, third.Occurrence)).ShouldBe([world.Mario.User]);

        var run = await RunAsync(worker, TestDatabase.TenantA);
        run.Status.ShouldBe(ReconciliationStatus.Ran);
        run.Initial.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 2, Unroutable: 0, Closed: 0, Failed: 0));
        run.InitialCompleted.ShouldBeTrue();
        var state = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        state.ShouldBe(new StateRow(T0.ToDateTimeUtc(), null, T0.ToDateTimeUtc(), null, null, T0.ToDateTimeUtc(), T0.ToDateTimeUtc(), 0, null));
        foreach (var occurrence in new[] { first, second, third })
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User], "one notification per occurrence");
        }

        // A later start (another deployment, an hour later): the cutoff stays, and nothing is delivered again.
        var later = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromHours(1));
        later.Total.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 0, Unroutable: 0, Closed: 0, Failed: 0), "the backup reads the three again and leaves them");
        later.Initial.ShouldBe(ReconciliationTally.None);
        (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().CutoffUtc.ShouldBe(T0.ToDateTimeUtc());
        (await NotificationsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(3);
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldAllBe(static notice => notice.Status == "Delivered" && notice.Attempts == 1);
    }

    [Fact]
    public async Task A_start_that_collides_with_another_one_keeps_the_cutoff_of_the_other()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        var cutoff = T0 - Duration.FromDays(1);
        var before = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday, cutoff - Duration.FromDays(1));
        var after = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(1), cutoff + Duration.FromHours(1));

        // Another start has inserted the row (uncommitted) when this one looks for it: under row versions it does not see it, inserts its own, waits on
        // the key, fails on it when the other commits, and goes on with the row the other left.
        await using var other = await database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = (SqlTransaction)await other.BeginTransactionAsync(Token);
        await using (var insert = other.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO notif.MissingPunchReconciliation (TenantId, CutoffUtc, Attempts, CreatedAtUtc) VALUES (@tenant, @cutoff, 0, @cutoff);
                """;
            insert.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            insert.Parameters.AddWithValue("@cutoff", cutoff.ToDateTimeUtc());
            await insert.ExecuteNonQueryAsync(Token);
        }

        var racer = Task.Run(() => RunAsync(worker, TestDatabase.TenantA), Token);
        await WaitUntilBlockedAsync(database, racer);
        await transaction.CommitAsync(Token);
        var run = await racer;

        run.Status.ShouldBe(ReconciliationStatus.Ran);
        (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().CutoffUtc.ShouldBe(cutoff.ToDateTimeUtc(), "the cutoff of the start that won");
        run.Initial.Delivered.ShouldBe(1, "only what escalated before that cutoff is the initial part's");
        run.Periodic.Delivered.ShouldBe(1, "what escalated after it is the periodic part's");
        (await RecipientsAsync(database, before.Occurrence)).ShouldBe([world.Mario.User]);
        (await RecipientsAsync(database, after.Occurrence)).ShouldBe([world.Mario.User]);
    }

    [Fact]
    public async Task A_run_that_fails_in_a_page_of_the_initial_part_resumes_from_its_checkpoint_and_the_part_completes_only_with_its_last_page()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var failure = new DeliveryFailure();
        await using var worker = Worker(database, new Settings(PageSize: 2), services => DeliveryFailure.Register(services, failure));
        List<(Guid Row, Guid Occurrence)> occurrences = [];
        for (var day = 0; day < 5; day++)
        {
            occurrences.Add(await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(day), T0 - Duration.FromHours(10 - day)));
        }

        // The pages are [1, 2], [3, 4] and [5]: after the third was delivered, the fourth dooms the transaction of its page, a failure its savepoint cannot
        // take back (as a deadlock, which rolls it back whole), so its whole page rolls back and the run fails with the error of the delivery.
        failure.Dooms = true;
        failure.Occurrences.Add(occurrences[3].Occurrence);
        (await Should.ThrowAsync<SqlException>(() => RunAsync(worker, TestDatabase.TenantA))).Number.ShouldBe(DeliveryFailure.DoomedNumber);
        var failed = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        ReconciliationCheckpoint.Read(failed.InitialCheckpointJson).ShouldBe(new EscalatedOccurrenceCursor(T0 - Duration.FromHours(9), occurrences[1].Occurrence));
        (failed.InitialCompletedAtUtc, failed.LastRunAtUtc, failed.Attempts, failed.LastErrorCode)
            .ShouldBe(((DateTime?)null, (DateTime?)T0.ToDateTimeUtc(), (short)1, (string?)"SqlException"));
        (await NoticesAsync(database, TestDatabase.TenantA)).Select(static notice => notice.OccurrenceId)
            .ShouldBe([occurrences[0].Occurrence, occurrences[1].Occurrence], ignoreOrder: true, "the first page committed; the second rolled back");

        // Hangfire retries it: the run goes on from the checkpoint, and the part completes with its last page.
        failure.Occurrences.Clear();
        var retry = await RunAsync(worker, TestDatabase.TenantA, at: Minute);
        retry.Initial.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 3, Unroutable: 0, Closed: 0, Failed: 0), "the pages [3, 4] and [5], not the first again");
        retry.InitialCompleted.ShouldBeTrue();
        var completed = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        (completed.InitialCheckpointJson, completed.InitialCompletedAtUtc, completed.Attempts, completed.LastErrorCode)
            .ShouldBe(((string?)null, (DateTime?)(T0 + Minute).ToDateTimeUtc(), (short)0, (string?)null));
        foreach (var occurrence in occurrences)
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User], "each once");
        }
    }

    [Fact]
    public async Task The_periodic_part_delivers_what_escalated_just_before_the_cutoff_and_committed_after_it_and_a_poisoned_event_but_never_reads_past_now_minus_the_margin()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);

        // An escalation that took EscalatedAtUtc a minute before the cutoff and commits after the first run: its event was consumed without a notice.
        await using var inFlight = await InFlightAsync(database, TestDatabase.TenantA, world.Ana, Workday, T0 - Minute);
        (await RunAsync(worker, TestDatabase.TenantA)).Total.ShouldBe(ReconciliationTally.None);
        await inFlight.CommitAsync();

        // An escalation after the cutoff whose event went to the poison queue, and another one still inside the margin of the next run.
        var poisoned = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(1), T0 + Duration.FromMinutes(2));
        var recent = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(2), T0 + Duration.FromMinutes(10));

        var run = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(20));
        run.Periodic.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 2, Unroutable: 0, Closed: 0, Failed: 0), "[T0 − 15 min, T0 + 5 min)");
        run.Backup.Delivered.ShouldBe(0, "the periodic part delivered them first");
        (await RecipientsAsync(database, inFlight.Occurrence)).ShouldBe([world.Mario.User]);
        (await RecipientsAsync(database, poisoned.Occurrence)).ShouldBe([world.Mario.User]);
        (await RecipientsAsync(database, recent.Occurrence)).ShouldBeEmpty("it escalated after now − margin");
        ReconciliationCheckpoint.Read((await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().PeriodicCheckpointJson)
            .ShouldBe(new EscalatedOccurrenceCursor(T0 + Duration.FromMinutes(2), poisoned.Occurrence), "the last one it processed, behind now − margin");

        var next = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(30));
        next.Periodic.ShouldBe(new ReconciliationTally(Read: 1, Delivered: 1, Unroutable: 0, Closed: 0, Failed: 0), "[after the checkpoint, T0 + 15 min)");
        (await RecipientsAsync(database, recent.Occurrence)).ShouldBe([world.Mario.User]);
        (await NotificationsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_backup_recovers_what_committed_behind_the_periodic_checkpoint_or_behind_the_cutoff()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await using var worker = Worker(database);
        (await RunAsync(worker, TestDatabase.TenantA)).BackupPassCompleted.ShouldBeTrue("the first pass, bounded by the cutoff, finds nothing");

        var ahead = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday, T0 + Duration.FromMinutes(2));
        (await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(20))).Periodic.Delivered.ShouldBe(1);

        // Two escalations that commit late: one a minute before the occurrence the periodic part already passed, one an hour before the cutoff.
        var behind = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(1), T0 + Minute);
        var beforeCutoff = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(2), T0 - Duration.FromHours(1));

        var run = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(40));
        run.Periodic.Read.ShouldBe(0, "both are behind its checkpoint, which never goes back");
        run.Backup.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 2, Unroutable: 0, Closed: 0, Failed: 0), "a pass bounded by the end of the previous one, from the start");
        run.BackupPassCompleted.ShouldBeTrue();
        foreach (var occurrence in new[] { ahead, behind, beforeCutoff })
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User]);
        }
    }

    [Fact]
    public async Task A_pass_of_the_backup_resumes_after_a_failure_and_what_committed_behind_it_is_read_by_the_next_pass()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var failure = new DeliveryFailure();
        await using var worker = Worker(database, new Settings(PageSize: 1, BackupPages: 1), services => DeliveryFailure.Register(services, failure));
        (await RunAsync(worker, TestDatabase.TenantA)).BackupPassCompleted.ShouldBeTrue();

        // Three escalations before the cutoff that commit after the initial part ended: only the backup reads them, one page per run.
        List<(Guid Row, Guid Occurrence)> late = [];
        for (var day = 0; day < 3; day++)
        {
            late.Add(await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(day), T0 - Duration.FromHours(3 - day)));
        }

        var first = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(20));
        (first.Backup.Delivered, first.BackupPassCompleted).ShouldBe((1, false));

        // One more commits behind the pass in progress, before its checkpoint; then a run fails in the second page (a delivery dooms its transaction).
        var behindThePass = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(5), T0 - Duration.FromHours(4));
        failure.Dooms = true;
        failure.Occurrences.Add(late[1].Occurrence);
        await Should.ThrowAsync<SqlException>(() => RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(40)));
        ReconciliationCheckpoint.Read((await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().BackupCheckpointJson)
            .ShouldBe(new EscalatedOccurrenceCursor(T0 - Duration.FromHours(3), late[0].Occurrence), "the failed page did not move it");

        failure.Occurrences.Clear();
        (await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(60))).Backup.Delivered.ShouldBe(1, "the second, from the checkpoint");
        var last = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(80));
        (last.Backup.Delivered, last.BackupPassCompleted).ShouldBe((1, true), "the third, and the pass ends without reading what is behind it");
        (await RecipientsAsync(database, behindThePass.Occurrence)).ShouldBeEmpty();
        var ended = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        (ended.BackupCheckpointJson, ended.BackupPassCompletedAtUtc).ShouldBe(((string?)null, (DateTime?)(T0 + Duration.FromMinutes(80)).ToDateTimeUtc()));

        var nextPass = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(100));
        nextPass.Backup.ShouldBe(new ReconciliationTally(Read: 1, Delivered: 1, Unroutable: 0, Closed: 0, Failed: 0), "the next pass starts again from the first");
        foreach (var occurrence in late.Append(behindThePass))
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User]);
        }
    }

    [Fact]
    public async Task The_event_the_initial_the_periodic_and_the_backup_parts_together_leave_one_notice_and_none_for_a_resolved_occurrence()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        RacingAttendanceQueries.Race race = null!;
        await using var worker = Worker(database, configure: services => race = RacingAttendanceQueries.Register(services));
        var transport = worker.GetRequiredService<IIntegrationEventTransport>();
        var raced = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday, T0 - Duration.FromMinutes(5));
        var resolvedBefore = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(1), T0 - Duration.FromHours(2), status: "ResolvedByPunch");
        var resolvedWhileRead = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(2), T0 - Duration.FromHours(1));

        // After the initial part read its page, the one escalated an hour before is resolved; and while the reconciliation revalidates the first of the
        // page (its notice inserted, uncommitted), the event of the other one is consumed: it waits on the key of the notice, then finds it delivered.
        race.ArmPage(() => ResolveAsync(database, TestDatabase.TenantA, resolvedWhileRead.Row));
        Task? consumer = null;
        race.Arm(() =>
        {
            // The first revalidation is the one resolved (it comes first in the page); the second, of the other one, lets the event in.
            race.Arm(async () =>
            {
                consumer = Task.Run(() => transport.DeliverAsync(Envelope(TestDatabase.TenantA, Event(raced, world.Ana, Workday)), Token), Token);
                await WaitUntilBlockedAsync(database, consumer);
            });
            return Task.CompletedTask;
        });
        var run = await RunAsync(worker, TestDatabase.TenantA);
        await consumer.ShouldNotBeNull();
        run.Initial.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 1, Unroutable: 0, Closed: 1, Failed: 0));

        // The periodic part and the backup read it again: it has its notice.
        var next = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(20));
        (next.Periodic.Read, next.Backup.Read, next.Total.Delivered).ShouldBe((1, 1, 0));

        var notices = await NoticesAsync(database, TestDatabase.TenantA);
        notices.Select(static notice => (notice.OccurrenceId, notice.Status, notice.Attempts)).ShouldBe(
            [(raced.Occurrence, "Delivered", (short)1), (resolvedWhileRead.Occurrence, "Closed", (short)1)], ignoreOrder: true,
            "no notice of the one resolved before it was read");
        notices.ShouldNotContain(notice => notice.OccurrenceId == resolvedBefore.Occurrence);
        (await RecipientsAsync(database, raced.Occurrence)).ShouldBe([world.Mario.User], "one notification, whoever delivered it");
        (await RecipientsAsync(database, resolvedWhileRead.Occurrence)).ShouldBeEmpty();
        Outcomes(worker).Order().ShouldBe(["Closed", "Delivered", "Unchanged"]);
    }

    [Fact]
    public async Task A_notice_without_a_recipient_is_retried_every_run_with_one_alert_per_run_and_delivered_once_when_a_recipient_appears()
    {
        await using var database = await DatabaseAsync();
        var zoe = await TenantBWorldAsync(database);
        using var alerts = new MetricCollector<long>(JornadaTelemetry.Meter, EscalationNoticeAlerts.UnroutableName);
        await using var worker = Worker(database);
        var first = await EscalatedAsync(database, TestDatabase.TenantB, zoe, Workday, T0 - Duration.FromHours(2));
        var second = await EscalatedAsync(database, TestDatabase.TenantB, zoe, Workday.PlusDays(1), T0 - Duration.FromHours(1));

        (await RunAsync(worker, TestDatabase.TenantB)).Initial.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 0, Unroutable: 2, Closed: 0, Failed: 0));
        var retried = await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(1));
        retried.Retries.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 0, Unroutable: 2, Closed: 0, Failed: 0));
        (retried.Periodic.Read + retried.Backup.Read).ShouldBe(2, "the backup reads them and leaves them to the retries");
        (retried.Periodic.Unroutable + retried.Backup.Unroutable).ShouldBe(0);

        // One alert per run, not one per notice and run: the tenant, the count and the reference of the first, and nothing that names anyone.
        // The initial part read the first one first; the retries take the oldest attempt first, and both were attempted at once.
        var tenantB = TestDatabase.TenantB.Value.ToString("D", CultureInfo.InvariantCulture);
        var references = new[] { first, second }.Select(static occurrence => EscalationNoticeReference.Of(TestDatabase.TenantB, occurrence.Occurrence, EscalationNoticeChannel.Web)).ToList();
        var records = worker.GetFakeLogCollector().GetSnapshot();
        var alertsLogged = records.Where(static record => record.Id.Id == EscalationNoticeAlerts.UnroutableEventId).ToList();
        alertsLogged.Count.ShouldBe(2);
        alertsLogged.ShouldAllBe(record => record.Level == LogLevel.Warning);
        alertsLogged[0].Message.ShouldBe($"Notices of an escalated missing punch without an authorized recipient in tenant {tenantB}: 2; reference {references[0]}.");
        alertsLogged[1].GetStructuredStateValue("Count").ShouldBe("2");
        references.ShouldContain(alertsLogged[1].GetStructuredStateValue("Reference")!);
        alerts.GetMeasurementSnapshot().Where(measurement => Equals(measurement.Tags["tenant.id"], tenantB)).Select(static measurement => measurement.Value)
            .ShouldBe([2L, 2L]);
        var everything = string.Join('\n', records.Select(static record =>
            record.Message + " " + string.Join(' ', record.StructuredState?.Select(static pair => pair.Value) ?? [])));
        foreach (var personal in new[] { zoe.Employee, zoe.User, first.Occurrence, first.Row, second.Occurrence, second.Row }
            .Select(static value => value.ToString("D", CultureInfo.InvariantCulture)).Append("2026-11-12").Append("ClockOut"))
        {
            everything.ShouldNotContain(personal, Case.Insensitive, "no log of the reconciliation names the worker, the occurrence, the row or the day");
        }

        // Someone of HR later: the next run delivers each notice once, without an alert, and the run after it has nothing to retry.
        var uma = await AddTenantHrAsync(database, TestDatabase.TenantB);
        var delivered = await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(2));
        delivered.Retries.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 2, Unroutable: 0, Closed: 0, Failed: 0));
        (await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(3))).Retries.Read.ShouldBe(0);
        (await RecipientsAsync(database, first.Occurrence, TestDatabase.TenantB)).ShouldBe([uma.User]);
        (await RecipientsAsync(database, second.Occurrence, TestDatabase.TenantB)).ShouldBe([uma.User]);
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldAllBe(static notice => notice.Status == "Delivered" && notice.Attempts == 3);
        worker.GetFakeLogCollector().GetSnapshot().Count(static record => record.Id.Id == EscalationNoticeAlerts.UnroutableEventId).ShouldBe(2);
    }

    [Fact]
    public async Task An_occurrence_whose_delivery_always_fails_blocks_neither_its_page_nor_the_next_ones_and_the_backup_delivers_it_once_it_stops_failing()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var failure = new DeliveryFailure();
        using var alerts = new MetricCollector<long>(JornadaTelemetry.Meter, EscalationNoticeAlerts.ReconciliationFailedName);
        await using var worker = Worker(database, new Settings(PageSize: 2), services => DeliveryFailure.Register(services, failure));
        List<(Guid Row, Guid Occurrence)> before = [];
        for (var day = 0; day < 5; day++)
        {
            before.Add(await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(day), T0 - Duration.FromHours(10 - day)));
        }

        // The pages of the initial part are [1, 2], [3, 4] and [5]; the second fails every time, after it delivered: its savepoint takes that back, and its
        // page and the next ones go on. The first pass of the backup, in the same run, attempts it again.
        failure.Occurrences.Add(before[1].Occurrence);
        var first = await RunAsync(worker, TestDatabase.TenantA);
        first.Status.ShouldBe(ReconciliationStatus.Ran);
        first.Initial.ShouldBe(new ReconciliationTally(Read: 5, Delivered: 4, Unroutable: 0, Closed: 0, Failed: 1));
        first.InitialCompleted.ShouldBeTrue("SUPUESTO: the initial part completes with the occurrence that failed, which the backup retries");
        first.Backup.ShouldBe(new ReconciliationTally(Read: 5, Delivered: 0, Unroutable: 0, Closed: 0, Failed: 1));
        var state = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        (state.InitialCheckpointJson, state.InitialCompletedAtUtc, state.Attempts, state.LastErrorCode)
            .ShouldBe(((string?)null, (DateTime?)T0.ToDateTimeUtc(), (short)0, (string?)null), "the run itself did not fail");
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldNotContain(notice => notice.OccurrenceId == before[1].Occurrence, "no notice: it is the backup's");
        (await RecipientsAsync(database, before[1].Occurrence)).ShouldBeEmpty("what it delivered before failing rolled back to its savepoint");
        foreach (var occurrence in before.Where((_, index) => index != 1))
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User]);
        }

        // The periodic part, by pages [6, 7] and [8]: the sixth fails every time as well, and its checkpoint passes it. The backup, up to the end of its
        // previous pass, attempts again the second one.
        List<(Guid Row, Guid Occurrence)> after = [];
        for (var minute = 1; minute <= 3; minute++)
        {
            after.Add(await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(10 + minute), T0 + Duration.FromMinutes(minute)));
        }

        failure.Occurrences.Add(after[0].Occurrence);
        var second = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(20));
        second.Status.ShouldBe(ReconciliationStatus.Ran);
        second.Periodic.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 2, Unroutable: 0, Closed: 0, Failed: 1));
        second.Backup.ShouldBe(new ReconciliationTally(Read: 5, Delivered: 0, Unroutable: 0, Closed: 0, Failed: 1));
        ReconciliationCheckpoint.Read((await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().PeriodicCheckpointJson)
            .ShouldBe(new EscalatedOccurrenceCursor(T0 + Duration.FromMinutes(3), after[2].Occurrence), "past the one that failed");
        (await RecipientsAsync(database, after[0].Occurrence)).ShouldBeEmpty();

        // One alert per run, with the count and the code of the first failure, never its message nor anything that names someone.
        var tenantA = TestDatabase.TenantA.Value.ToString("D", CultureInfo.InvariantCulture);
        alerts.GetMeasurementSnapshot().Where(measurement => Equals(measurement.Tags["tenant.id"], tenantA)).Select(static measurement => measurement.Value)
            .ShouldBe([2L, 2L]);
        var logged = worker.GetFakeLogCollector().GetSnapshot().Where(static record => record.Id.Id == EscalationNoticeAlerts.ReconciliationFailedEventId).ToList();
        logged.Select(static record => (record.Level, record.Message)).ShouldBe(
            Enumerable.Repeat((LogLevel.Warning, $"Deliveries of the reconciliation of escalated notices that failed in tenant {tenantA}: 2; the first one "
                + "InvalidOperationException; a later run retries them."), 2));

        // It stops failing: the next pass of the backup, up to the end of the previous one, delivers both, once.
        failure.Occurrences.Clear();
        var third = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(40));
        third.Backup.ShouldBe(new ReconciliationTally(Read: 8, Delivered: 2, Unroutable: 0, Closed: 0, Failed: 0));
        foreach (var occurrence in before.Concat(after))
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User], "each once");
        }

        worker.GetFakeLogCollector().GetSnapshot().Count(static record => record.Id.Id == EscalationNoticeAlerts.ReconciliationFailedEventId).ShouldBe(2);
    }

    [Fact]
    public async Task A_notice_whose_retry_always_fails_records_its_attempt_and_blocks_neither_the_other_retries_nor_the_periodic_part_nor_the_backup()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var failure = new DeliveryFailure();
        await using var worker = Worker(database, new Settings(PageSize: 1), services => DeliveryFailure.Register(services, failure));

        // Three notices left Pending, never attempted; the retries take one per batch, and the first one fails every time, after it delivered.
        List<(Guid Row, Guid Occurrence)> pending = [];
        for (var day = 0; day < 3; day++)
        {
            var occurrence = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(day), T0 - Duration.FromHours(3 - day));
            await PendingNoticeAsync(database, TestDatabase.TenantA, world.Ana, occurrence, Workday.PlusDays(day));
            pending.Add(occurrence);
        }

        var stuck = pending.MinBy(static occurrence => new SqlGuid(occurrence.Occurrence)).Occurrence;
        failure.Occurrences.Add(stuck);
        var first = await RunAsync(worker, TestDatabase.TenantA);
        first.Status.ShouldBe(ReconciliationStatus.Ran);
        first.Retries.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 2, Unroutable: 0, Closed: 0, Failed: 1), "the one that failed is not taken again");
        var notice = (await NoticesAsync(database, TestDatabase.TenantA)).Single(notice => notice.OccurrenceId == stuck);
        (notice.Status, notice.Attempts, notice.LastAttemptAtUtc)
            .ShouldBe(("Pending", (short)1, (DateTime?)T0.ToDateTimeUtc()), "its attempt, and not what it delivered: the savepoint took that back");
        (await RecipientsAsync(database, stuck)).ShouldBeEmpty();
        foreach (var occurrence in pending.Where(occurrence => occurrence.Occurrence != stuck))
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User]);
        }

        // The next run: it fails again, and the periodic part and the backup still run after the retries.
        var periodic = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(5), T0 + Duration.FromMinutes(2));
        var behindTheCutoff = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(6), T0 - Duration.FromHours(5));
        var second = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(20));
        second.Status.ShouldBe(ReconciliationStatus.Ran);
        second.Retries.ShouldBe(new ReconciliationTally(Read: 1, Delivered: 0, Unroutable: 0, Closed: 0, Failed: 1));
        (second.Periodic.Delivered, second.Backup.Delivered).ShouldBe((1, 1));
        (await RecipientsAsync(database, periodic.Occurrence)).ShouldBe([world.Mario.User]);
        (await RecipientsAsync(database, behindTheCutoff.Occurrence)).ShouldBe([world.Mario.User]);
        notice = (await NoticesAsync(database, TestDatabase.TenantA)).Single(notice => notice.OccurrenceId == stuck);
        (notice.Status, notice.Attempts, notice.LastAttemptAtUtc).ShouldBe(("Pending", (short)2, (DateTime?)(T0 + Duration.FromMinutes(20)).ToDateTimeUtc()));

        // It stops failing: the next run delivers it, once.
        failure.Occurrences.Clear();
        (await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(40))).Retries
            .ShouldBe(new ReconciliationTally(Read: 1, Delivered: 1, Unroutable: 0, Closed: 0, Failed: 0));
        notice = (await NoticesAsync(database, TestDatabase.TenantA)).Single(notice => notice.OccurrenceId == stuck);
        (notice.Status, notice.Attempts).ShouldBe(("Delivered", (short)3));
        (await RecipientsAsync(database, stuck)).ShouldBe([world.Mario.User]);
    }

    [Fact]
    public async Task The_retries_and_the_periodic_part_stop_at_their_limits_attempt_a_notice_once_per_run_and_the_next_run_takes_what_they_did_not_reach()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var zoe = await TenantBWorldAsync(database);
        await using var worker = Worker(database, new Settings(PageSize: 1, RetriesPerRun: 4, PeriodicPages: 2));

        // Tenant B: three occurrences without a recipient. The initial part of the first run leaves their notices Unroutable, and the retries of that run do
        // not attempt them again.
        List<(Guid Row, Guid Occurrence)> unroutable = [];
        for (var day = 0; day < 3; day++)
        {
            unroutable.Add(await EscalatedAsync(database, TestDatabase.TenantB, zoe, Workday.PlusDays(day), T0 - Duration.FromHours(5 - day)));
        }

        var first = await RunAsync(worker, TestDatabase.TenantB);
        (first.Initial.Unroutable, first.Retries.Read).ShouldBe((3, 0), "attempted in this run already");

        // An hour later the three are due, fewer than the limit of four: one batch of one each, and none a second time.
        (await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(1))).Retries
            .ShouldBe(new ReconciliationTally(Read: 3, Delivered: 0, Unroutable: 3, Closed: 0, Failed: 0));
        (await NoticesAsync(database, TestDatabase.TenantB)).Select(static notice => notice.Attempts).ShouldBe([(short)2, (short)2, (short)2]);

        // Three newer notices left Pending come first (never attempted): the limit reaches them and one of the Unroutable ones.
        List<Guid> pending = [];
        for (var day = 0; day < 3; day++)
        {
            var occurrence = await EscalatedAsync(database, TestDatabase.TenantB, zoe, Workday.PlusDays(10 + day), T0 - Duration.FromHours(2));
            await PendingNoticeAsync(database, TestDatabase.TenantB, zoe, occurrence, Workday.PlusDays(10 + day));
            pending.Add(occurrence.Occurrence);
        }

        (await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(2))).Retries
            .ShouldBe(new ReconciliationTally(Read: 4, Delivered: 0, Unroutable: 4, Closed: 0, Failed: 0), "the limit of the run");
        var notices = await NoticesAsync(database, TestDatabase.TenantB);
        notices.Where(notice => pending.Contains(notice.OccurrenceId)).Select(static notice => notice.Attempts).ShouldBe([(short)1, (short)1, (short)1]);
        var reached = notices.Where(notice => !pending.Contains(notice.OccurrenceId)).ToList();
        reached.Select(static notice => notice.Attempts).Order().ShouldBe([(short)2, (short)2, (short)3]);
        List<Guid> notReached = [.. reached.Where(static notice => notice.Attempts == 2).Select(static notice => notice.OccurrenceId)];

        // The next run takes first the two the limit did not reach.
        (await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(3))).Retries.Read.ShouldBe(4);
        (await NoticesAsync(database, TestDatabase.TenantB)).Where(notice => notReached.Contains(notice.OccurrenceId)).Select(static notice => notice.Attempts)
            .ShouldBe([(short)3, (short)3]);

        // Tenant A: five occurrences after its cutoff, one per page and two pages per run, so three runs, each one from where the previous one stopped.
        (await RunAsync(worker, TestDatabase.TenantA)).Status.ShouldBe(ReconciliationStatus.Ran);
        List<(Guid Row, Guid Occurrence)> after = [];
        for (var minute = 1; minute <= 5; minute++)
        {
            after.Add(await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(minute), T0 + Duration.FromMinutes(minute)));
        }

        foreach (var (at, read, last) in new[] { (30, 2, 1), (40, 2, 3), (50, 1, 4) })
        {
            (await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(at))).Periodic.Read.ShouldBe(read, $"the run at {at} minutes");
            ReconciliationCheckpoint.Read((await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().PeriodicCheckpointJson)
                .ShouldBe(new EscalatedOccurrenceCursor(T0 + Duration.FromMinutes(last + 1), after[last].Occurrence));
        }

        foreach (var occurrence in after)
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User], "each once, by the periodic part or the backup");
        }
    }

    [Fact]
    public async Task Off_the_switch_a_run_reads_and_writes_nothing()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday, T0 - Duration.FromHours(1));
        await using var worker = Worker(database, new Settings(Enabled: false));

        (await RunAsync(worker, TestDatabase.TenantA)).ShouldBe(ReconciliationRun.NotRun);
        (await StateAsync(database, TestDatabase.TenantA)).ShouldBeNull("no cutoff while it is off");
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = worker.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<MissingPunchNoticeReconciliationFanOut>().RunAsync(Token)).ShouldBe(0, "and it enqueues nothing");
    }

    [Fact]
    public async Task A_run_that_finds_another_one_holding_the_tenant_stops_without_writing()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var occurrence = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday, T0 - Duration.FromHours(1));
        await using var worker = Worker(database);

        await using (var other = await database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (SqlTransaction)await other.BeginTransactionAsync(Token);
            await using var hold = other.CreateCommand();
            hold.Transaction = transaction;
            hold.CommandText = "EXEC sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction';";
            hold.Parameters.AddWithValue("@resource", MissingPunchNoticeReconciliationJob.LockResource(TestDatabase.TenantA));
            await hold.ExecuteNonQueryAsync(Token);

            (await RunAsync(worker, TestDatabase.TenantA)).Status.ShouldBe(ReconciliationStatus.Busy);
            (await StateAsync(database, TestDatabase.TenantA)).ShouldBeNull();
        }

        (await RunAsync(worker, TestDatabase.TenantA, at: Minute)).Status.ShouldBe(ReconciliationStatus.Ran);
        (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User]);
        worker.GetFakeLogCollector().GetSnapshot().Count(static record => record.Id.Id == 2117).ShouldBe(1);
    }

    [Fact]
    [Trait("SEC", "SEC-002")]
    public async Task SEC_002_a_run_reconciles_only_its_tenant_and_its_state_is_invisible_to_another()
    {
        await using var database = await DatabaseAsync();
        var world = await TenantAWorldAsync(database);
        var zoe = await TenantBWorldAsync(database);
        var ofA = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday, T0 - Duration.FromHours(1));
        var ofB = await EscalatedAsync(database, TestDatabase.TenantB, zoe, Workday, T0 - Duration.FromHours(1));
        await using var worker = Worker(database);

        (await RunAsync(worker, TestDatabase.TenantA)).Initial.Read.ShouldBe(1, "only the occurrence of A");
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().OccurrenceId.ShouldBe(ofA.Occurrence);
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await StateAsync(database, TestDatabase.TenantB)).ShouldBeNull("the state of A is not visible from B");

        var ofTenantB = await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(1));
        ofTenantB.Initial.ShouldBe(new ReconciliationTally(Read: 1, Delivered: 0, Unroutable: 1, Closed: 0, Failed: 0));
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().OccurrenceId.ShouldBe(ofB.Occurrence);
        (await StateAsync(database, TestDatabase.TenantB)).ShouldNotBeNull().CutoffUtc.ShouldBe((T0 + Duration.FromHours(1)).ToDateTimeUtc(), "its own cutoff");
        (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().CutoffUtc.ShouldBe(T0.ToDateTimeUtc());
        (await NoticesAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem("B delivered nothing of A");
    }

    private Task<TestDatabase> DatabaseAsync() => TestDatabase.CreateAsync(
        sql, withRoles: true, withIdentity: true, withNotifications: true, withOutbox: true, withAttendance: true, readCommittedSnapshot: true);

    /// <summary>
    /// The worker of <see cref="CorrectionNotificationsTests.Worker"/> (with Attendance), its logs collected, the clock at <see cref="T0"/>, and the switch
    /// and the limits of the reconciliation of <paramref name="settings"/>.
    /// </summary>
    private static ServiceProvider Worker(TestDatabase database, Settings? settings = null, Action<IServiceCollection>? configure = null)
    {
        var options = settings ?? new Settings();
        var worker = CorrectionNotificationsTests.Worker(database, configure: services =>
        {
            services.AddLogging(static logging => logging.AddFakeLogging());
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{MissingPunchReconciliationOptions.Section}:Enabled"] = options.Enabled ? "true" : "false",
                [$"{MissingPunchReconciliationOptions.Section}:Margin"] = "00:15:00",
                [$"{MissingPunchReconciliationOptions.Section}:PageSize"] = $"{options.PageSize}",
                [$"{MissingPunchReconciliationOptions.Section}:BackupPagesPerRun"] = $"{options.BackupPages}",
                [$"{MissingPunchReconciliationOptions.Section}:PeriodicPagesPerRun"] = $"{options.PeriodicPages}",
                [$"{MissingPunchReconciliationOptions.Section}:RetriesPerRun"] = $"{options.RetriesPerRun}",
            }).Build());
            configure?.Invoke(services);
        });
        worker.GetRequiredService<FieldEncryptionTests.MutableClock>().Now = T0;
        return worker;
    }

    /// <summary>One run of the job in <paramref name="tenant"/>, as Hangfire runs it, <paramref name="at"/> after <see cref="T0"/>.</summary>
    private static async Task<ReconciliationRun> RunAsync(ServiceProvider worker, TenantId tenant, Duration? at = null)
    {
        worker.GetRequiredService<FieldEncryptionTests.MutableClock>().Now = T0 + (at ?? Duration.Zero);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = worker.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MissingPunchNoticeReconciliationJob>().RunAsync(tenant, Token);
    }

    /// <summary>The event of the occurrence, consumed through the inbox as the worker does.</summary>
    private static Task DeliverEventAsync(ServiceProvider worker, TenantId tenant, (Guid Row, Guid Occurrence) occurrence, Person person, LocalDate workday) =>
        worker.GetRequiredService<IIntegrationEventTransport>().DeliverAsync(Envelope(tenant, Event(occurrence, person, workday)), Token);

    private static MissingPunchEscalatedV1 Event((Guid Row, Guid Occurrence) occurrence, Person person, LocalDate workday) =>
        new(occurrence.Row, occurrence.Occurrence, EmployeeId.From(person.Employee), workday, MissingPunchKind.ClockOut, Detected, MissingPunchRecipient.Manager);

    /// <summary>What each delivery did (the event 2115, by its code only).</summary>
    private static List<string> Outcomes(ServiceProvider worker) =>
        [.. worker.GetFakeLogCollector().GetSnapshot().Where(static record => record.Id.Id == 2115).Select(static record => record.GetStructuredStateValue("Outcome")!)];

    /// <summary>A missing exit of <paramref name="person"/> escalated at <paramref name="escalatedAt"/>, in a new occurrence, committed now.</summary>
    private static async Task<(Guid Row, Guid Occurrence)> EscalatedAsync(
        TestDatabase database, TenantId tenant, Person person, LocalDate workday, Instant escalatedAt, string status = "Open")
    {
        var seeded = (Row: Guid.CreateVersion7(), Occurrence: Guid.CreateVersion7());
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        Insert(command, tenant, person, workday, escalatedAt, status, seeded);
        await command.ExecuteNonQueryAsync(Token);
        return seeded;
    }

    /// <summary>The same, in a transaction that stays open until <see cref="InFlight.CommitAsync"/>: an escalation whose instant was taken before its commit.</summary>
    private static async Task<InFlight> InFlightAsync(TestDatabase database, TenantId tenant, Person person, LocalDate workday, Instant escalatedAt)
    {
        var seeded = (Row: Guid.CreateVersion7(), Occurrence: Guid.CreateVersion7());
        var connection = await database.OpenAsync(tenant);
        var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        Insert(command, tenant, person, workday, escalatedAt, "Open", seeded);
        await command.ExecuteNonQueryAsync(Token);
        return new InFlight(connection, transaction, seeded.Occurrence);
    }

    private static void Insert(SqlCommand command, TenantId tenant, Person person, LocalDate workday, Instant escalatedAt, string status, (Guid Row, Guid Occurrence) seeded)
    {
        command.CommandText = """
            INSERT INTO att.MissingPunch (Id, TenantId, EmployeeId, WorkdayDate, MissingType, DetectedAtUtc, Status, EscalatedAtUtc, OccurrenceId)
            VALUES (@id, @tenant, @employee, @workday, 'ClockOut', @detected, @status, @escalated, @occurrence);
            """;
        command.Parameters.AddWithValue("@id", seeded.Row);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", person.Employee);
        command.Parameters.AddWithValue("@workday", workday.ToDateOnly());
        command.Parameters.AddWithValue("@detected", Detected.ToDateTimeUtc());
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@escalated", escalatedAt.ToDateTimeUtc());
        command.Parameters.AddWithValue("@occurrence", seeded.Occurrence);
    }

    /// <summary>A notice of <paramref name="occurrence"/> left <c>Pending</c>, never attempted.</summary>
    private static async Task PendingNoticeAsync(TestDatabase database, TenantId tenant, Person person, (Guid Row, Guid Occurrence) occurrence, LocalDate workday)
    {
        await using var connection = await database.OpenAsync(tenant);
        await ExecuteAsync(
            connection,
            """
            INSERT INTO notif.MissingPunchEscalationNotice (TenantId, OccurrenceId, Channel, MissingPunchId, EmployeeId, WorkdayDate, MissingType, RecipientCategory,
                Status, Attempts, CreatedAtUtc)
            VALUES (@tenant, @occurrence, 'Web', @row, @employee, @workday, 'ClockOut', 'Manager', 'Pending', 0, @created);
            """,
            ("@tenant", tenant.Value),
            ("@occurrence", occurrence.Occurrence),
            ("@row", occurrence.Row),
            ("@employee", person.Employee),
            ("@workday", workday.ToDateOnly()),
            ("@created", (T0 - Duration.FromHours(1)).ToDateTimeUtc()));
    }

    /// <summary>The missing punch resolved by a punch, as the recalculation leaves it.</summary>
    private static async Task ResolveAsync(TestDatabase database, TenantId tenant, Guid row)
    {
        await using var connection = await database.OpenAsync(tenant);
        await ExecuteAsync(connection, "UPDATE att.MissingPunch SET Status = 'ResolvedByPunch' WHERE Id = @row;", ("@row", row));
    }

    /// <summary>The state of the reconciliation of <paramref name="tenant"/> as SQL Server keeps it, read in its session; none when there is no row.</summary>
    private static async Task<StateRow?> StateAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT CutoffUtc, InitialCheckpointJson, InitialCompletedAtUtc, PeriodicCheckpointJson, BackupCheckpointJson, BackupPassCompletedAtUtc, LastRunAtUtc,
                Attempts, LastErrorCode
            FROM notif.MissingPunchReconciliation;
            """;
        await using var reader = await command.ExecuteReaderAsync(Token);
        if (!await reader.ReadAsync(Token))
        {
            return null;
        }

        var row = new StateRow(
            reader.GetDateTime(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetDateTime(2),
            reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetDateTime(5),
            reader.IsDBNull(6) ? null : reader.GetDateTime(6), reader.GetInt16(7), reader.IsDBNull(8) ? null : reader.GetString(8));
        (await reader.ReadAsync(Token)).ShouldBeFalse("one row per tenant");
        return row;
    }

    /// <summary>The switch and the limits of a case.</summary>
    private sealed record Settings(bool Enabled = true, int PageSize = 100, int BackupPages = 10, int PeriodicPages = 10, int RetriesPerRun = 100);

    private sealed record StateRow(
        DateTime CutoffUtc,
        string? InitialCheckpointJson,
        DateTime? InitialCompletedAtUtc,
        string? PeriodicCheckpointJson,
        string? BackupCheckpointJson,
        DateTime? BackupPassCompletedAtUtc,
        DateTime? LastRunAtUtc,
        short Attempts,
        string? LastErrorCode);

    /// <summary>An escalation whose transaction is still open.</summary>
    private sealed class InFlight(SqlConnection connection, SqlTransaction transaction, Guid occurrence) : IAsyncDisposable
    {
        public Guid Occurrence { get; } = occurrence;

        public Task CommitAsync() => transaction.CommitAsync(Token);

        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    /// <summary>
    /// The occurrences whose recovered delivery or retry fails while they are here, every time, after it delivered: a failure in the middle of a page. It
    /// throws, which the savepoint of the delivery takes back; or, with <see cref="Dooms"/>, it first leaves the transaction of the page uncommittable (an
    /// error under <c>XACT_ABORT</c> inside <c>TRY</c>, which the end of the batch rolls back whole, as a deadlock does), which no savepoint takes back.
    /// </summary>
    private sealed class DeliveryFailure
    {
        public const string Message = "The test fails the delivery of an occurrence of the page.";

        /// <summary>The number of the error of a delivery that dooms its transaction.</summary>
        public const int DoomedNumber = 50000;

        /// <summary>The error that dooms it: <c>XACT_ABORT</c> on only for the <c>TRY</c>, so the connection goes back to the pool as it came.</summary>
        public const string Doom =
            "SET XACT_ABORT ON; BEGIN TRY THROW 50000, '" + Message + "', 1; END TRY BEGIN CATCH SET XACT_ABORT OFF; THROW; END CATCH;";

        public HashSet<Guid> Occurrences { get; } = [];

        public bool Dooms { get; set; }

        public static void Register(IServiceCollection services, DeliveryFailure failure) =>
            services.Replace(ServiceDescriptor.Scoped<IEscalationNoticeDelivery>(provider => new FailingDelivery(
                ActivatorUtilities.CreateInstance<EscalationNoticeDelivery>(provider), provider.GetRequiredService<NotificationsDbContext>(), failure)));
    }

    private sealed class FailingDelivery(IEscalationNoticeDelivery inner, NotificationsDbContext context, DeliveryFailure failure) : IEscalationNoticeDelivery
    {
        public Task<EscalationDeliveryOutcome> DeliverAsync(EscalatedMissingPunch occurrence, CancellationToken cancellationToken) =>
            inner.DeliverAsync(occurrence, cancellationToken);

        public async Task<EscalationDeliveryOutcome> DeliverRecoveredAsync(EscalatedOccurrence occurrence, CancellationToken cancellationToken) =>
            await FailedAsync(occurrence.OccurrenceId, await inner.DeliverRecoveredAsync(occurrence, cancellationToken), cancellationToken);

        public async Task<EscalationDeliveryOutcome> RetryAsync(Guid occurrence, CancellationToken cancellationToken) =>
            await FailedAsync(occurrence, await inner.RetryAsync(occurrence, cancellationToken), cancellationToken);

        private async Task<EscalationDeliveryOutcome> FailedAsync(Guid occurrence, EscalationDeliveryOutcome outcome, CancellationToken cancellationToken)
        {
            if (!failure.Occurrences.Contains(occurrence))
            {
                return outcome;
            }

            if (failure.Dooms)
            {
                await context.Database.ExecuteSqlRawAsync(DeliveryFailure.Doom, cancellationToken);
            }

            throw new InvalidOperationException(DeliveryFailure.Message);
        }
    }
}
