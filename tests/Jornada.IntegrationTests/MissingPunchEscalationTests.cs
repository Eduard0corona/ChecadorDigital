using System.Text.Json;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// The escalation of a missing punch by <c>MissingPunchDetectionJob</c> (RN-025, D59, D63; 05 §9.2; 07 §5.2; BLK-F1-017 part 17d-3b) over SQL Server: an
/// occurrence escalates on the first run at or after <c>missing_punch_escalation_days</c> × 24 h from its definitive detection (the world misses its exit
/// at 20:30, its first recalculation after the deadline of 20:00), once, revalidated first, with <c>EscalatedAtUtc</c> and
/// <see cref="MissingPunchEscalatedV1"/> in the same transaction; a move keeps it, a reopening is another occurrence, a row of the previous version waits
/// for the backfill, two runs publish it once, each tenant escalates only its own rows (SEC-002), and nothing happens while the switch of the platform is off.
/// </summary>
public sealed class MissingPunchEscalationTests(SqlServerFixture sql)
{
    /// <summary>The definitive detection of the missing exit of the world: the recalculation at 20:30, after its deadline of 20:00.</summary>
    private static readonly Instant Detected = At(20, 30);

    private static readonly EmployeeId Boss = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c1"));

    private static readonly EmployeeId OtherBoss = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c2"));

    /// <summary>Thursday 11 March 2027: the day after the workday, when a termination of Wednesday ends the assignments (ValidTo = last day + 1).</summary>
    private static readonly LocalDate Thursday = Wednesday.PlusDays(1);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_025_with_the_default_of_2_days_a_missing_punch_escalates_at_48_h_from_its_detection_not_at_47_59_and_only_once()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        row.DetectedAtUtc.ShouldBe(Detected.ToDateTimeUtc());

