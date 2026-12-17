using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Reporting.Dashboards;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.Reporting.Reports;
using Jornada.SharedKernel;
using NodaTime;
using static Jornada.Modules.Reporting.Tests.Metrics.FactRows;

namespace Jornada.Modules.Reporting.Tests.Dashboards;

/// <summary>
/// "Mi equipo hoy" of a past date (07 <c>GET /team/today?date=</c> of yesterday and its CSV; RF-REP-011; D54 DD-1 with the rules of D63): a row of a past
/// date is seen on the scope of today and on the structure of its date too (the manager, the employer, the department or the team of that date), as the
/// reports on screen do with <see cref="ReportReach"/>; a row of today, on the scope of today alone (S6 for today). Synthetic workers and ids, no personal
/// data (11 §3.4).
/// </summary>
public sealed class TeamTodayOfAPastDateTests
{
    private static readonly LocalDate Today = new(2027, 3, 10);

    private static readonly LocalDate Yesterday = Today.PlusDays(-1);

    /// <summary>Noon of 10-mar-2027 in Mexico City.</summary>
    private static readonly Instant Noon = At(2027, 3, 10, 12);

    private static readonly TenantId Tenant = TenantId.From(new Guid("7e000000-0000-0000-0000-000000000001"));

    private static readonly Guid Beta = new("b2000000-0000-0000-0000-000000000002");

    private static readonly Guid Ventas = new("d0000000-0000-0000-0000-000000000001");

    private static readonly Guid Mostrador = new("d0000000-0000-0000-0000-000000000002");

    /// <summary>The manager the moved worker had until yesterday.</summary>
    private static readonly EmployeeId ManagerA = Worker(10);

    /// <summary>The manager of the moved worker since today.</summary>
    private static readonly EmployeeId ManagerB = Worker(11);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void RF_REP_011_D54_DD_1_yesterday_the_new_manager_sees_only_the_workers_whose_manager_of_that_date_was_them()
    {
        // Worker 0 moved today from A to B; worker 1 has been on B's team all along. Both are on B's team today.
        var b = EmployeeScope.TeamOf(ManagerB);
        DailyEmployeeFact[] rows = [Row(0, Yesterday, ManagerA), Row(1, Yesterday, ManagerB)];

        var seen = DashboardRows.OnTheirDate(rows, Noon, Reach(b, [Worker(0), Worker(1)], managers: [ManagerB]), team: null);

        seen.Select(static row => row.EmployeeId).ShouldBe([Worker(1)], "worker 0 was not on B's team yesterday");
    }

    [Fact]
    public void RF_REP_011_D54_DD_1_a_row_of_today_written_before_a_transfer_of_today_keeps_the_worker_for_the_new_manager()
    {
        // S6 for today: the structure of today is the scope itself, so a row of today whose manager is still A (the fact was written before the transfer)
        // does not hide worker 0 from B.
        var b = EmployeeScope.TeamOf(ManagerB);

        var seen = DashboardRows.OnTheirDate([Row(0, Today, ManagerA)], Noon, Reach(b, [Worker(0)], managers: [ManagerB]), team: null);

        seen.ShouldHaveSingleItem().EmployeeId.ShouldBe(Worker(0));
    }

