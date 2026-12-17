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
        run.Initial.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 2, Unroutable: 0, Closed: 0));
        run.InitialCompleted.ShouldBeTrue();
        var state = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        state.ShouldBe(new StateRow(T0.ToDateTimeUtc(), null, T0.ToDateTimeUtc(), null, null, T0.ToDateTimeUtc(), T0.ToDateTimeUtc(), 0, null));
        foreach (var occurrence in new[] { first, second, third })
        {
            (await RecipientsAsync(database, occurrence.Occurrence)).ShouldBe([world.Mario.User], "one notification per occurrence");
        }

        // A later start (another deployment, an hour later): the cutoff stays, and nothing is delivered again.
        var later = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromHours(1));
        later.Total.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 0, Unroutable: 0, Closed: 0), "the backup reads the three again and leaves them");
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

        // The pages are [1, 2], [3, 4] and [5]: the fourth fails after the third was delivered, so its whole page rolls back.
        failure.Occurrence = occurrences[3].Occurrence;
        (await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(worker, TestDatabase.TenantA))).Message.ShouldBe(DeliveryFailure.Message);
        var failed = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        ReconciliationCheckpoint.Read(failed.InitialCheckpointJson).ShouldBe(new EscalatedOccurrenceCursor(T0 - Duration.FromHours(9), occurrences[1].Occurrence));
        (failed.InitialCompletedAtUtc, failed.LastRunAtUtc, failed.Attempts, failed.LastErrorCode)
            .ShouldBe(((DateTime?)null, (DateTime?)T0.ToDateTimeUtc(), (short)1, (string?)"InvalidOperationException"));
        (await NoticesAsync(database, TestDatabase.TenantA)).Select(static notice => notice.OccurrenceId)
            .ShouldBe([occurrences[0].Occurrence, occurrences[1].Occurrence], ignoreOrder: true, "the first page committed; the second rolled back");

        // Hangfire retries it: the run goes on from the checkpoint, and the part completes with its last page.
        failure.Occurrence = null;
        var retry = await RunAsync(worker, TestDatabase.TenantA, at: Minute);
        retry.Initial.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 3, Unroutable: 0, Closed: 0), "the pages [3, 4] and [5], not the first again");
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
        run.Periodic.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 2, Unroutable: 0, Closed: 0), "[T0 − 15 min, T0 + 5 min)");
        run.Backup.Delivered.ShouldBe(0, "the periodic part delivered them first");
        (await RecipientsAsync(database, inFlight.Occurrence)).ShouldBe([world.Mario.User]);
        (await RecipientsAsync(database, poisoned.Occurrence)).ShouldBe([world.Mario.User]);
        (await RecipientsAsync(database, recent.Occurrence)).ShouldBeEmpty("it escalated after now − margin");
        ReconciliationCheckpoint.Read((await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().PeriodicCheckpointJson)
            .ShouldBe(new EscalatedOccurrenceCursor(T0 + Duration.FromMinutes(2), poisoned.Occurrence), "the last one it processed, behind now − margin");

        var next = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(30));
        next.Periodic.ShouldBe(new ReconciliationTally(Read: 1, Delivered: 1, Unroutable: 0, Closed: 0), "[after the checkpoint, T0 + 15 min)");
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
        run.Backup.ShouldBe(new ReconciliationTally(Read: 3, Delivered: 2, Unroutable: 0, Closed: 0), "a pass bounded by the end of the previous one, from the start");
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

        // One more commits behind the pass in progress, before its checkpoint; then a run fails in the second page.
        var behindThePass = await EscalatedAsync(database, TestDatabase.TenantA, world.Ana, Workday.PlusDays(5), T0 - Duration.FromHours(4));
        failure.Occurrence = late[1].Occurrence;
        await Should.ThrowAsync<InvalidOperationException>(() => RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(40)));
        ReconciliationCheckpoint.Read((await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull().BackupCheckpointJson)
            .ShouldBe(new EscalatedOccurrenceCursor(T0 - Duration.FromHours(3), late[0].Occurrence), "the failed page did not move it");

        failure.Occurrence = null;
        (await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(60))).Backup.Delivered.ShouldBe(1, "the second, from the checkpoint");
        var last = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(80));
        (last.Backup.Delivered, last.BackupPassCompleted).ShouldBe((1, true), "the third, and the pass ends without reading what is behind it");
        (await RecipientsAsync(database, behindThePass.Occurrence)).ShouldBeEmpty();
        var ended = (await StateAsync(database, TestDatabase.TenantA)).ShouldNotBeNull();
        (ended.BackupCheckpointJson, ended.BackupPassCompletedAtUtc).ShouldBe(((string?)null, (DateTime?)(T0 + Duration.FromMinutes(80)).ToDateTimeUtc()));

        var nextPass = await RunAsync(worker, TestDatabase.TenantA, at: Duration.FromMinutes(100));
        nextPass.Backup.ShouldBe(new ReconciliationTally(Read: 1, Delivered: 1, Unroutable: 0, Closed: 0), "the next pass starts again from the first");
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
        run.Initial.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 1, Unroutable: 0, Closed: 1));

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

        (await RunAsync(worker, TestDatabase.TenantB)).Initial.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 0, Unroutable: 2, Closed: 0));
        var retried = await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(1));
        retried.Retries.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 0, Unroutable: 2, Closed: 0));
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
        delivered.Retries.ShouldBe(new ReconciliationTally(Read: 2, Delivered: 2, Unroutable: 0, Closed: 0));
        (await RunAsync(worker, TestDatabase.TenantB, at: Duration.FromHours(3))).Retries.Read.ShouldBe(0);
        (await RecipientsAsync(database, first.Occurrence, TestDatabase.TenantB)).ShouldBe([uma.User]);
        (await RecipientsAsync(database, second.Occurrence, TestDatabase.TenantB)).ShouldBe([uma.User]);
        (await NoticesAsync(database, TestDatabase.TenantB)).ShouldAllBe(static notice => notice.Status == "Delivered" && notice.Attempts == 3);
        worker.GetFakeLogCollector().GetSnapshot().Count(static record => record.Id.Id == EscalationNoticeAlerts.UnroutableEventId).ShouldBe(2);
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
        ofTenantB.Initial.ShouldBe(new ReconciliationTally(Read: 1, Delivered: 0, Unroutable: 1, Closed: 0));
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
    private sealed record Settings(bool Enabled = true, int PageSize = 100, int BackupPages = 10);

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

    /// <summary>The occurrence whose recovered delivery fails, after it delivered: a failure in the middle of a page.</summary>
    private sealed class DeliveryFailure
    {
        public const string Message = "The test fails the delivery of an occurrence of the page.";

        public Guid? Occurrence { get; set; }

        public static void Register(IServiceCollection services, DeliveryFailure failure) =>
            services.Replace(ServiceDescriptor.Scoped<IEscalationNoticeDelivery>(provider =>
                new FailingDelivery(ActivatorUtilities.CreateInstance<EscalationNoticeDelivery>(provider), failure)));
    }

    private sealed class FailingDelivery(IEscalationNoticeDelivery inner, DeliveryFailure failure) : IEscalationNoticeDelivery
    {
        public Task<EscalationDeliveryOutcome> DeliverAsync(EscalatedMissingPunch occurrence, CancellationToken cancellationToken) =>
            inner.DeliverAsync(occurrence, cancellationToken);

        public async Task<EscalationDeliveryOutcome> DeliverRecoveredAsync(EscalatedOccurrence occurrence, CancellationToken cancellationToken)
        {
            var outcome = await inner.DeliverRecoveredAsync(occurrence, cancellationToken);
            return failure.Occurrence == occurrence.OccurrenceId ? throw new InvalidOperationException(DeliveryFailure.Message) : outcome;
        }

        public Task<EscalationDeliveryOutcome> RetryAsync(Guid occurrence, CancellationToken cancellationToken) => inner.RetryAsync(occurrence, cancellationToken);
    }
}
