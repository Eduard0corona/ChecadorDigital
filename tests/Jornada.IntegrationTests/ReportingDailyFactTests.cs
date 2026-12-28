using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Contracts;
using Jornada.Modules.Attendance.Contracts.IntegrationEvents;
using Jornada.Modules.Attendance.Persistence;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Compliance.Contracts;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.Modules.Reporting;
using Jornada.Modules.Reporting.DailyFacts;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Scheduling.Contracts.Workdays;
using Jornada.Modules.TimeTracking.Contracts;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.WorkdayWorld;
using MetricSets = Jornada.Modules.Reporting.Domain.Metrics.MetricSets;
using WorkedTimeMetrics = Jornada.Modules.Reporting.Domain.Metrics.WorkedTimeMetrics;

namespace Jornada.IntegrationTests;

/// <summary>
/// The daily fact of each worker from the attendance of its date (05 §11.1, 06 ENT-DailyEmployeeFact; BLK-F1-017 part 17f-2) over SQL Server: Attendance
/// gives the attendance of a range of dates (<see cref="IAttendanceQueries"/>) and the consumer of <see cref="WorkdayRecalculatedV1"/> in Reporting rebuilds
/// the row of the date of each event, delivered as the worker reads it from the outbox; each tenant sees and writes only its own rows (SEC-002).
/// </summary>
public sealed class ReportingDailyFactTests(SqlServerFixture sql)
{
    private static readonly DateOnly Date = new(2027, 3, 10);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_031_the_daily_fact_of_a_date_is_rebuilt_from_its_attendance_and_takes_a_new_version_only_when_it_changes()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        await using var database = await CreateAsync(world);