    [Fact]
    public void RF_REP_011_D54_DD_1_yesterday_human_resources_see_the_rows_their_scope_reaches_on_that_date()
    {
        // Worker 0 belongs to employer A today and belonged to B yesterday; worker 1 to A on both dates; worker 2 is of Ventas, worker 3 of Mostrador (under
        // Ventas).
        DailyEmployeeFact[] rows =
        [
            Row(0, Yesterday, ManagerA, employer: Beta), Row(1, Yesterday, ManagerA), Row(2, Yesterday, ManagerB, department: Ventas),
            Row(3, Yesterday, ManagerB, department: Mostrador),
        ];

        // Tenant-wide, every row; of employer A, only the rows of A on their date; of Ventas, the rows of Ventas and of the departments under it.
        DashboardRows.OnTheirDate(rows, Noon, Reach(EmployeeScope.WholeTenant, within: null), team: null).Count.ShouldBe(4);
        var ofAlfa = EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, Employer));
        DashboardRows.OnTheirDate(rows, Noon, Reach(ofAlfa, [Worker(0), Worker(1), Worker(2), Worker(3)]), team: null)
            .Select(static row => row.EmployeeId).ShouldBe([Worker(1), Worker(2), Worker(3)]);
        var ofVentas = EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Department, Ventas));
        DashboardRows.OnTheirDate(rows, Noon, Reach(ofVentas, [Worker(2), Worker(3)], departments: [Ventas, Mostrador]), team: null)
            .Select(static row => row.EmployeeId).ShouldBe([Worker(2), Worker(3)]);
    }

    [Fact]
    public void RF_REP_011_D54_DD_1_yesterday_the_team_the_caller_narrows_to_is_matched_on_the_manager_of_that_date()
    {
        // Human resources of the whole tenant who also manage (B): with scope=direct, the team narrows on the date of the row, never widens.
        DailyEmployeeFact[] rows = [Row(0, Yesterday, ManagerA), Row(1, Yesterday, ManagerB), Row(2, Today, ManagerA)];
        var tenant = Reach(EmployeeScope.WholeTenant, [Worker(0), Worker(1), Worker(2)]);
        var team = Reach(EmployeeScope.TeamOf(ManagerB), [Worker(0), Worker(1), Worker(2)], managers: [ManagerB]);

        DashboardRows.OnTheirDate(rows, Noon, tenant, team: null).Count.ShouldBe(3);
        DashboardRows.OnTheirDate(rows, Noon, tenant, team).Select(static row => row.EmployeeId).ShouldBe([Worker(1), Worker(2)]);
    }

    [Fact]
    public void A_row_is_of_a_past_date_when_its_date_is_before_today_in_its_reference_zone()
    {
        // 00:30 of the 10th in Mexico City is 22:30 of the 9th in Tijuana: the row of the 9th is still today there (RN-002, S7), as on the board of the day.
        var halfPastMidnight = At(2027, 3, 10, 0, 30);

        DashboardRows.IsPast(Row(0, Yesterday, ManagerA), halfPastMidnight).ShouldBeTrue();
        DashboardRows.IsPast(Row(0, Yesterday, ManagerA, zone: "America/Tijuana"), halfPastMidnight).ShouldBeFalse();
        DashboardRows.IsPast(Row(0, Today, ManagerA), halfPastMidnight).ShouldBeFalse();
        DashboardRows.IsPast(Row(0, Today.PlusDays(-2), ManagerA, zone: "America/Tijuana"), halfPastMidnight).ShouldBeTrue();
        var b = Reach(EmployeeScope.TeamOf(ManagerB), [Worker(0)], managers: [ManagerB]);
        DashboardRows.OnTheirDate([Row(0, Yesterday, ManagerA, zone: "America/Tijuana")], halfPastMidnight, b, team: null).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Without_a_row_of_a_past_date_nothing_is_read_and_the_rows_stay_as_they_are()
    {
        var filter = new ChainFilter();
        var structure = new RecordingStructure();
        DailyEmployeeFact[] rows = [Row(0, Today, ManagerA), Row(1, Today, ManagerB)];
        var chain = EmployeeScope.TeamOf(ManagerB, ManagerReach.WholeChain);

        var seen = await DashboardRows.OnTheirDateAsync(rows, chain, team: null, [Worker(0), Worker(1)], Noon, new ReportReaches(filter, structure), Token);

        seen.ShouldBeSameAs(rows);
        filter.Calls.ShouldBeEmpty();
        structure.Subtrees.ShouldBeEmpty();
        structure.Memberships.ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_REP_011_D54_DD_1_the_reach_of_the_past_rows_is_read_once_for_all_of_them_with_the_chain_of_today_and_the_teams_on_their_dates()
    {
        // B's chain today: worker 12 manages under B. Worker 0 was under 12 on the 8th, under A on the 9th; worker 1 was in team T on the 8th only.
        var team = Guid.Parse("7a000000-0000-0000-0000-000000000001");
        var filter = new ChainFilter(Worker(12));
        var structure = new RecordingStructure(new TeamMembershipPeriod(team, Worker(1), Today.PlusDays(-5), Yesterday));
        var scope = EmployeeScope.TeamOf(ManagerB, ManagerReach.WholeChain).Union(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Team, team)));
        var twoDaysAgo = Today.PlusDays(-2);
        DailyEmployeeFact[] rows =
        [
            Row(0, twoDaysAgo, Worker(12)), Row(0, Yesterday, ManagerA), Row(1, twoDaysAgo, ManagerA), Row(1, Yesterday, ManagerA),
            Row(2, Today, ManagerA),
        ];

        var seen = await DashboardRows.OnTheirDateAsync(
            rows, scope, team: null, [Worker(0), Worker(1), Worker(2)], Noon, new ReportReaches(filter, structure), Token);

        seen.Select(static row => (row.EmployeeId, LocalDate.FromDateOnly(row.WorkdayDate))).ShouldBe(
            [(Worker(0), twoDaysAgo), (Worker(1), twoDaysAgo), (Worker(2), Today)]);
        filter.Calls.ShouldHaveSingleItem().ShouldBe((ManagerB, ManagerReach.WholeChain));
        var read = structure.Memberships.ShouldHaveSingleItem();
        read.Teams.ShouldNotBeNull().ShouldBe([team]);
        (read.Dates.Start, read.Dates.End).ShouldBe((twoDaysAgo, Yesterday), "the dates of the past rows, once");
        structure.Subtrees.ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_REP_011_D54_DD_1_with_the_team_narrowed_the_scope_and_the_team_are_each_read_on_the_dates_of_the_past_rows()
    {
        // Human resources of Ventas who also manage (B) narrow to their team: a row of yesterday must be of Ventas (with its subtree) and of B on that date.
        var filter = new ChainFilter();
        var structure = new RecordingStructure(subtree: [Ventas, Mostrador]);
        var scope = EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Department, Ventas));
        DailyEmployeeFact[] rows =
        [
            Row(0, Yesterday, ManagerA, department: Mostrador), Row(1, Yesterday, ManagerB, department: Mostrador), Row(2, Yesterday, ManagerB),
        ];

        var seen = await DashboardRows.OnTheirDateAsync(
            rows, scope, EmployeeScope.TeamOf(ManagerB), [Worker(0), Worker(1), Worker(2)], Noon, new ReportReaches(filter, structure), Token);

        seen.ShouldHaveSingleItem().EmployeeId.ShouldBe(Worker(1));
        filter.Calls.ShouldBeEmpty("the direct team needs no chain");
        structure.Subtrees.ShouldBe([Ventas]);
        structure.Memberships.ShouldBeEmpty("no team to match");
    }

    private static ReportReach Reach(
        EmployeeScope scope,
        IReadOnlyCollection<EmployeeId>? within,
        IReadOnlyCollection<EmployeeId>? managers = null,
        IReadOnlyCollection<Guid>? departments = null) =>
        new(scope, within?.ToHashSet(), (managers ?? []).ToHashSet(), (departments ?? []).ToHashSet(), TeamMemberships.None);

    private static DailyEmployeeFact Row(
        int worker, LocalDate date, EmployeeId manager, string zone = "America/Mexico_City", Guid? employer = null, Guid? department = null) => new()
        {
            TenantId = Tenant,
            EmployeeId = Worker(worker),
            WorkdayDate = date.ToDateOnly(),
            EmployerId = employer ?? Employer,
            WorkSiteId = Leon,
            DepartmentId = department,
            ManagerEmployeeId = manager,
            DayKind = "Workday",
            ScheduleKind = "Fixed",
            ScheduledMinutes = 480,
            ReferenceTimeZone = zone,
            EffectiveWorkMode = "OnSite",
        };

    /// <summary>The structure of today as a chain known beforehand under any manager; it records each team it is asked for.</summary>
    private sealed class ChainFilter(params EmployeeId[] chain) : IEmployeeScopeFilter
    {
        public List<(EmployeeId? Manager, ManagerReach Reach)> Calls { get; } = [];

        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => throw new NotSupportedException();

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken)
        {
            Calls.Add((scope.Employee, scope.TeamReach));
            return ValueTask.FromResult<IReadOnlyList<EmployeeId>>(chain);
        }
    }

    /// <summary>The subtree of any department and the memberships known beforehand; it records each read.</summary>
    private sealed class RecordingStructure(IReadOnlyList<Guid>? subtree = null, params TeamMembershipPeriod[] memberships) : IReportStructure
    {
        public RecordingStructure(params TeamMembershipPeriod[] memberships)
            : this(null, memberships)
        {
        }

        public List<Guid> Subtrees { get; } = [];

        public List<(IReadOnlyCollection<Guid>? Teams, DateInterval Dates)> Memberships { get; } = [];

        public ValueTask<IReadOnlyList<Guid>> GetDepartmentSubtreeAsync(Guid department, CancellationToken cancellationToken)
        {
            Subtrees.Add(department);
            return ValueTask.FromResult(subtree ?? (IReadOnlyList<Guid>)[department]);
        }

        public ValueTask<IReadOnlyList<TeamMembershipPeriod>> ListTeamMembershipsAsync(
            IReadOnlyCollection<Guid>? teams, DateInterval dates, CancellationToken cancellationToken)
        {
            Memberships.Add((teams is null ? null : [.. teams], dates));
            return ValueTask.FromResult<IReadOnlyList<TeamMembershipPeriod>>(memberships);
        }

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetDepartmentNamesAsync(
            IReadOnlyCollection<Guid> departments, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetTeamNamesAsync(IReadOnlyCollection<Guid> teams, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EvaluationClosingPolicies> GetLargestEvaluationClosingAsync(DateInterval dates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
