using Jornada.Application.Authorization;
using Jornada.Infrastructure.Http;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Domain.Metrics;
using Jornada.Modules.Reporting.Reports;
using Jornada.Modules.Reporting.Tests.Metrics;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Reports;

/// <summary>
/// The pure part of the reports on screen (07 <c>GET /reports/{reportCode}</c>, BLK-F1-032 part 32d-1): the vocabulary of 07, the periods, who sees which
/// rows on the structure of their date (S6, DD-1), the filters, the groups and the figures with the metrics of 32a, and the pages. Synthetic workers and
/// ids, no personal data (11 §3.4).
/// </summary>
public sealed class ReportTests
{
    [Theory]
    [InlineData("9999-12-27", "9999-12-31", new[] { "from", "to" })]
    [InlineData("0001-01-01", "0001-01-07", new[] { "from", "to" })]
    [InlineData("1999-12-27", "2000-01-02", new[] { "from" })]
    [InlineData("2099-12-28", "2100-01-03", new[] { "to" })]
    [InlineData("2000-01-01", "2000-01-09", new string[0])]
    [InlineData("2099-12-25", "2099-12-31", new string[0])]
    public void A_date_outside_2000_to_2099_is_a_400_of_its_field_never_a_week_out_of_the_calendar(string from, string to, string[] fields)
    {
        // The calendar of NodaTime ends in the years 1 and 9999: the week of a date near either end would leave it (a 500), so the validator stops it.
        var query = new GetReportQuery(
            EmployeeScope.WholeTenant, "REP-005", from, to, "week", GroupBy: null, Mode: null, View: null, EmployerId: null, WorkSiteId: null, DepartmentId: null,
            TeamId: null, ManagerId: null, ManagerReach: null, EmployeeId: null, WorkMode: null, Limit: null, Cursor: null);

        new GetReportValidator().Validate(query).Select(static error => error.FieldErrors!.Keys.Single()).ShouldBe(fields);
    }

    private static readonly LocalDate March1 = new(2027, 3, 1);

    private static readonly Guid Alfa = new("a1000000-0000-0000-0000-000000000001");

    private static readonly Guid Beta = new("b2000000-0000-0000-0000-000000000002");

    private static readonly Guid Ventas = new("d0000000-0000-0000-0000-000000000001");

    private static readonly Guid Mostrador = new("d0000000-0000-0000-0000-000000000002");

    private static readonly Guid TeamA = new("7a000000-0000-0000-0000-000000000001");

    private static readonly Guid TeamB = new("7b000000-0000-0000-0000-000000000002");

    [Theory]
    [InlineData("attendance", "Attendance", "REP-005")]
    [InlineData("REP-005", "Attendance", "REP-005")]
    [InlineData("worked-vs-scheduled", "WorkedVsScheduled", "REP-010")]
    [InlineData("REP-010", "WorkedVsScheduled", "REP-010")]
    [InlineData("record-quality", "RecordQuality", "REP-019")]
    [InlineData("REP-019", "RecordQuality", "REP-019")]
    [InlineData("REP-004", "Attendance", "REP-004")]
    public void A_report_is_found_by_its_code_or_its_alias(string code, string kind, string reportCode)
    {
        ReportCatalog.TryFind(code, out var found, out var foundCode, out _).ShouldBeTrue();
        (found.ToString(), foundCode).ShouldBe((kind, reportCode));
    }

    [Theory]
    [InlineData("punctuality")]
    [InlineData("REP-003")]
    [InlineData("rep-004")]
    [InlineData("rep-005")]
    [InlineData("")]
    public void A_report_not_built_yet_or_unknown_is_not_found(string code) => ReportCatalog.TryFind(code, out _, out _, out _).ShouldBeFalse();

    [Theory]
    [InlineData(null, true, false, "Whole")]
    [InlineData("day", true, false, "Day")]
    [InlineData("week", true, false, "Week")]
    [InlineData("month", true, false, "Month")]
    [InlineData("year", true, true, "Whole")]
    [InlineData("payPeriod", true, true, "Whole")]
    [InlineData("Week", false, false, "Whole")]
    [InlineData("quarter", false, false, "Whole")]
    public void The_granularities_of_07_without_a_source_yet_are_valid_but_later(string? text, bool valid, bool later, string expected)
    {
        ReportCatalog.TryParseGranularity(text, out var granularity, out var isLater).ShouldBe(valid);
        (granularity.ToString(), isLater).ShouldBe((expected, later));
    }