        world.Now = Detected + Duration.FromHours(48) - Duration.FromMinutes(1);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).ShouldBeEmpty();
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBeNull();

        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);
        var escalated = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (escalated.Id, escalated.Status, escalated.EscalatedAtUtc, escalated.UpdatedAtUtc)
            .ShouldBe((row.Id, AttendanceVocabulary.Open, (DateTime?)world.Now.ToDateTimeUtc(), (DateTime?)world.Now.ToDateTimeUtc()));
        (await EscalatedAsync(database)).ShouldHaveSingleItem().ShouldBe(new Escalated(
            TestDatabase.TenantA.Value, row.Id, row.OccurrenceId!.Value, Ana.Value, "2027-03-10", (int)MissingPunchKind.ClockOut, Detected,
            (int)MissingPunchRecipient.Hr));

        // Later runs: the occurrence was escalated, so it is never published again.
        world.Now += Duration.FromMinutes(5);
        await DetectAsync(database, TestDatabase.TenantA);
        world.Now += Duration.FromDays(3);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).Count.ShouldBe(1);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe((Detected + Duration.FromHours(48)).ToDateTimeUtc());
    }

    [Fact]
    public async Task RN_025_with_3_days_of_the_tenant_a_missing_punch_does_not_escalate_at_48_h_and_does_at_72_h()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected, EscalationDays = 3 };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);

        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).ShouldBeEmpty();

        world.Now = Detected + Duration.FromHours(72) - Duration.FromMinutes(1);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).ShouldBeEmpty();

        world.Now = Detected + Duration.FromHours(72);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).ShouldHaveSingleItem().DetectedAt.ShouldBe(Detected);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe(world.Now.ToDateTimeUtc());
    }

    [Fact]
    public async Task RN_025_a_run_4_minutes_after_the_deadline_counts_it_from_the_detection_and_records_the_instant_of_the_run()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);

        // The runs are every 5 minutes: the one after the deadline escalates, and EscalatedAtUtc is when it did, never the deadline.
        world.Now = Detected + Duration.FromHours(48) + Duration.FromMinutes(4);
        await DetectAsync(database, TestDatabase.TenantA);

        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe(world.Now.ToDateTimeUtc());
        (await EscalatedAsync(database)).ShouldHaveSingleItem().DetectedAt.ShouldBe(Detected, "the base of the deadline, never the run");
    }

    [Fact]
    public async Task RN_025_while_the_switch_of_the_platform_is_off_nothing_escalates_and_nothing_is_published()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world, escalation: false);
        await RecalculateAsync(database, TestDatabase.TenantA);

        world.Now = Detected + Duration.FromDays(10);
        await DetectAsync(database, TestDatabase.TenantA);

        (await EscalatedAsync(database)).ShouldBeEmpty();
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (row.Status, row.EscalatedAtUtc).ShouldBe((AttendanceVocabulary.Open, (DateTime?)null));
    }

    [Fact]
    public async Task RN_025_a_missing_punch_whose_exit_arrived_before_the_run_is_resolved_by_the_revalidation_and_closes_without_a_notice()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);

        // The exit syncs late and its date has not been recalculated yet when the deadline passes: the run recalculates it first.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);

        (await EscalatedAsync(database)).ShouldBeEmpty();
        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (row.Status, row.UpdatedAtUtc, row.EscalatedAtUtc).ShouldBe((AttendanceVocabulary.ResolvedByPunch, (DateTime?)world.Now.ToDateTimeUtc(), (DateTime?)null));
    }

    [Fact]
    public async Task RN_025_two_runs_that_read_the_same_occurrence_publish_it_once()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Now = Detected + Duration.FromHours(48);

        // Both read the occurrence as due before either escalates it: the compare-and-set lets only the first one write and publish.
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var one = database.Services.CreateAsyncScope();
        await using var other = database.Services.CreateAsyncScope();
        var first = one.ServiceProvider.GetRequiredService<MissingPunchEscalator>();
        var second = other.ServiceProvider.GetRequiredService<MissingPunchEscalator>();
        var seenByFirst = (await first.ReadPageAsync(world.Now, null, Token)).Due.ShouldHaveSingleItem();
        var seenBySecond = (await second.ReadPageAsync(world.Now, null, Token)).Due.ShouldHaveSingleItem();
        seenBySecond.ShouldBe(seenByFirst);

        (await first.EscalateAsync(seenByFirst, Token)).ShouldBeTrue();
        world.Now += Duration.FromMinutes(1);
        (await second.EscalateAsync(seenBySecond, Token)).ShouldBeFalse();

        (await EscalatedAsync(database)).Count.ShouldBe(1);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe((Detected + Duration.FromHours(48)).ToDateTimeUtc());
    }

    [Fact]
    public async Task RN_025_concurrent_runs_of_the_detection_publish_each_occurrence_once()
    {
        // Two missing entries of one day, under READ_COMMITTED_SNAPSHOT as in Azure SQL (05 §11.3), and four runs at once.
        var evening = Guid.Parse("0199c000-0000-7000-8000-000000000105");
        var world = new WorkdayWorld { Punches = [Punch(ClockOut, PunchTypeCode.ClockOut, 12), Punch(evening, PunchTypeCode.ClockOut, 18)], Now = At(19, 0) };
        await using var database = await CreateAsync(world, readCommittedSnapshot: true);
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Now = At(19, 0) + Duration.FromHours(48);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => DetectAsync(database, TestDatabase.TenantA), Token)));
        var escalated = await EscalatedAsync(database);
        escalated.GroupBy(static message => message.OccurrenceId).ShouldAllBe(static group => group.Count() == 1, "never twice");

        // A run that lost a race (a deadlock, a conflict of its revalidation) left its occurrence to the next one.
        world.Now += Duration.FromMinutes(5);
        await DetectAsync(database, TestDatabase.TenantA);
        var rows = await RowsAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).Select(static message => message.OccurrenceId)
            .ShouldBe(rows.Select(static row => row.OccurrenceId!.Value), ignoreOrder: true);
        rows.ShouldAllBe(static row => row.EscalatedAtUtc != null);
    }

    [Fact]
    public async Task RN_025_a_move_keeps_the_detection_as_the_base_of_the_deadline_and_the_moved_row_keeps_the_escalation_of_its_occurrence()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var first = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        var occurrence = first.OccurrenceId!.Value;

        // A day later an earlier entry syncs and the row moves to it (RN-022): another row, written then, with the same occurrence and detection.
        var at845 = Guid.Parse("0199c000-0000-7000-8000-000000000111");
        world.Punches = [Entry(at845, 8, 45), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = Detected + Duration.FromHours(24);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var moved = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (moved.OccurrenceId, moved.DetectedAtUtc, moved.EscalatedAtUtc).ShouldBe(((Guid?)occurrence, first.DetectedAtUtc, (DateTime?)null));
        moved.Id.ShouldNotBe(first.Id);

        // At 48 h from the detection (not from the move) another earlier entry has synced: the revalidation moves the row again and the run escalates it.
        var at830 = Guid.Parse("0199c000-0000-7000-8000-000000000112");
        world.Punches = [Entry(at830, 8, 30), Entry(at845, 8, 45), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);
        var escalated = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        escalated.Id.ShouldNotBeOneOf(first.Id, moved.Id);
        (escalated.OccurrenceId, escalated.EscalatedAtUtc).ShouldBe(((Guid?)occurrence, (DateTime?)world.Now.ToDateTimeUtc()));
        (await EscalatedAsync(database)).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            message => message.MissingPunchId.ShouldBe(escalated.Id, "the row that carries the occurrence when it escalates"),
            message => (message.OccurrenceId, message.DetectedAt).ShouldBe((occurrence, Detected)));

        // Once more: the moved row keeps the escalation of its occurrence, so the next runs publish nothing.
        var at815 = Guid.Parse("0199c000-0000-7000-8000-000000000113");
        world.Punches = [Entry(at815, 8, 15), Entry(at830, 8, 30), Entry(at845, 8, 45), Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now += Duration.FromHours(1);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var last = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (last.OccurrenceId, last.EscalatedAtUtc).ShouldBe(((Guid?)occurrence, escalated.EscalatedAtUtc));
        world.Now += Duration.FromHours(1);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RN_025_two_missing_punches_of_the_same_type_and_day_are_two_occurrences_and_escalate_twice()
    {
        var evening = Guid.Parse("0199c000-0000-7000-8000-000000000105");
        var world = new WorkdayWorld { Punches = [Punch(ClockOut, PunchTypeCode.ClockOut, 12), Punch(evening, PunchTypeCode.ClockOut, 18)], Now = At(19, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        var rows = await RowsAsync(database, TestDatabase.TenantA);
        rows.Count.ShouldBe(2);

        world.Now = At(19, 0) + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);

        var escalated = await EscalatedAsync(database);
        escalated.Select(static message => (message.MissingPunchId, message.OccurrenceId, message.Kind))
            .ShouldBe(rows.Select(static row => (row.Id, row.OccurrenceId!.Value, (int)MissingPunchKind.ClockIn)), ignoreOrder: true);
        escalated.Select(static message => message.OccurrenceId).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    public async Task RN_025_a_missing_punch_that_opens_again_is_another_occurrence_and_escalates_again_from_its_new_detection()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);
        var first = (await EscalatedAsync(database)).ShouldHaveSingleItem();

        // Its exit syncs (resolved, the escalation stays as history), then no longer counts: the row opens again, detected then and not escalated.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = Detected + Duration.FromHours(49);
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        var reopenedAt = Detected + Duration.FromHours(50);
        world.Now = reopenedAt;
        await RecalculateAsync(database, TestDatabase.TenantA);
        var reopened = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (reopened.Status, reopened.DetectedAtUtc, reopened.EscalatedAtUtc).ShouldBe((AttendanceVocabulary.Open, reopenedAt.ToDateTimeUtc(), (DateTime?)null));
        reopened.OccurrenceId.ShouldNotBe(first.OccurrenceId);

        world.Now = reopenedAt + Duration.FromHours(48) - Duration.FromMinutes(1);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).Count.ShouldBe(1);

        world.Now = reopenedAt + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);
        var both = await EscalatedAsync(database);
        both.Count.ShouldBe(2);
        (both[1].MissingPunchId, both[1].OccurrenceId, both[1].DetectedAt).ShouldBe((first.MissingPunchId, reopened.OccurrenceId!.Value, reopenedAt));
    }

    [Fact]
    public async Task RN_025_a_row_the_previous_version_left_without_an_occurrence_waits_for_the_backfill_and_then_escalates_once()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        await ClearOccurrenceAsync(database, TestDatabase.TenantA);

        // While both versions run (06, "despliegue con versiones mezcladas"): a row without an occurrence is not escalated.
        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);
        (await EscalatedAsync(database)).ShouldBeEmpty();
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBeNull();

        // The migrator runs again and repeats the backfill (OccurrenceId = Id): the next run escalates it once, and never again.
        (await AttendanceModule.BackfillMissingPunchOccurrencesAsync(database.ConnectionString, [TestDatabase.TenantA], Token)).ShouldBe(1);
        world.Now += Duration.FromMinutes(5);
        await DetectAsync(database, TestDatabase.TenantA);
        world.Now += Duration.FromMinutes(5);
        await DetectAsync(database, TestDatabase.TenantA);

        var row = (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        row.OccurrenceId.ShouldBe(row.Id);
        (await EscalatedAsync(database)).ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            message => (message.MissingPunchId, message.OccurrenceId).ShouldBe((row.Id, row.Id)),
            message => message.DetectedAt.ShouldBe(Detected));
    }

    [Theory]
    [InlineData("in scope", MissingPunchRecipient.Manager)]
    [InlineData("arrived after the date", MissingPunchRecipient.Hr)]
    [InlineData("terminated", MissingPunchRecipient.Hr)]
    [InlineData("none", MissingPunchRecipient.Hr)]
    public async Task D63_the_escalation_goes_to_the_direct_manager_whose_scope_covers_the_date_of_the_workday_and_otherwise_to_HR(
        string managers,
        MissingPunchRecipient recipient)
    {
        var world = new WorkdayWorld
        {
            Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)],
            Now = Detected,
            Managers = managers switch
            {
                "in scope" => [new ManagerPeriod(Boss, new LocalDate(2020, 1, 1), null)],
                "arrived after the date" => [new ManagerPeriod(OtherBoss, new LocalDate(2020, 1, 1), Thursday), new ManagerPeriod(Boss, Thursday, null)],

                // A termination on Wednesday (its last day) ends the assignments of the worker on Thursday: no manager when it escalates, and still the
                // workday of Wednesday, which escalates (to HR), never skipped.
                "terminated" => [new ManagerPeriod(Boss, new LocalDate(2020, 1, 1), Thursday)],
                _ => [],
            },
        };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);

        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantA);

        (await EscalatedAsync(database)).ShouldHaveSingleItem().Recipient.ShouldBe((int)recipient);
    }

    [Fact]
    [Trait("SEC", "SEC-002")]
    public async Task SEC_002_each_tenant_escalates_only_its_own_missing_punches()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = Detected };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        world.Now = Detected + Duration.FromHours(1);
        await RecalculateAsync(database, TestDatabase.TenantB);

        // At 48 h the row of tenant A is due and the one of B is not: the run of B neither sees nor touches the one of A.
        world.Now = Detected + Duration.FromHours(48);
        await DetectAsync(database, TestDatabase.TenantB);
        (await EscalatedAsync(database)).ShouldBeEmpty();
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBeNull();

        await DetectAsync(database, TestDatabase.TenantA);
        world.Now = Detected + Duration.FromHours(49);
        await DetectAsync(database, TestDatabase.TenantB);
        await DetectAsync(database, TestDatabase.TenantA);

        var escalated = await EscalatedAsync(database);
        escalated.Select(static message => message.Tenant).ShouldBe([TestDatabase.TenantA.Value, TestDatabase.TenantB.Value]);
        escalated[0].MissingPunchId.ShouldBe((await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().Id);
        escalated[1].MissingPunchId.ShouldBe((await RowsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().Id);
        (await RowsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe((Detected + Duration.FromHours(48)).ToDateTimeUtc());
        (await RowsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem().EscalatedAtUtc.ShouldBe((Detected + Duration.FromHours(49)).ToDateTimeUtc());
    }

    /// <summary>The worker with Attendance and its detection job, the outbox, and the switch of the platform on unless the test turns it off.</summary>
    private Task<TestDatabase> CreateAsync(WorkdayWorld world, bool escalation = true, bool readCommittedSnapshot = false) =>
        TestDatabase.CreateAsync(sql, withAttendance: true, withOutbox: true, readCommittedSnapshot: readCommittedSnapshot, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddUnusedHangfire();
            services.AddSingleton<IWorkdayRecalculationJobs>(new RecordingJobs());
            services.AddAttendanceModule();
            services.AddUnusedWorkdayReadServices();
            services.AddAttendanceWorker();
            services.AddOutboxDispatcher();
            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA, TestDatabase.TenantB));
            if (escalation)
            {
                // As an operator sets it in the App Settings of the worker (Attendance__MissingPunchEscalation__Enabled=true).
                services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?> { ["Attendance:MissingPunchEscalation:Enabled"] = "true" })
                    .Build());
            }

            world.Register(services);
        });

    /// <summary>An entry of Wednesday at the time given, received then.</summary>
    private static PunchInForce Entry(Guid id, int hour, int minute) => new(id, PunchTypeCode.ClockIn, At(hour, minute), At(hour, minute), PunchStatusCode.Valid, false, false, null);

    private static async Task RecalculateAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<Jornada.Application.IDispatcher>()
            .Send(new RecalculateWorkdayCommand(Ana, Wednesday, "PunchRecorded"), Token);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
    }

    /// <summary>A run of <c>MissingPunchDetectionJob</c> of the tenant, inside its tenant, as Hangfire runs it.</summary>
    private static async Task DetectAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MissingPunchDetectionJob>().RunAsync(tenant, Token);
    }

    private static async Task<List<MissingPunchRecord>> RowsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().MissingPunches.AsNoTracking().OrderBy(static row => row.Id).ToListAsync(Token);
    }

    /// <summary>What the code of the previous version leaves on a row it writes: no occurrence.</summary>
    private static async Task ClearOccurrenceAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = new SqlCommand("UPDATE att.MissingPunch SET OccurrenceId = NULL;", connection);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>
    /// Each <see cref="MissingPunchEscalatedV1"/> in the outbox, in the order it was added, with its tenant: its payload has exactly the seven fields of 07
    /// §5.2, identifiers, a date, a kind, an instant and a category; no personal data.
    /// </summary>
    private static async Task<List<Escalated>> EscalatedAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        var messages = await context.Messages.AsNoTracking().Where(static m => m.Type == nameof(MissingPunchEscalatedV1)).OrderBy(static m => m.Id).ToListAsync(Token);
        return [.. messages.Select(static message =>
        {
            using var payload = JsonDocument.Parse(message.PayloadJson);
            var root = payload.RootElement;
            root.EnumerateObject().Select(static property => property.Name).ShouldBe(
                ["missingPunchId", "occurrenceId", "employeeId", "workdayDate", "kind", "detectedAt", "recipient"], ignoreOrder: true);
            return new Escalated(
                message.TenantId,
                root.GetProperty("missingPunchId").GetGuid(),
                root.GetProperty("occurrenceId").GetGuid(),
                root.GetProperty("employeeId").GetGuid(),
                root.GetProperty("workdayDate").GetString()!,
                root.GetProperty("kind").GetInt32(),
                InstantPattern.ExtendedIso.Parse(root.GetProperty("detectedAt").GetString()!).GetValueOrThrow(),
                root.GetProperty("recipient").GetInt32());
        })];
    }

    /// <summary>A <see cref="MissingPunchEscalatedV1"/> as the outbox keeps it.</summary>
    private sealed record Escalated(
        Guid Tenant, Guid MissingPunchId, Guid OccurrenceId, Guid EmployeeId, string WorkdayDate, int Kind, Instant DetectedAt, int Recipient);

    /// <summary>The jobs of the recalculation the detection asks for: none runs.</summary>
    private sealed class RecordingJobs : IWorkdayRecalculationJobs
    {
        public void Enqueue(TenantId tenant)
        {
        }

        public void Schedule(TenantId tenant, Instant at)
        {
        }
    }
}
