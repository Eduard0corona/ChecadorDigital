using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;
using Jornada.Application;
using Jornada.Infrastructure.Jobs;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Reporting;
using Jornada.Modules.Reporting.DailyFacts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>DailyFactReconciliationJob</c> (04 §2.7 step 6; BLK-F1-017 part 17f-3) over SQL Server: the nightly sweep of <c>d−7..d+1</c> (S8, BLK-F1-032 part
/// 32b-3) writes the row of a date whose <c>WorkdayRecalculatedV1</c> did not arrive, the dense rows of the dates without workdays (04 S-01), rewrites a
/// row that does not say what its attendance says (a row written before the columns of part 32b-3 among them) and deletes the rows of dates without
/// relation, counting each kind; a second run finds nothing; each tenant reconciles only its own rows (SEC-002); <c>d</c> is the date of now in the zone of
/// the tenant; the recurring job runs every hour and enqueues the reconciliation of each tenant in operation whose 02:00 just passed; and Organization
/// gives the workers whose labour relation touches the dates.
/// </summary>
public sealed class DailyFactReconciliationTests(SqlServerFixture sql)
{
    private static readonly DateInterval Week = new(Wednesday.PlusDays(-DailyFactReconciliationJob.DaysBack), Wednesday);

    private static readonly DateOnly Date = Wednesday.ToDateOnly();

    private static readonly DateOnly Sunday = Wednesday.PlusDays(-3).ToDateOnly();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_031_the_nightly_reconciliation_writes_what_the_events_missed_rewrites_what_differs_and_deletes_what_has_no_relation()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        await using var database = await CreateAsync(world);

        // The workday of Wednesday was recalculated, but its WorkdayRecalculatedV1 never reached Reporting: its row is missing, and the seven dates
        // before it, without workdays, have their dense rows (not discrepancies: no event writes them).
        await RecalculateAsync(database, TestDatabase.TenantA);
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(Missing: 1, Stale: 0, Orphan: 0, Dense: 7, Raced: 0));
        var facts = await FactsAsync(database, TestDatabase.TenantA);
        facts.Select(static fact => fact.WorkdayDate).ShouldBe([.. Week.Select(static date => date.ToDateOnly())]);
        facts.ShouldAllBe(fact => fact.EmployeeId == Ana && fact.FactVersion == 1 && fact.UpdatedAtUtc == At(20, 0).ToDateTimeUtc()
            && fact.DayKind == "Workday" && fact.ScheduledMinutes == 480 && fact.WorkSiteId == Site);
        var wednesday = facts[^1];
        (wednesday.WorkdayCount, wednesday.GrossMinutes, wednesday.EffectiveMinutes, wednesday.WorkdayType).ShouldBe((1, 540, 480, "Day"));
        (wednesday.PunchCount, wednesday.PunchValidCount, wednesday.PunchUnderReviewCount).ShouldBe(((int?)2, (int?)2, (int?)0), "its two punches (part 32b-3)");
        facts.Take(7).ShouldAllBe(fact => fact.WorkdayCount == 0 && fact.GrossMinutes == 0 && fact.WorkdayType == null && fact.PunchCount == 0);

        // Run again: everything already says what the attendance says, so nothing is written.
        world.Now = At(21, 0);
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(0, 0, 0, 0, 0));
        (await FactsAsync(database, TestDatabase.TenantA)).ShouldAllBe(fact => fact.FactVersion == 1 && fact.UpdatedAtUtc == At(20, 0).ToDateTimeUtc());

        // A row that lies about its minutes, and the row of a worker without relation on its date: the first is rewritten with the next version, the
        // second goes away.
        var stranger = EmployeeId.From(Guid.CreateVersion7());
        await TamperAsync(database, TestDatabase.TenantA, stranger);
        world.Now = At(22, 0);
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(Missing: 0, Stale: 1, Orphan: 1, Dense: 0, Raced: 0));
        facts = await FactsAsync(database, TestDatabase.TenantA);
        facts.ShouldAllBe(fact => fact.EmployeeId == Ana);
        var repaired = facts.Single(static fact => fact.WorkdayDate == Date);
        (repaired.FactVersion, repaired.UpdatedAtUtc, repaired.GrossMinutes).ShouldBe((2, At(22, 0).ToDateTimeUtc(), 540));

        // She is no longer placed on any date of the range: all of her rows go away.
        world.Placed = false;
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(Missing: 0, Stale: 0, Orphan: 8, Dense: 0, Raced: 0));
        (await FactsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SEC_002_the_reconciliation_of_a_tenant_neither_sees_nor_touches_the_rows_or_the_workdays_of_another()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);

        // The same worker in another tenant, without workdays there: only dense rows (were it to read the workday of the first one, it would count it
        // as missing).
        (await ReconcileAsync(database, TestDatabase.TenantB)).ShouldBe(new DailyFactReconciliation(Missing: 0, Stale: 0, Orphan: 0, Dense: 8, Raced: 0));

        // The first one still lacks the row of Wednesday and its dense rows (were it to read the rows of the other, it would find them stale instead).
        world.Now = At(21, 0);
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(Missing: 1, Stale: 0, Orphan: 0, Dense: 7, Raced: 0));
        var other = await FactsAsync(database, TestDatabase.TenantB);
        other.Count.ShouldBe(8);
        other.ShouldAllBe(fact => fact.TenantId == TestDatabase.TenantB && fact.FactVersion == 1 && fact.WorkdayCount == 0
            && fact.UpdatedAtUtc == At(20, 0).ToDateTimeUtc());

        // Unplaced, each tenant deletes only its own rows.
        world.Placed = false;
        (await ReconcileAsync(database, TestDatabase.TenantB)).ShouldBe(new DailyFactReconciliation(0, 0, Orphan: 8, 0, 0));
        (await FactsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        (await FactsAsync(database, TestDatabase.TenantA)).Count.ShouldBe(8);
    }

    [Fact]
    public async Task RN_031_a_delivery_during_a_run_waits_for_the_worker_and_then_writes_the_attendance_of_its_moment()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        RacingAttendanceQueries.Race race = null!;
        await using var database = await CreateAsync(world, services => race = RacingAttendanceQueries.Register(services));
        await RecalculateAsync(database, TestDatabase.TenantA);
        await ReconcileAsync(database, TestDatabase.TenantA);

        // An exit at 17:00 is recalculated, but its delivery is late; the run reads that attendance and, before it writes, the exit goes back to 18:00, the
        // attendance the row already has, and that recalculation is delivered: it would change nothing, so only the lock of the run can make it wait.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 17)];
        await RecalculateAsync(database, TestDatabase.TenantA);
        Task delivery = Task.CompletedTask;
        race.Arm(async () =>
        {
            world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
            world.Now = At(21, 0);
            await RecalculateAsync(database, TestDatabase.TenantA);
            delivery = Task.Run(
                () => DailyFactDelivery.DeliverAsync(database.Services, TestDatabase.TenantA, new WorkdayRecalculatedV1(Ana, Wednesday, 3, WorkdayStates.None), Token),
                Token);
            (await Task.WhenAny(delivery, Task.Delay(TimeSpan.FromSeconds(1), Token))).ShouldNotBe(delivery, "the rows of the worker are held by the run");
        });

        // The run writes the exit at 17:00 and commits; the delivery then reads that row and the attendance of now, and writes the exit at 18:00 again with
        // the next version. The next run finds nothing to repair.
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(0, Stale: 1, 0, 0, Raced: 0));
        await delivery;
        var wednesday = (await FactsAsync(database, TestDatabase.TenantA)).Single(static fact => fact.WorkdayDate == Date);
        (wednesday.FactVersion, wednesday.GrossMinutes, wednesday.UpdatedAtUtc).ShouldBe((3, 540, At(21, 0).ToDateTimeUtc()));
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(0, 0, 0, 0, 0));
    }

    [Fact]
    public async Task RN_031_a_run_reconciles_the_nine_dates_from_d_minus_7_to_d_plus_1_in_the_zone_of_the_tenant_and_counts_what_it_repaired()
    {
        // 23:30 of Wednesday in Mexico City is already 00:30 of Thursday in Cancún and 05:30 of Thursday in UTC.
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(23, 30) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        using var discrepancies = new MetricCollector<long>(JornadaTelemetry.Meter, "daily_fact.discrepancies");
        using var dense = new MetricCollector<long>(JornadaTelemetry.Meter, "daily_fact.dense_rows");

        // In Mexico City d is Wednesday, so the range ends on Thursday: its row exists before the day starts, for the board of the morning (S8, part
        // 32b-3); in Cancún d is Thursday, so it ends on Friday (one dense row more; the first date is no longer in the range).
        var thursday = Wednesday.PlusDays(1);
        await RunAsync(database, "America/Mexico_City");
        var facts = await FactsAsync(database, TestDatabase.TenantA);
        facts.Select(static fact => fact.WorkdayDate).ShouldBe([.. Week.Select(static date => date.ToDateOnly()), thursday.ToDateOnly()]);
        var ahead = facts[^1];
        ahead.ShouldSatisfyAllConditions(
            () => (ahead.FactVersion, ahead.WorkdayCount, ahead.DayKind, ahead.ScheduledMinutes).ShouldBe((1, 0, "Workday", 480)),
            () => (ahead.ScheduleKind, ahead.ScheduleTemplateId, ahead.ShiftStartLocalMinute).ShouldBe(("Fixed", (Guid?)ScheduleTemplate, (int?)540)),
            () => (ahead.ExpectedStartUtc, ahead.ExpectedStartLocalMinute, ahead.RegistrationGraceMinutes)
                .ShouldBe(((DateTime?)(At(9, 0) + Duration.FromDays(1)).ToDateTimeUtc(), (int?)540, (int?)7)),
            () => (ahead.AgreementStatus, ahead.AgreementVersion, ahead.NoAgreement).ShouldBe(("WithoutAgreement", (int?)null, (bool?)false)),
            () => (ahead.PunchCount, ahead.PunchValidCount).ShouldBe(((int?)0, (int?)0), "no punch yet"));

        await RunAsync(database, "America/Cancun");
        (await FactsAsync(database, TestDatabase.TenantA)).Select(static fact => fact.WorkdayDate)
            .ShouldBe([.. Week.Select(static date => date.ToDateOnly()), thursday.ToDateOnly(), thursday.PlusDays(1).ToDateOnly()]);

        // A zone that the database of zones does not know is read as the default zone of plat.Tenant: nothing left to repair.
        await RunAsync(database, "Mars/Olympus_Mons");

        discrepancies.GetMeasurementSnapshot().Select(static measurement => (measurement.Tags[JornadaTelemetry.Tags.Status], measurement.Value)).ShouldBe([
            ("missing", 1L), ("stale", 0L), ("orphan", 0L), ("missing", 0L), ("stale", 0L), ("orphan", 0L), ("missing", 0L), ("stale", 0L), ("orphan", 0L),
        ]);
        dense.GetMeasurementSnapshot().Select(static measurement => measurement.Value).ShouldBe([8L, 1L, 0L]);
    }

    [Fact]
    public async Task S18_a_row_written_before_the_new_columns_is_filled_by_the_next_run_once()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA);
        await ReconcileAsync(database, TestDatabase.TenantA);

        // The rows as the code of the previous version left them (part 32b-3 has no backfill, S18): without any of the new columns. The next run finds
        // them stale and fills them with the next version; the one after that finds nothing.
        await ForgetNewColumnsAsync(database, TestDatabase.TenantA);
        world.Now = At(21, 0);
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(Missing: 0, Stale: 8, Orphan: 0, Dense: 0, Raced: 0));
        var facts = await FactsAsync(database, TestDatabase.TenantA);
        facts.ShouldAllBe(fact => fact.FactVersion == 2 && fact.ScheduleKind == "Fixed" && fact.AgreementStatus == "WithoutAgreement"
            && fact.NoAgreement != null && fact.PunchCount != null && fact.ExpectedStartUtc != null);
        (facts[^1].PunchCount, facts[^1].NoAgreement).ShouldBe(((int?)2, (bool?)true), "Wednesday: her two punches, in a workday without agreement");

        world.Now = At(22, 0);
        (await ReconcileAsync(database, TestDatabase.TenantA)).ShouldBe(new DailyFactReconciliation(0, 0, 0, 0, 0));
    }

    [Theory]
    [InlineData("America/Mexico_City", "2027-03-10T08:00:00Z", true)]
    [InlineData("America/Mexico_City", "2027-03-10T08:59:59Z", true)]
    [InlineData("America/Mexico_City", "2027-03-10T07:59:59Z", false)]
    [InlineData("America/Mexico_City", "2027-03-10T09:00:00Z", false)]
    [InlineData("America/Cancun", "2027-03-10T07:00:00Z", true)]
    [InlineData("America/Cancun", "2027-03-10T08:00:00Z", false)]
    [InlineData("America/Tijuana", "2027-03-10T10:00:00Z", true)]
    [InlineData("America/Tijuana", "2027-03-14T09:00:00Z", false)]
    [InlineData("America/Tijuana", "2027-03-14T10:00:00Z", true)]
    [InlineData("America/Tijuana", "2027-11-07T10:00:00Z", true)]
    [InlineData("America/Tijuana", "2027-11-07T09:00:00Z", false)]
    [InlineData("Mars/Olympus_Mons", "2027-03-10T08:00:00Z", true)]
    public void The_reconciliation_of_a_tenant_is_due_in_the_hour_from_02_00_of_its_zone_or_from_the_end_of_the_gap_that_skips_it(
        string zone, string utc, bool due)
    {
        // Tijuana: 2027-03-14 jumps from 02:00 to 03:00 (03:00 PDT is 10:00 UTC), and 2027-11-07 repeats 01:00 (02:00 PST is 10:00 UTC).
        var now = NodaTime.Text.InstantPattern.ExtendedIso.Parse(utc).GetValueOrThrow();

        DailyFactReconciliationFanOut.IsDue(zone, now).ShouldBe(due);
    }

    [Fact]
    public async Task The_recurring_job_enqueues_in_the_queue_recalc_the_reconciliation_of_each_tenant_in_operation_whose_02_00_just_passed()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, configure: static services => services.AddLogging().AddPlatformModule());
        Guid[] tenants = [.. Enumerable.Range(1, 7).Select(static n => Guid.Parse($"0199c000-0000-7000-8000-00000000171{n}"))];
        string[] statuses = ["Trial", "Active", "Grace", "Suspended", "Cancelled", "Offboarding", "Purged"];
        string[] zones = ["America/Mexico_City", "America/Mexico_City", "America/Cancun", "America/Mexico_City", "America/Mexico_City", "America/Mexico_City",
            "America/Mexico_City"];
        foreach (var (tenant, (status, zone)) in tenants.Zip(statuses.Zip(zones)))
        {
            await TestDatabase.AddTenantAsync(database.ConnectionString, tenant, status);
            await SetStatusAsync(database.ConnectionString, tenant, status, zone);
        }

        // 08:00 UTC is 02:00 in Mexico City (the first two in operation) and 03:00 in Cancún; 07:00 UTC is 02:00 in Cancún.
        var client = new RecordingClient();
        await FanOutAsync(database, client, Instant.FromUtc(2027, 3, 10, 8, 0));
        client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name)).Distinct().ShouldBe([
            (typeof(DailyFactReconciliationJob), nameof(DailyFactReconciliationJob.RunAsync), JornadaQueues.Recalc, EnqueuedState.StateName),
        ]);
        client.Created.Select(static created => (created.Job.Args[0], created.Job.Args[1])).ShouldBe([
            (TenantId.From(tenants[0]), "America/Mexico_City"), (TenantId.From(tenants[1]), "America/Mexico_City"),
        ]);

        client.Created.Clear();
        await FanOutAsync(database, client, Instant.FromUtc(2027, 3, 10, 7, 0));
        client.Created.Select(static created => (created.Job.Args[0], created.Job.Args[1])).ShouldBe([(TenantId.From(tenants[2]), "America/Cancun")]);

        client.Created.Clear();
        await FanOutAsync(database, client, Instant.FromUtc(2027, 3, 10, 9, 0));
        client.Created.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_worker_registers_the_recurring_job_every_hour_on_the_hour_in_utc_in_the_queue_recalc()
    {
        var services = new ServiceCollection();
        services.AddReportingWorker();
        services.Where(static service => service.ServiceType == typeof(IHostedService)).Select(static service => service.ImplementationType)
            .ShouldBe([typeof(DailyFactReconciliationSchedule)]);

        await using var database = await TestDatabase.CreateAsync(sql, withJobs: true, configure: static services => services.AddLogging().AddJornadaJobs());
        var schedule = ActivatorUtilities.CreateInstance<DailyFactReconciliationSchedule>(database.Services);
        await schedule.StartAsync(Token);
        await schedule.StartAsync(Token);

        using var connection = database.Services.GetRequiredService<JobStorage>().GetConnection();
        var recurring = connection.GetRecurringJobs([DailyFactReconciliationSchedule.RecurringJobId]).ShouldHaveSingleItem("every start registers the same job");
        (recurring.Cron, recurring.TimeZoneId, recurring.Job.Queue).ShouldBe(("0 * * * *", "Etc/UTC", JornadaQueues.Recalc));
        (recurring.Job.Type, recurring.Job.Method.Name).ShouldBe((typeof(DailyFactReconciliationFanOut), nameof(DailyFactReconciliationFanOut.RunAsync)));
    }

    [Fact]
    public async Task RN_031_the_workers_in_force_on_some_dates_are_those_whose_labour_relation_touches_them_each_once_and_only_of_the_tenant()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, configure: static services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddPlatformModule();
            services.AddOrganizationModule();

            // The handlers of the module audit and encrypt: the services of the host, with the local keys of Development.
            services.AddComplianceModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
        });

        // From 2027-03-03 to 2027-03-10: a relation without end, a transfer to another employer in the middle (two rows), a termination on the first date
        // and a hire on the last one are in force; a termination the day before and a hire the day after are not.
        var inForce = await EmploymentsAsync(database, TestDatabase.TenantA, [
            ("2026-01-01", null), ("2026-01-01", "2027-03-05"), ("2027-03-06", null), ("2026-06-01", "2027-03-03"), ("2027-03-10", null),
            ("2026-06-01", "2027-03-02"), ("2027-03-11", null),
        ]);
        var otherTenant = await EmploymentsAsync(database, TestDatabase.TenantB, [("2026-01-01", null)]);

        IReadOnlyList<EmployeeId> found;
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            found = await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().ListEmployeesInForceAsync(Week, Token);
        }

        // Rows 0, 1 and 2 (the last two of one worker), 3 and 4.
        found.ShouldBe([inForce[0], inForce[1], inForce[3], inForce[4]], ignoreOrder: true);
        found.ShouldNotContain(otherTenant[0]);
    }

    private Task<TestDatabase> CreateAsync(WorkdayWorld world, Action<IServiceCollection>? configure = null) => TestDatabase.CreateAsync(
        sql, withAttendance: true, withReporting: true, withOutbox: true, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddAttendanceModule();
            services.AddReportingModule();
            services.AddUnusedExportServices();
            services.AddUnusedHangfire();
            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA));
            services.AddReportingWorker();
            world.Register(services);
            configure?.Invoke(services);
        });

    private static async Task RecalculateAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, "PunchRecorded"), Token);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
    }

    private static async Task<DailyFactReconciliation> ReconcileAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DailyFactReconciliationJob>().ReconcileAsync(Week, Token);
    }

    /// <summary>Changes the minutes of the row of Wednesday by hand (its version stays) and copies the row of Sunday to a worker without relation.</summary>
    private static async Task TamperAsync(TestDatabase database, TenantId tenant, EmployeeId stranger)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var wednesday = await context.DailyEmployeeFacts.SingleAsync(static row => row.WorkdayDate == Date, Token);
        wednesday.GrossMinutes = 600;
        var copy = await context.DailyEmployeeFacts.AsNoTracking().SingleAsync(static row => row.WorkdayDate == Sunday, Token);
        copy.EmployeeId = stranger;
        context.DailyEmployeeFacts.Add(copy);
        await context.SaveChangesAsync(Token);
    }

    /// <summary>Leaves every column of part 32b-3 null in every row of the tenant, their versions as they are: the rows written before the migration.</summary>
    private static async Task ForgetNewColumnsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        foreach (var fact in await context.DailyEmployeeFacts.ToListAsync(Token))
        {
            (fact.ManagerEmployeeId, fact.ScheduleKind, fact.ScheduleTemplateId, fact.ShiftStartLocalMinute) = (null, null, null, null);
            (fact.ExpectedStartUtc, fact.ExpectedStartLocalMinute, fact.RegistrationGraceMinutes) = (null, null, null);
            (fact.AgreementStatus, fact.AgreementVersion, fact.NoAgreement) = (null, null, null);
            (fact.PunchCount, fact.PunchValidCount, fact.PunchUnderReviewCount) = (null, null, null);
            (fact.PunchInitialUnderReviewCount, fact.PunchInvalidatedCount, fact.PunchByCorrectionCount) = (null, null, null);
        }

        await context.SaveChangesAsync(Token);
    }

    private static async Task<List<DailyEmployeeFact>> FactsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().DailyEmployeeFacts.AsNoTracking()
            .OrderBy(static row => row.EmployeeId).ThenBy(static row => row.WorkdayDate)
            .ToListAsync(Token);
    }

    /// <summary>
    /// One employer of the tenant and one worker per period of <paramref name="periods"/> (its hire date and its termination date), except that the second
    /// and third periods are two rows of one worker, with two employers.
    /// </summary>
    private static async Task<EmployeeId[]> EmploymentsAsync(TestDatabase database, TenantId tenant, (string Hire, string? Termination)[] periods)
    {
        var employees = periods.Select(static _ => Guid.CreateVersion7()).ToArray();
        if (employees.Length > 2)
        {
            employees[2] = employees[1];
        }

        var alfa = Guid.CreateVersion7();
        var beta = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
                VALUES (@alfa, @tenant, N'Alfa', @rfcA, 'Moral', 'Federal', N'{}', 'Active'), (@beta, @tenant, N'Beta', @rfcB, 'Moral', 'Federal', N'{}', 'Active');
                """;
            var suffix = Guid.NewGuid().ToString("N").ToUpperInvariant();
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@alfa", alfa);
            command.Parameters.AddWithValue("@beta", beta);
            command.Parameters.AddWithValue("@rfcA", "ALF990101" + suffix[..3]);
            command.Parameters.AddWithValue("@rfcB", "BET990101" + suffix[3..6]);
            await command.ExecuteNonQueryAsync(Token);
        }

        foreach (var employee in employees.Distinct())
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                VALUES (@id, @tenant, N'Persona', N'De prueba', N'Persona', 1, 0, 'Active');
                """;
            command.Parameters.AddWithValue("@id", employee);
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            await command.ExecuteNonQueryAsync(Token);
        }

        for (var index = 0; index < periods.Length; index++)
        {
            var (hire, termination) = periods[index];
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
                VALUES (NEWID(), @tenant, @employee, @employer, @number, @hire, @hire, @termination, @reason, 0, 'Weekly');
                """;
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@employee", employees[index]);
            command.Parameters.AddWithValue("@employer", index == 2 ? beta : alfa);
            command.Parameters.AddWithValue("@number", $"E-{index:000}");
            command.Parameters.AddWithValue("@hire", DateOnly.Parse(hire, System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@termination", termination is null ? DBNull.Value : DateOnly.Parse(termination, System.Globalization.CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("@reason", termination is null ? DBNull.Value : "EmployerTransfer");
            await command.ExecuteNonQueryAsync(Token);
        }

        return [.. employees.Select(EmployeeId.From)];
    }

    private static async Task RunAsync(TestDatabase database, string zone)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = database.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DailyFactReconciliationJob>().RunAsync(TestDatabase.TenantA, zone, Token);
    }

    private static async Task FanOutAsync(TestDatabase database, RecordingClient client, Instant now)
    {
        await using var scope = database.Services.CreateAsyncScope();
        await ActivatorUtilities.CreateInstance<DailyFactReconciliationFanOut>(scope.ServiceProvider, client, new FieldEncryptionTests.MutableClock(now)).RunAsync(Token);
    }

    private static async Task SetStatusAsync(string connectionString, Guid tenant, string status, string zone)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE plat.Tenant SET Status = @status, DefaultTimeZone = @zone WHERE Id = @id;";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@zone", zone);
        command.Parameters.AddWithValue("@id", tenant);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    /// <summary>The jobs the recurring job created, and their state.</summary>
    private sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }
}