    [Fact]
    public void The_vocabularies_of_the_parameters_are_those_of_07()
    {
        ReportCatalog.TryParseGroupBy("workSite", out var groupBy).ShouldBeTrue();
        groupBy.ShouldBe(ReportGroupBy.WorkSite);
        ReportCatalog.TryParseGroupBy("site", out _).ShouldBeFalse();
        ReportCatalog.TryParseMode("asClosed", out var asClosed).ShouldBeTrue();
        asClosed.ShouldBeTrue();
        ReportCatalog.TryParseMode("closed", out _).ShouldBeFalse();
        ReportCatalog.TryParseManagerReach("chain", out var reach).ShouldBeTrue();
        reach.ShouldBe(ManagerReach.WholeChain);
        ReportCatalog.TryParseManagerReach("all", out _).ShouldBeFalse();
        ReportCatalog.TryParseWorkMode("remote", out var mode).ShouldBeTrue();
        mode.ShouldBe(WorkMode.Remote);
        ReportCatalog.TryParseWorkMode("hybrid", out _).ShouldBeFalse("never hybrid: the mode of a date is one (RN-140)");
        ReportCatalog.TryParseDate("2027-02-29", out _).ShouldBeFalse();
    }

    [Fact]
    public void The_periods_are_clipped_to_the_range_and_the_week_starts_on_the_day_of_the_catalogue()
    {
        // Monday 1 to Tuesday 16 of March 2027 (a fortnight and a day).
        var to = new LocalDate(2027, 3, 16);
        var mondays = new ReportPeriods(March1, to, ReportGranularity.Week, IsoDayOfWeek.Monday);
        mondays.Of(new LocalDate(2027, 3, 7)).ShouldBe(new DateInterval(March1, new LocalDate(2027, 3, 7)));
        mondays.Of(new LocalDate(2027, 3, 16)).ShouldBe(new DateInterval(new LocalDate(2027, 3, 15), to), "the last week is clipped");

        var sundays = new ReportPeriods(March1, to, ReportGranularity.Week, IsoDayOfWeek.Sunday);
        sundays.Of(March1).ShouldBe(new DateInterval(March1, new LocalDate(2027, 3, 6)), "the first week is clipped");
        sundays.Of(new LocalDate(2027, 3, 7)).ShouldBe(new DateInterval(new LocalDate(2027, 3, 7), new LocalDate(2027, 3, 13)));

        var months = new ReportPeriods(new LocalDate(2027, 2, 20), to, ReportGranularity.Month, IsoDayOfWeek.Monday);
        months.Of(new LocalDate(2027, 2, 28)).ShouldBe(new DateInterval(new LocalDate(2027, 2, 20), new LocalDate(2027, 2, 28)));
        months.Of(March1).ShouldBe(new DateInterval(March1, to));
        new ReportPeriods(March1, to, ReportGranularity.Day, IsoDayOfWeek.Monday).Of(to).ShouldBe(new DateInterval(to, to));
        new ReportPeriods(March1, to, ReportGranularity.Whole, IsoDayOfWeek.Monday).Of(to).ShouldBe(new DateInterval(March1, to));
        Should.Throw<ArgumentOutOfRangeException>(() => mondays.Of(to.PlusDays(1)));
    }