        // 09:00 to 18:00 without punching the meal (RN-026): the row of the date, from version 1.
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var workday = (await WorkdaysAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        var fact = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        fact.ShouldSatisfyAllConditions(
            () => (fact.EmployeeId, fact.WorkdayDate, fact.FactVersion).ShouldBe((Ana, Date, 1)),
            () => fact.UpdatedAtUtc.ShouldBe(At(20, 0).ToDateTimeUtc()),
            () => (fact.EmployerId, fact.WorkSiteId, fact.DepartmentId).ShouldBe((Employer, Site, (Guid?)Department)),
            () => (fact.DayKind, fact.IsHoliday, fact.DesignatedToWork).ShouldBe(("Workday", false, false)),
            () => (fact.ReferenceTimeZone, fact.EffectiveWorkMode, fact.ScheduledMinutes).ShouldBe(("America/Mexico_City", "OnSite", 480)),
            () => (fact.CalculationVersion, fact.RuleSetVersion).ShouldBe(((int?)workday.CalculationVersion, workday.RuleSetVersion)),
            () => (fact.WorkdayType, fact.ActualWorkdayType).ShouldBe(("Day", "Day")),
            () => (fact.GrossMinutes, fact.ComputableBreakMinutes, fact.NonComputableBreakMinutes, fact.EarlyArrivalExcludedMinutes).ShouldBe((540, 0, 60, 0)),
            () => (fact.EffectiveMinutes, fact.ProvisionalMinutes, fact.DisputedMinutes).ShouldBe((480, 0, 0)),
            () => (fact.IsOpen, fact.IsIncomplete, fact.IsProvisional, fact.IsCorrected, fact.IsDisputed, fact.IsPostClose)
                .ShouldBe((false, false, false, false, false, false)),
            () => (fact.WorkdayCount, fact.MissingPunchOpenCount).ShouldBe((1, 0)));

        // The same event again, later: nothing changes, so nothing is written (not even the instant).
        world.Now = At(21, 0);
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var same = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (same.FactVersion, same.UpdatedAtUtc).ShouldBe((1, At(20, 0).ToDateTimeUtc()));

        // A later exit: the next version, with the minutes of now and its instant.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 19)];
        world.Now = At(22, 0);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var later = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (later.FactVersion, later.UpdatedAtUtc, later.GrossMinutes, later.EffectiveMinutes).ShouldBe((2, At(22, 0).ToDateTimeUtc(), 600, 540));

        // Without its exit after its deadline (RN-025): the workday is incomplete, without estimated hours, and its missing punch stands.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)];
        world.Now = At(23, 0);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var incomplete = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        incomplete.ShouldSatisfyAllConditions(
            () => incomplete.FactVersion.ShouldBe(3),
            () => (incomplete.IsOpen, incomplete.IsIncomplete).ShouldBe((false, true)),
            () => incomplete.EffectiveMinutes.ShouldBe(0),
            () => (incomplete.WorkdayCount, incomplete.MissingPunchOpenCount).ShouldBe((1, 1)));

        // Every punch annulled while she is still placed: the date keeps its dense row without workdays (04 S-01), with the calendar of the day.
        world.Punches = [];
        world.Now = At(23, 30);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var empty = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        empty.ShouldSatisfyAllConditions(
            () => (empty.FactVersion, empty.WorkdayCount, empty.MissingPunchOpenCount).ShouldBe((4, 0, 0)),
            () => (empty.CalculationVersion, empty.RuleSetVersion, empty.WorkdayType, empty.ActualWorkdayType).ShouldBe(((int?)null, (string?)null, (string?)null, (string?)null)),
            () => (empty.GrossMinutes, empty.EffectiveMinutes, empty.IsIncomplete).ShouldBe((0, 0, false)),
            () => (empty.DayKind, empty.ScheduledMinutes, empty.WorkSiteId).ShouldBe(("Workday", 480, Site)));

        // She is no longer placed on the date: its row goes away, and another delivery finds nothing to delete.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
        world.Placed = false;
        await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        (await FactsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
        await DeliverLastAsync(database, TestDatabase.TenantA);
        (await FactsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_031_a_delivery_of_a_date_waits_for_the_one_that_holds_its_row_and_then_writes_the_attendance_of_its_moment()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        RacingAttendanceQueries.Race race = null!;
        await using var database = await CreateAsync(world, services => race = RacingAttendanceQueries.Register(services));
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded");
        await DeliverLastAsync(database, TestDatabase.TenantA);

        // An exit at 17:00 is recalculated, and its delivery reads that attendance; before it writes, the exit goes back to 18:00, the attendance the row
        // already has, and that recalculation is delivered: the second delivery would change nothing, so only the lock of the first can make it wait.
        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 17)];
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
        Task second = Task.CompletedTask;
        race.Arm(async () =>
        {
            world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
            world.Now = At(21, 0);
            await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
            second = Task.Run(() => DeliverLastAsync(database, TestDatabase.TenantA), Token);
            (await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(1), Token))).ShouldNotBe(second, "the row of the date is held by the first delivery");
        });

        // The first delivery writes the exit at 17:00 and commits; the second one then reads that row and the attendance of now, and writes the exit at 18:00
        // again with the next version. Delivered again, it writes nothing.
        await DeliverAsync(database, TestDatabase.TenantA, new WorkdayRecalculatedV1(Ana, Wednesday, 2, WorkdayStates.None));
        await second;
        var fact = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (fact.FactVersion, fact.GrossMinutes, fact.UpdatedAtUtc).ShouldBe((3, 540, At(21, 0).ToDateTimeUtc()));
        await DeliverLastAsync(database, TestDatabase.TenantA);
        (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem().FactVersion.ShouldBe(3);
    }

    [Fact]
    public async Task RN_031_a_holiday_reaches_the_daily_fact_as_its_calendar_says_whether_designated_to_work_or_not()
    {
        var world = new WorkdayWorld { Now = At(20, 0), Calendar = (DayKind.Holiday, true, true) };
        await using var database = await CreateAsync(world);

        // Designated to work: both flags on. Not designated: only the holiday, so the two flags never cross between the attendance and the row.
        await DeliverAsync(database, TestDatabase.TenantA, new WorkdayRecalculatedV1(Ana, Wednesday, 0, WorkdayStates.None));
        var designated = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (designated.DayKind, designated.IsHoliday, designated.DesignatedToWork, designated.FactVersion).ShouldBe(("Holiday", true, true, 1));

        world.Calendar = (DayKind.Holiday, true, false);
        world.Now = At(21, 0);
        var day = (await AttendanceAsync(database, TestDatabase.TenantA, new DateInterval(Wednesday, Wednesday))).ShouldHaveSingleItem();
        (day.DayKind, day.IsHoliday, day.DesignatedToWork).ShouldBe(("Holiday", true, false));
        await DeliverAsync(database, TestDatabase.TenantA, new WorkdayRecalculatedV1(Ana, Wednesday, 0, WorkdayStates.None));
        var free = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (free.DayKind, free.IsHoliday, free.DesignatedToWork, free.FactVersion).ShouldBe(("Holiday", true, false, 2));
    }

    [Fact]
    public async Task RN_031_the_attendance_of_a_range_has_one_day_per_date_of_a_placed_worker_with_its_workdays_and_its_missing_punches()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9)], Now = At(20, 30) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded");
        var range = new DateInterval(Wednesday.PlusDays(-1), Wednesday.PlusDays(1));

        var days = await AttendanceAsync(database, TestDatabase.TenantA, range);

        days.Select(static day => day.Date).ShouldBe([Wednesday.PlusDays(-1), Wednesday, Wednesday.PlusDays(1)]);
        days.ShouldAllBe(day => day.Employee == Ana && day.EmployerId == Employer && day.WorkSiteId == Site && day.DepartmentId == Department
            && day.DayKind == "Workday" && day.WorkMode == "OnSite" && day.ReferenceTimeZone == "America/Mexico_City" && day.ScheduledMinutes == 480);
        (days[0].Workdays.Count, days[0].OpenMissingPunches, days[2].Workdays.Count, days[2].OpenMissingPunches).ShouldBe((0, 0, 0, 0));
        var wednesday = days[1];
        wednesday.OpenMissingPunches.ShouldBe(1);
        var workday = wednesday.Workdays.ShouldHaveSingleItem();
        workday.ShouldSatisfyAllConditions(
            () => (workday.Ordinal, workday.CalculationVersion, workday.WorkdayType).ShouldBe((1, WorkdayRecords.CalculationVersion, "Day")),
            () => workday.RuleSetVersion.Length.ShouldBe(32),
            () => workday.Flags.ShouldBe(WorkdayStates.Incomplete | WorkdayStates.NoAgreement));

        // BLK-F1-032 part 32b-1: the schedule of every date (09:00 in Mexico City, 15:00Z), the tolerance of the entry of Organization (7 min, before the
        // reminder of 10), no direct manager and no agreement accepted.
        days.ShouldAllBe(day => day.ScheduleKind == "Fixed" && day.ScheduleTemplateId == ScheduleTemplate && day.ShiftStartLocalMinute == 540
            && day.RegistrationGraceMinutes == 7 && day.Manager == null && day.AgreementStatus == "WithoutAgreement" && day.AgreementVersion == null);
        days.Select(static day => day.ExpectedStart).ShouldBe([At(9, 0) - Duration.FromDays(1), At(9, 0), At(9, 0) + Duration.FromDays(1)]);

        // Her manager from Wednesday, and the version 3 she accepted on Wednesday at 12:00: the manager of each date, and the standing at its end.
        var boss = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c1"));
        var version = Guid.Parse("0199c000-0000-7000-8000-0000000000c3");
        world.Managers = [new ManagerPeriod(boss, Wednesday, null)];
        world.Agreement = new AgreementAcceptanceHistory([new AcceptedAgreementVersion(version, 3, At(12, 0))]);
        var known = await AttendanceAsync(database, TestDatabase.TenantA, range);
        known.Select(static day => (day.Manager, day.AgreementStatus, day.AgreementVersion)).ShouldBe([
            (null, "WithoutAgreement", null),
            (boss, "Accepted", 3),
            (boss, "Accepted", 3),
        ]);

        // Without scheduled hours (a holiday not designated): no expected start, so no tolerance either; the template is still the one assigned.
        (world.Calendar, world.WithHours) = ((DayKind.Holiday, true, false), false);
        var free = (await AttendanceAsync(database, TestDatabase.TenantA, new DateInterval(Wednesday, Wednesday))).ShouldHaveSingleItem();
        (free.ScheduleKind, free.ScheduleTemplateId).ShouldBe(("Fixed", (Guid?)ScheduleTemplate));
        (free.ShiftStartLocalMinute, free.ExpectedStart, free.RegistrationGraceMinutes).ShouldBe((null, null, null));

        // Not placed on any date of the range: no day at all.
        world.Placed = false;
        (await AttendanceAsync(database, TestDatabase.TenantA, range)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RN_168_the_daily_fact_carries_the_manager_the_shift_the_agreement_and_the_punches_of_its_date()
    {
        // An entry at 09:00 that was born under review and is valid now, an exit at 17:00 invalidated by a correction, and the exit at 18:00 that the
        // correction added, under review; her manager from Wednesday and the version 3 of the agreement, accepted on Tuesday (BLK-F1-032 part 32b-3).
        var invalidated = Guid.Parse("0199c000-0000-7000-8000-000000000103");
        var boss = EmployeeId.From(Guid.Parse("0199c000-0000-7000-8000-0000000000c1"));
        var world = new WorkdayWorld
        {
            Punches =
            [
                Punch(ClockIn, PunchTypeCode.ClockIn, 9),
                Punch(invalidated, PunchTypeCode.ClockOut, 17) with { Status = PunchStatusCode.Invalidated, Corrected = true },
                Punch(ClockOut, PunchTypeCode.ClockOut, 18) with { Status = PunchStatusCode.UnderReview },
            ],
            InitiallyUnderReview = new HashSet<Guid> { ClockIn },
            AddedByCorrection = new HashSet<Guid> { ClockOut },
            Managers = [new ManagerPeriod(boss, Wednesday, null)],
            Agreement = new AgreementAcceptanceHistory(
                [new AcceptedAgreementVersion(Guid.Parse("0199c000-0000-7000-8000-0000000000c3"), 3, At(12, 0) - Duration.FromDays(1))]),
            Now = At(20, 0),
        };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
        await DeliverLastAsync(database, TestDatabase.TenantA);

        // The invalidated exit falls inside the workday, so it counts on its date (MET-041) although it no longer counts towards the time worked (RN-020).
        var fact = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        fact.ShouldSatisfyAllConditions(
            () => (fact.FactVersion, fact.ManagerEmployeeId).ShouldBe((1, (EmployeeId?)boss)),
            () => (fact.ScheduleKind, fact.ScheduleTemplateId, fact.ShiftStartLocalMinute).ShouldBe(("Fixed", (Guid?)ScheduleTemplate, (int?)540)),
            () => (fact.ExpectedStartUtc, fact.ExpectedStartLocalMinute, fact.RegistrationGraceMinutes)
                .ShouldBe(((DateTime?)At(9, 0).ToDateTimeUtc(), (int?)540, (int?)7), "09:00 in Mexico City, with the tolerance of 7 min before the reminder"),
            () => (fact.AgreementStatus, fact.AgreementVersion, fact.NoAgreement).ShouldBe(("Accepted", (int?)3, (bool?)false)),
            () => (fact.PunchCount, fact.PunchValidCount, fact.PunchUnderReviewCount).ShouldBe(((int?)3, (int?)1, (int?)1)),
            () => (fact.PunchInitialUnderReviewCount, fact.PunchInvalidatedCount, fact.PunchByCorrectionCount).ShouldBe(((int?)1, (int?)1, (int?)1)));

        // Without manager nor acceptance (her acceptance withdrawn by the test): the next version says so, and her workday carries NoAgreement (RN-168).
        (world.Managers, world.Agreement, world.Now) = ([], AgreementAcceptanceHistory.None, At(21, 0));
        await RecalculateAsync(database, TestDatabase.TenantA, "EmployeeChanged");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var without = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (without.FactVersion, without.ManagerEmployeeId, without.AgreementStatus, without.AgreementVersion, without.NoAgreement)
            .ShouldBe((2, (EmployeeId?)null, "WithoutAgreement", (int?)null, (bool?)true));

        // A holiday not designated, without hours nor punches: no shift, no expected start nor tolerance, and its punches are 0, not unknown (S2).
        (world.Calendar, world.WithHours, world.Punches, world.Now) = ((DayKind.Holiday, true, false), false, [], At(22, 0));
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchCorrected");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var free = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        free.ShouldSatisfyAllConditions(
            () => (free.FactVersion, free.WorkdayCount, free.ScheduleKind, free.ScheduleTemplateId).ShouldBe((3, 0, "Fixed", (Guid?)ScheduleTemplate)),
            () => (free.ShiftStartLocalMinute, free.ExpectedStartUtc, free.ExpectedStartLocalMinute, free.RegistrationGraceMinutes)
                .ShouldBe(((int?)null, (DateTime?)null, (int?)null, (int?)null)),
            () => free.NoAgreement.ShouldBe(false, "a date without workdays has none that lacks the agreement"),
            () => (free.PunchCount, free.PunchValidCount, free.PunchUnderReviewCount).ShouldBe(((int?)0, (int?)0, (int?)0)),
            () => (free.PunchInitialUnderReviewCount, free.PunchInvalidatedCount, free.PunchByCorrectionCount).ShouldBe(((int?)0, (int?)0, (int?)0)));
    }

    [Fact]
    public async Task SEC_002_the_daily_fact_of_a_tenant_is_rebuilt_without_seeing_or_touching_the_one_of_another()
    {
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded");
        await DeliverLastAsync(database, TestDatabase.TenantA);

        // The same worker and date in another tenant, which has no workdays of hers: it writes its own row without workdays (were it to read the
        // workdays or the row of the first one, it would copy or rewrite them), and leaving her unplaced deletes only its own.
        world.Now = At(21, 0);
        await DeliverAsync(database, TestDatabase.TenantB, new WorkdayRecalculatedV1(Ana, Wednesday, 0, WorkdayStates.None));
        var other = (await FactsAsync(database, TestDatabase.TenantB)).ShouldHaveSingleItem();
        (other.TenantId, other.FactVersion, other.WorkdayCount, other.GrossMinutes).ShouldBe((TestDatabase.TenantB, 1, 0, 0));
        (await AttendanceAsync(database, TestDatabase.TenantB, new DateInterval(Wednesday, Wednesday))).ShouldHaveSingleItem().Workdays.ShouldBeEmpty();

        world.Placed = false;
        await DeliverAsync(database, TestDatabase.TenantB, new WorkdayRecalculatedV1(Ana, Wednesday, 0, WorkdayStates.None));
        (await FactsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();
        var own = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (own.TenantId, own.FactVersion, own.WorkdayCount, own.UpdatedAtUtc).ShouldBe((TestDatabase.TenantA, 1, 1, At(20, 0).ToDateTimeUtc()));
    }

    [Fact]
    public void RN_005_a_double_shift_adds_its_two_workdays_in_one_row_with_the_classification_and_the_versions_of_the_first()
    {
        var day = new AttendanceDay(
            Ana, Wednesday, Employer, Site, null, "Holiday", true, false, "Field", "America/Tijuana", 420,
            [
                new CalculatedWorkday(1, 2, "rules-a", "Day", "Mixed", 300, 10, 20, 5, 270, 30, 0, null, WorkdayStates.Provisional | WorkdayStates.NoAgreement, [ClockIn]),
                new CalculatedWorkday(2, 3, "rules-b", "Night", "Night", 240, 0, 0, 0, 240, 0, 60, null, WorkdayStates.Disputed | WorkdayStates.PostClose, [ClockOut]),
            ],
            2,
            EmployeeId.From(Guid.CreateVersion7()), "Fixed", ScheduleVersion, 1320, At(22, 0), 10, "PendingReacceptance", 2);
        var fact = new DailyEmployeeFact { FactVersion = 7, WorkdayDate = Date, DepartmentId = Department, IsOpen = true };

        DailyFactProjection.Apply(fact, day, new PunchCounts(2, 1, 1, 1, 0, 0));

        fact.ShouldSatisfyAllConditions(
            () => (fact.FactVersion, fact.WorkdayDate).ShouldBe((7, Date), "the key and the version are the consumer's"),
            () => (fact.EmployerId, fact.WorkSiteId, fact.DepartmentId).ShouldBe((Employer, Site, (Guid?)null)),
            () => (fact.DayKind, fact.IsHoliday, fact.DesignatedToWork).ShouldBe(("Holiday", true, false), "a holiday not designated: the two flags never cross"),
            () => (fact.ReferenceTimeZone, fact.EffectiveWorkMode, fact.ScheduledMinutes).ShouldBe(("America/Tijuana", "Field", 420)),
            () => (fact.CalculationVersion, fact.RuleSetVersion, fact.WorkdayType, fact.ActualWorkdayType).ShouldBe(((int?)2, "rules-a", "Day", "Mixed")),
            () => (fact.GrossMinutes, fact.ComputableBreakMinutes, fact.NonComputableBreakMinutes, fact.EarlyArrivalExcludedMinutes).ShouldBe((540, 10, 20, 5)),
            () => (fact.EffectiveMinutes, fact.ProvisionalMinutes, fact.DisputedMinutes).ShouldBe((510, 30, 60)),
            () => (fact.IsOpen, fact.IsIncomplete, fact.IsProvisional, fact.IsCorrected, fact.IsDisputed, fact.IsPostClose)
                .ShouldBe((false, false, true, false, true, true)),
            () => (fact.WorkdayCount, fact.MissingPunchOpenCount).ShouldBe((2, 2)),
            () => (fact.NoAgreement, fact.PunchCount, fact.PunchValidCount, fact.PunchUnderReviewCount).ShouldBe(((bool?)true, (int?)2, (int?)1, (int?)1)),
            () => DailyFactProjection.PunchesOf(day).ShouldBe([ClockIn, ClockOut], "the punches of both workdays count on the date"));
    }

    [Fact]
    public async Task RN_030_the_counts_of_the_daily_fact_follow_the_status_of_a_punch_out_of_sequence_although_its_workday_does_not_change()
    {
        // An entry at 09:00, a second entry at 10:00 out of sequence (RN-022: kept and not paired, so SegmentsJson keeps its id and not its status) and the
        // exit at 18:00, all valid (review of #319).
        var repeated = Guid.Parse("0199c000-0000-7000-8000-000000000104");
        var entry = Punch(ClockIn, PunchTypeCode.ClockIn, 9);
        var second = Punch(repeated, PunchTypeCode.ClockIn, 10);
        var exit = Punch(ClockOut, PunchTypeCode.ClockOut, 18);
        var world = new WorkdayWorld { Punches = [entry, second, exit], Now = At(20, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        (await CountsAsync(database)).ShouldBe((1, 3, 3, 0));

        // TimeTracking sends the second entry "en revisión" (D18): its recalculation finds the same workday and publishes nothing.
        world.Punches = [entry, second with { Status = PunchStatusCode.UnderReview }, exit];
        var recalculated = await PublishedAsync(database, TestDatabase.TenantA, nameof(WorkdayRecalculatedV1));
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchStatusChanged");
        (await PublishedAsync(database, TestDatabase.TenantA, nameof(WorkdayRecalculatedV1))).ShouldBe(recalculated, "the workday did not change");
        (await CountsAsync(database)).ShouldBe((1, 3, 3, 0), "nothing has told Reporting yet");

        // The event of the change of status reaches the fact: the punch counts under review, in a new version (RN-030).
        await DeliverInputsAsync(database, WorkdayInputsChange.PunchStatusChanged);
        (await CountsAsync(database)).ShouldBe((2, 3, 2, 1));

        // Resolved valid: the event of a punch recorded is not read (its id reaches the fact with the recalculation that adds it), that of a correction is.
        world.Punches = [entry, second, exit];
        await DeliverInputsAsync(database, WorkdayInputsChange.PunchRecorded);
        (await CountsAsync(database)).ShouldBe((2, 3, 2, 1), "a punch recorded leaves the row as it is");
        await DeliverInputsAsync(database, WorkdayInputsChange.CorrectionApplied);
        (await CountsAsync(database)).ShouldBe((3, 3, 3, 0));
    }

    [Fact]
    public async Task RN_031_a_workday_whose_only_cause_is_its_sequence_reaches_the_daily_fact_provisional_counts_in_n_prov_and_keeps_its_minutes()
    {
        // #572 §6 e, from the calculation and not from a flag set by hand: the entry at 09:00 and the exit at 18:00, and then the end of a break at 12:00
        // that never started (RN-022: kept and not paired), the only cause of Provisional (RN-031). The day counts in n_prov (04 §1.3) with no provisional
        // minute, and nothing is discounted: W_d stays the 480 of the same day without it, the meal of the shift deducted as before (RN-026).
        var stray = Guid.Parse("0199c000-0000-7000-8000-000000000105");
        var world = new WorkdayWorld { Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(ClockOut, PunchTypeCode.ClockOut, 18)], Now = At(20, 0) };
        await using var database = await CreateAsync(world);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded");
        await DeliverLastAsync(database, TestDatabase.TenantA);
        var plain = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();

        world.Punches = [Punch(ClockIn, PunchTypeCode.ClockIn, 9), Punch(stray, PunchTypeCode.BreakEnd, 12), Punch(ClockOut, PunchTypeCode.ClockOut, 18)];
        world.Now = At(21, 0);
        await RecalculateAsync(database, TestDatabase.TenantA, "PunchRecorded");
        await DeliverLastAsync(database, TestDatabase.TenantA);

        var workday = (await WorkdaysAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        (workday.IsProvisional, workday.IsUnclassifiedBreakPending, workday.ProvisionalMinutes).ShouldBe((true, false, 0));
        var fact = (await FactsAsync(database, TestDatabase.TenantA)).ShouldHaveSingleItem();
        fact.ShouldSatisfyAllConditions(
            () => (plain.IsProvisional, plain.EffectiveMinutes, plain.ProvisionalMinutes).ShouldBe((false, 480, 0)),
            () => (fact.FactVersion, fact.WorkdayCount, fact.IsProvisional, fact.IsIncomplete, fact.MissingPunchOpenCount).ShouldBe((2, 1, true, false, 0)),
            () => (fact.GrossMinutes, fact.NonComputableBreakMinutes, fact.EffectiveMinutes, fact.ProvisionalMinutes)
                .ShouldBe((plain.GrossMinutes, plain.NonComputableBreakMinutes, plain.EffectiveMinutes, 0), "no minute is discounted, and none is provisional"));
        var (before, after) = (plain.ToFactRow(), fact.ToFactRow());
        (MetricSets.IsProvisional(before), MetricSets.IsProvisional(after)).ShouldBe((false, true));
        (MetricSets.CountOf([before]).Provisional, MetricSets.CountOf([after]).Provisional).ShouldBe((0, 1));
        var hours = WorkedTimeMetrics.Calculate([after]);
        (hours.WorkedHours.Numerator, hours.WorkedHours.Provisional).ShouldBe(((long?)480, 1), "MET-018 HT keeps its minutes and says one provisional day");
        (hours.ProvisionalHours.Numerator, hours.ProvisionalHours.Provisional).ShouldBe(((long?)0, 1), "HT_prov: no provisional minute");
        WorkedTimeMetrics.Calculate([before]).WorkedHours.Numerator.ShouldBe((long?)480);
    }

    [Fact]
    public void The_worker_registers_the_consumer_of_the_recalculated_workdays()
    {
        var services = new ServiceCollection();
        services.AddReportingWorker();

        using var provider = services.BuildServiceProvider();
        var registry = provider.GetRequiredService<IntegrationEventRegistry>();
        registry.HandlersOf(typeof(WorkdayRecalculatedV1)).ShouldBe([typeof(WorkdayRecalculatedConsumer)]);
        registry.HandlersOf(typeof(WorkdayInputsChangedV1)).ShouldBe([typeof(PunchStatusChangedConsumer)], "the status of a punch that leaves its workday as it is");
    }

    private Task<TestDatabase> CreateAsync(WorkdayWorld world, Action<IServiceCollection>? configure = null) => TestDatabase.CreateAsync(
        sql, withAttendance: true, withReporting: true, withOutbox: true, configure: services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.AddAttendanceModule();
            services.AddReportingModule();
            services.AddUnusedExportServices();

            // The worker of Reporting also registers the nightly reconciliation (part 17f-3), with its jobs: unused here.
            services.AddUnusedHangfire();
            services.AddSingleton<ITenantDirectory>(new FixedTenantDirectory(TestDatabase.TenantA));
            services.AddReportingWorker();
            world.Register(services);
            configure?.Invoke(services);
        });

    private static async Task RecalculateAsync(TestDatabase database, TenantId tenant, string reason)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(new RecalculateWorkdayCommand(Ana, Wednesday, reason), Token);
        result.IsSuccess.ShouldBeTrue(result.Error?.Message);
    }

    /// <summary>Delivers to the consumer the last <see cref="WorkdayRecalculatedV1"/> of the tenant in the outbox, read as the worker reads it.</summary>
    private static async Task DeliverLastAsync(TestDatabase database, TenantId tenant)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        var message = await context.Messages.AsNoTracking()
            .Where(row => row.TenantId == tenant.Value && row.Type == nameof(WorkdayRecalculatedV1))
            .OrderByDescending(static row => row.Id)
            .FirstAsync(Token);
        await DeliverAsync(database, tenant, PunchPipelineTests.Read<WorkdayRecalculatedV1>(message));
    }

    private static Task DeliverAsync(TestDatabase database, TenantId tenant, WorkdayRecalculatedV1 integrationEvent) =>
        DailyFactDelivery.DeliverAsync(database.Services, tenant, integrationEvent, Token);

    /// <summary>Delivers to the consumer of Reporting a change of the inputs of Ana from Tuesday to Thursday, as TimeTracking publishes it.</summary>
    private static Task DeliverInputsAsync(TestDatabase database, WorkdayInputsChange reason) => DailyFactDelivery.DeliverAsync(
        database.Services, TestDatabase.TenantA, new WorkdayInputsChangedV1(Ana, Wednesday.PlusDays(-1), Wednesday.PlusDays(1), reason), Token);

    /// <summary>How many messages of <paramref name="type"/> the tenant has in the outbox.</summary>
    private static async Task<int> PublishedAsync(TestDatabase database, TenantId tenant, string type)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        return await context.Messages.AsNoTracking().CountAsync(row => row.TenantId == tenant.Value && row.Type == type, Token);
    }

    /// <summary>The version of the row of Wednesday and its punches: in total, valid and under review.</summary>
    private static async Task<(int Version, int? Total, int? Valid, int? UnderReview)> CountsAsync(TestDatabase database)
    {
        var fact = (await FactsAsync(database, TestDatabase.TenantA)).Single(row => row.WorkdayDate == Date);
        return (fact.FactVersion, fact.PunchCount, fact.PunchValidCount, fact.PunchUnderReviewCount);
    }

    private static async Task<IReadOnlyList<AttendanceDay>> AttendanceAsync(TestDatabase database, TenantId tenant, DateInterval dates)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAttendanceQueries>().GetAttendanceDaysAsync(Ana, dates, Token);
    }

    private static async Task<List<WorkdayRecord>> WorkdaysAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AttendanceDbContext>().WorkdayRecords.AsNoTracking().ToListAsync(Token);
    }

    private static async Task<List<DailyEmployeeFact>> FactsAsync(TestDatabase database, TenantId tenant)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = database.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().DailyEmployeeFacts.AsNoTracking().ToListAsync(Token);
    }
}