    [Fact]
    public void RF_REP_011_CA1_human_resources_of_employer_A_see_only_the_rows_of_A_without_a_filter()
    {
        // Worker 0 is of A all month; worker 1 moved from B to A on the 10th: both are within the scope today.
        var scope = EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, Alfa));
        var reach = Reach(scope, within: [Worker(0), Worker(1)]);
        var rows = Month(0, Alfa).Concat(Month(1, Beta, until: 9)).Concat(Month(1, Alfa, from: 10)).ToList();

        var seen = rows.Where(reach.Reaches).ToList();
        seen.ShouldAllBe(row => row.EmployerId == Alfa, "CA1");
        seen.Count(row => row.Employee == Worker(1)).ShouldBe(16, "the transfer: only the dates since it, on the structure of their date (S6)");
    }

    [Fact]
    public void A_worker_the_scope_does_not_reach_today_is_not_seen_even_on_a_date_their_unit_was_in_it()
    {
        // Worker 2 left employer A on the 10th: the rows of A before are theirs, but the scope does not reach them today (intersection, DD-1).
        var scope = EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, Alfa));
        var reach = Reach(scope, within: [Worker(0)]);
        Month(2, Alfa, until: 9).ShouldAllBe(row => !reach.Reaches(row));
        Month(0, Alfa).ShouldAllBe(row => reach.Reaches(row));
    }

    [Fact]
    public void A_manager_sees_the_rows_whose_manager_of_the_date_is_them_and_their_own()
    {
        var manager = Worker(10);
        var other = Worker(11);
        var direct = EmployeeScope.TeamOf(manager).Union(EmployeeScope.OwnRecordsOf(manager));
        var reach = Reach(direct, within: [manager, Worker(0), Worker(1)], managers: [manager]);

        // Worker 0 reported to someone else until the 10th; worker 1 has rows written before part 32b-1, without a manager.
        reach.Reaches(Worked(0, March1) with { ManagerEmployeeId = other }).ShouldBeFalse("the earlier manager's dates are not theirs");
        reach.Reaches(Worked(0, new LocalDate(2027, 3, 10)) with { ManagerEmployeeId = manager }).ShouldBeTrue();
        reach.Reaches(Worked(1, March1)).ShouldBeFalse("SUPUESTO: a row without a manager is never of a team");
        reach.Reaches(Worked(10, March1) with { ManagerEmployeeId = other }).ShouldBeTrue("their own records");

        // The whole chain: the rows whose manager of the date is under them today.
        var chain = Reach(EmployeeScope.TeamOf(manager, ManagerReach.WholeChain), within: [Worker(0), Worker(12)], managers: [manager, Worker(12)]);
        chain.Reaches(Worked(0, March1) with { ManagerEmployeeId = Worker(12) }).ShouldBeTrue();
        chain.Reaches(Worked(0, March1) with { ManagerEmployeeId = other }).ShouldBeFalse();
    }

    [Fact]
    public void A_unit_of_the_scope_is_matched_on_the_date_of_the_row()
    {
        var department = Reach(
            EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Department, Ventas)), within: null, departments: [Ventas, Mostrador]);
        department.Reaches(Worked(0, March1) with { DepartmentId = Mostrador }).ShouldBeTrue("the departments under it (S15)");
        department.Reaches(Worked(0, March1)).ShouldBeFalse("without a department");

        var memberships = new TeamMemberships([new TeamMembershipPeriod(TeamA, Worker(0), new LocalDate(2027, 3, 10), new LocalDate(2027, 3, 20))]);
        var team = Reach(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Team, TeamA)), within: null, memberships: memberships);
        team.Reaches(Worked(0, new LocalDate(2027, 3, 9))).ShouldBeFalse();
        team.Reaches(Worked(0, new LocalDate(2027, 3, 10))).ShouldBeTrue();
        team.Reaches(Worked(0, new LocalDate(2027, 3, 20))).ShouldBeFalse("the membership ends the day before its ValidTo");

        Reach(EmployeeScope.WholeTenant, within: null).Reaches(Worked(5, March1)).ShouldBeTrue();
        Reach(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.WorkSite, Site(3))), within: null).Reaches(Worked(5, March1)).ShouldBeFalse();
    }

    [Fact]
    public void The_filters_narrow_on_the_structure_of_the_date_of_each_row()
    {
        var memberships = new TeamMemberships([new TeamMembershipPeriod(TeamA, Worker(0), March1, null)]);
        var row = Worked(0, March1) with { DepartmentId = Mostrador, ManagerEmployeeId = Worker(12), WorkMode = WorkMode.Remote };
        ReportFilter.None.Matches(row, memberships).ShouldBeTrue();
        (ReportFilter.None with { EmployerId = Alfa }).Matches(row, memberships).ShouldBeFalse();
        (ReportFilter.None with { Departments = new HashSet<Guid> { Ventas, Mostrador } }).Matches(row, memberships).ShouldBeTrue();
        (ReportFilter.None with { TeamId = TeamA }).Matches(row, memberships).ShouldBeTrue();
        (ReportFilter.None with { TeamId = TeamB }).Matches(row, memberships).ShouldBeFalse();
        (ReportFilter.None with { Managers = new HashSet<EmployeeId> { Worker(10), Worker(12) } }).Matches(row, memberships).ShouldBeTrue("the chain");
        (ReportFilter.None with { Managers = new HashSet<EmployeeId> { Worker(10) } }).Matches(row, memberships).ShouldBeFalse();
        (ReportFilter.None with { Employee = Worker(1) }).Matches(row, memberships).ShouldBeFalse();
        (ReportFilter.None with { WorkMode = WorkMode.OnSite }).Matches(row, memberships).ShouldBeFalse();
    }

    [Fact]
    public void RF_REP_006_D54_interim_46_hours_scheduled_and_47_and_a_half_worked_give_a_difference_of_plus_1_and_a_half()
    {
        // Six working days of 460 scheduled minutes (46 h) worked 475 minutes each (47.5 h). CA1 is not credited (D54): its "1 h autorizada" arrives with BLK-F2-011.
        var rows = Enumerable.Range(0, 6).Select(day => Worked(0, March1.PlusDays(day)) with { ScheduledMinutes = 460, EffectiveMinutes = 475 }).ToList();

        var figures = ReportBuilder.Figures(ReportKind.WorkedVsScheduled, rows, closing: null, AfterMarch);
        var worked = figures.WorkedTime.ShouldNotBeNull();
        worked.ScheduledHours.ShouldNotBeNull().Value.ShouldBe(46m);
        worked.WorkedHours.ShouldNotBeNull().Value.ShouldBe(47.5m);
        worked.DifferenceHours.ShouldBe(1.5m, "CA1");
        worked.ExpectedHours.ShouldBeNull("without the absences of BLK-F2-010, HE has no source: null, never 0");
        worked.IncompleteWorkdays.ShouldNotBeNull().Value.ShouldBe(0m);
        figures.Attendance.ShouldBeNull();
        (figures.Workers, figures.WorkerDays).ShouldBe((1, 6));
    }

    [Fact]
    public void RF_REP_006_CA2_with_the_remote_filter_only_the_remote_days_are_added()
    {
        // Monday to Friday, remote on Tuesday and Thursday: 2 days of 480 minutes.
        var rows = Enumerable.Range(0, 5)
            .Select(day => Worked(0, March1.PlusDays(day)) with { WorkMode = day is 1 or 3 ? WorkMode.Remote : WorkMode.OnSite })
            .ToList();
        var remote = ReportFilter.None with { WorkMode = WorkMode.Remote };

        var figures = ReportBuilder.Figures(ReportKind.WorkedVsScheduled, [.. rows.Where(row => remote.Matches(row, TeamMemberships.None))], null, AfterMarch);
        figures.WorkedTime.ShouldNotBeNull().WorkedHours.ShouldNotBeNull().Value.ShouldBe(16m, "CA2");
        figures.WorkerDays.ShouldBe(2);
    }

    [Fact]
    public void The_attendance_of_a_fortnight_has_its_rates_with_their_parts_and_the_flags_of_quality()
    {
        // Leon, 1–15 of March 2027 (04 §3.0 adapted): 10 working days, holiday on the 15th, 85 workers.
        var fortnight = LeonMarch2027.Rows.Where(row => row.Date <= new LocalDate(2027, 3, 15)).ToList();

        var figures = ReportBuilder.Figures(ReportKind.Attendance, fortnight, Closing, LeonMarch2027.AfterTheMonth);
        var attendance = figures.Attendance.ShouldNotBeNull();
        attendance.ScheduledDays.ShouldNotBeNull().Value.ShouldBe(850m);
        attendance.DaysWithoutRecord.ShouldNotBeNull().Value.ShouldBe(78m, "Sin registro, never Falta (S3)");
        var rate = attendance.AttendanceRate.ShouldNotBeNull();
        (rate.Numerator, rate.Denominator).ShouldBe((772L, 850L), "presence reported over the closed expected days");
        attendance.OrphanDays.ShouldNotBeNull().Value.ShouldBe(7m);
        attendance.OrphanDays.Provisional.ShouldBe(6, "the orphans whose missing punch is open count as provisional");
        figures.WorkedTime.ShouldBeNull();
        (figures.Workers, figures.WorkerDays).ShouldBe((85, 85 * 15));
        figures.Flags.ShouldBe(new ReportFlagsView(Provisional: 6, Corrected: 0, Disputed: 0, NoAgreement: 30));
    }

    [Fact]
    public void Without_the_column_of_the_agreement_on_some_row_its_flag_is_not_available()
    {
        var rows = new[] { Worked(0, March1), BeforeTheNewColumns(Worked(1, March1)) };
        ReportBuilder.Figures(ReportKind.Attendance, rows, Closing, AfterMarch).Flags.NoAgreement.ShouldBeNull();
        Should.Throw<ArgumentException>(() => ReportBuilder.Figures(ReportKind.Attendance, rows, null, AfterMarch));
    }

    [Fact]
    public void The_rows_go_by_group_and_then_by_week_and_a_worker_in_two_teams_counts_in_both_and_once_in_the_totals()
    {
        // Worker 0 is in teams A and B, worker 1 only in B from the 8th, worker 2 in none; the first fortnight of March, by week.
        var memberships = new TeamMemberships(
        [
            new TeamMembershipPeriod(TeamA, Worker(0), March1, null),
            new TeamMembershipPeriod(TeamB, Worker(0), March1, null),
            new TeamMembershipPeriod(TeamB, Worker(1), new LocalDate(2027, 3, 8), null),
        ]);
        var periods = new ReportPeriods(March1, new LocalDate(2027, 3, 14), ReportGranularity.Week, IsoDayOfWeek.Monday);
        var rows = Enumerable.Range(0, 3).SelectMany(worker => Month(worker, Alfa, until: 14)).ToList();

        var lines = ReportBuilder.Lines(rows, periods, ReportGroupBy.Team, memberships, team: null);
        lines.Select(line => (line.GroupId, line.Period.Start.Day, line.Rows.Count)).ShouldBe(
        [
            (null, 1, 10),
            (null, 8, 5),
            (TeamA, 1, 5),
            (TeamA, 8, 5),
            (TeamB, 1, 5),
            (TeamB, 8, 10),
        ]);
        ReportBuilder.Figures(ReportKind.WorkedVsScheduled, rows, null, AfterMarch).WorkerDays.ShouldBe(30, "the totals count each worker-day once");

        // With the filter of a team, by team only that group.
        ReportBuilder.Lines(rows.Where(row => memberships.Covers(TeamA, row.Employee, row.Date)), periods, ReportGroupBy.Team, memberships, TeamA)
            .Select(line => line.GroupId).Distinct().ShouldBe([TeamA]);
    }

    [Fact]
    public void A_row_without_the_unit_of_its_group_goes_to_the_group_without_it()
    {
        var periods = new ReportPeriods(March1, March1, ReportGranularity.Whole, IsoDayOfWeek.Monday);
        var rows = new[] { Worked(0, March1) with { DepartmentId = Ventas, ManagerEmployeeId = Worker(9) }, Worked(1, March1) };
        ReportBuilder.Lines(rows, periods, ReportGroupBy.Department, TeamMemberships.None, null).Select(line => line.GroupId).ShouldBe([null, Ventas]);
        ReportBuilder.Lines(rows, periods, ReportGroupBy.Manager, TeamMemberships.None, null).Select(line => line.GroupId).ShouldBe([null, Worker(9).Value]);
        ReportBuilder.Lines(rows, periods, ReportGroupBy.None, TeamMemberships.None, null).ShouldHaveSingleItem().Rows.Count.ShouldBe(2);
    }

    [Fact]
    public void The_pages_follow_the_order_with_a_cursor_of_the_last_row()
    {
        var periods = new ReportPeriods(March1, new LocalDate(2027, 3, 31), ReportGranularity.Day, IsoDayOfWeek.Monday);
        var rows = Enumerable.Range(0, 3).SelectMany(worker => Month(worker, Alfa, until: 2)).ToList();
        var lines = ReportBuilder.Lines(rows, periods, ReportGroupBy.Employee, TeamMemberships.None, null);
        lines.Count.ShouldBe(6);

        var (first, next) = ReportBuilder.Page(lines, after: null, limit: 4);
        first.Count.ShouldBe(4);
        var cursor = next.ShouldNotBeNull();
        (cursor.Id, cursor.Name).ShouldBe((Worker(1).Value, "2027-03-02"));
        var (second, last) = ReportBuilder.Page(lines, NameCursor.Decode(cursor.Encode("f"), "f"), 4);
        second.Select(line => (line.GroupId, line.Period.Start.Day)).ShouldBe([(Worker(2).Value, 1), (Worker(2).Value, 2)]);
        last.ShouldBeNull();
    }

    private static Instant AfterMarch => LeonMarch2027.AfterTheMonth;

    private static ReportReach Reach(
        EmployeeScope scope,
        IReadOnlyCollection<EmployeeId>? within,
        IReadOnlyCollection<EmployeeId>? managers = null,
        IReadOnlyCollection<Guid>? departments = null,
        TeamMemberships? memberships = null) =>
        new(
            scope,
            within is null ? null : within.ToHashSet(),
            (managers ?? []).ToHashSet(),
            (departments ?? []).ToHashSet(),
            memberships ?? TeamMemberships.None);

    /// <summary>The working days (Monday to Friday) of a worker in March 2027 between two days, of an employer.</summary>
    private static IEnumerable<FactRow> Month(int worker, Guid employer, int from = 1, int until = 31) =>
        Enumerable.Range(from, until - from + 1)
            .Select(day => new LocalDate(2027, 3, day))
            .Where(date => date.DayOfWeek is not (IsoDayOfWeek.Saturday or IsoDayOfWeek.Sunday))
            .Select(date => Worked(worker, date) with { EmployerId = employer });
}
