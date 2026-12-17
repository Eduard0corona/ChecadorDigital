using System.Linq.Expressions;
using Jornada.Application.Authorization;
using Jornada.Modules.Attendance.Workdays;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.Attendance.Tests.Workdays;

/// <summary>
/// Which workdays of a worker a person sees with <c>Punch.View</c> (BLK-F1-022 part 22a, <see cref="WorkdayReach"/>; D54 DD-1, D63): the structure of the
/// date of each workday must fall in the scope too, so a transfer shows the new manager the workdays since and hides them from the former one.
/// </summary>
public sealed class WorkdayReachTests
{
    private static readonly EmployeeId Worker = Id(1);

    private static readonly EmployeeId Former = Id(2);

    private static readonly EmployeeId Current = Id(3);

    private static readonly EmployeeId UnderCurrent = Id(4);

    private static readonly Guid Employer = new("0193a1b2-0000-7000-8000-0000000000e1");

    private static readonly Guid OtherEmployer = new("0193a1b2-0000-7000-8000-0000000000e2");

    private static readonly Guid Site = new("0193a1b2-0000-7000-8000-0000000000c1");

    private static readonly Guid OtherSite = new("0193a1b2-0000-7000-8000-0000000000c2");

    private static readonly Guid Area = new("0193a1b2-0000-7000-8000-0000000000d1");

    private static readonly Guid SubArea = new("0193a1b2-0000-7000-8000-0000000000d2");

    private static readonly Guid Team = new("0193a1b2-0000-7000-8000-0000000000a1");

    // Transferred on 10 March 2027: the former manager until the 9th, the current one from the 10th; in the team from the 10th to the 20th.
    private static readonly LocalDate Transfer = new(2027, 3, 10);

    private static readonly EmployeePlacements Placements = new(
        Worker,
        [],
        [],
        [new TeamPeriod(Team, Transfer, new LocalDate(2027, 3, 21))],
        [],
        [new ManagerPeriod(Former, new LocalDate(2026, 1, 1), Transfer), new ManagerPeriod(Current, Transfer, null)]);

    [Fact]
    public void D63_the_manager_who_receives_a_worker_sees_their_workdays_from_the_transfer_and_the_former_one_none_after_it()
    {
        var current = Reach(EmployeeScope.TeamOf(Current), managers: [Current]);
        var former = Reach(EmployeeScope.TeamOf(Former), managers: [Former]);

        current.Reaches(Transfer.PlusDays(-1), Employer, Site, Area).ShouldBeFalse("before the transfer the worker was not of their team");
        current.Reaches(Transfer, Employer, Site, Area).ShouldBeTrue();
        former.Reaches(Transfer.PlusDays(-1), Employer, Site, Area).ShouldBeTrue("the structure of that date: the handler first asks whether the scope reaches them today");
        former.Reaches(Transfer, Employer, Site, Area).ShouldBeFalse();
    }

    [Fact]
    public void A_manager_of_the_whole_chain_sees_the_workdays_whose_manager_of_the_date_is_under_them()
    {
        // A manager above the current one: their chain today includes the current manager.
        var chain = Reach(EmployeeScope.TeamOf(Id(9), ManagerReach.WholeChain), managers: [Id(9), Current]);

        chain.Reaches(Transfer, Employer, Site, null).ShouldBeTrue();
        chain.Reaches(Transfer.PlusDays(-1), Employer, Site, null).ShouldBeFalse();
    }

    [Fact]
    public void A_unit_of_the_scope_is_matched_against_the_structure_of_the_date()
    {
        var employer = Reach(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Employer, Employer)));
        var site = Reach(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.WorkSite, Site)));
        var area = Reach(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Department, Area)), departments: [Area, SubArea]);
        var team = Reach(EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Team, Team)));

        employer.Reaches(Transfer, Employer, OtherSite, null).ShouldBeTrue();
        employer.Reaches(Transfer, OtherEmployer, Site, Area).ShouldBeFalse("the employer of the labour relation of the date");
        site.Reaches(Transfer, OtherEmployer, Site, null).ShouldBeTrue();
        site.Reaches(Transfer, Employer, OtherSite, Area).ShouldBeFalse();
        area.Reaches(Transfer, Employer, Site, SubArea).ShouldBeTrue("with the departments under it");
        area.Reaches(Transfer, Employer, Site, null).ShouldBeFalse();
        team.Reaches(Transfer, Employer, Site, Area).ShouldBeTrue();
        team.Reaches(new LocalDate(2027, 3, 21), Employer, Site, Area).ShouldBeFalse("the membership ended the day before");
    }

    [Fact]
    public void The_whole_tenant_and_the_own_records_reach_every_date_and_nothing_reaches_none()
    {
        Reach(EmployeeScope.WholeTenant).Reaches(Transfer, OtherEmployer, OtherSite, null).ShouldBeTrue();
        Reach(EmployeeScope.OwnRecordsOf(Worker)).Reaches(Transfer, OtherEmployer, OtherSite, null).ShouldBeTrue();
        Reach(EmployeeScope.OwnRecordsOf(Current)).Reaches(Transfer, OtherEmployer, OtherSite, null).ShouldBeFalse("the records of another person");
        Reach(EmployeeScope.Nothing).Reaches(Transfer, Employer, Site, Area).ShouldBeFalse();
    }

    [Fact]
    public async Task The_reach_reads_the_chain_only_for_the_whole_chain_and_the_subtree_of_each_department_of_the_scope()
    {
        var filter = new ChainFilter([UnderCurrent]);
        var structure = new Subtrees(new Dictionary<Guid, IReadOnlyList<Guid>> { [Area] = [Area, SubArea] });

        var direct = await WorkdayReach.OfAsync(EmployeeScope.TeamOf(Current), Placements, filter, structure, TestContext.Current.CancellationToken);
        var chain = await WorkdayReach.OfAsync(
            EmployeeScope.TeamOf(Current, ManagerReach.WholeChain), Placements, filter, structure, TestContext.Current.CancellationToken);
        var area = await WorkdayReach.OfAsync(
            EmployeeScope.Within(new OrganizationUnit(AssignmentScope.Department, Area)), Placements, filter, structure, TestContext.Current.CancellationToken);
        var everyone = await WorkdayReach.OfAsync(EmployeeScope.WholeTenant, Placements, filter, structure, TestContext.Current.CancellationToken);

        direct.Managers.ShouldBe([Current]);
        chain.Managers.ShouldBe([Current, UnderCurrent], ignoreOrder: true);
        filter.Calls.ShouldBe(1, "only the whole chain reads who is under the manager");
        area.Departments.ShouldBe([Area, SubArea], ignoreOrder: true);
        (everyone.Managers.Count, everyone.Departments.Count).ShouldBe((0, 0));
        structure.Calls.ShouldBe(1);
    }

    private static WorkdayReach Reach(EmployeeScope scope, IEnumerable<EmployeeId>? managers = null, IEnumerable<Guid>? departments = null) =>
        new(scope, Placements, (managers ?? []).ToHashSet(), (departments ?? []).ToHashSet());

    private static EmployeeId Id(int value) => EmployeeId.From(new Guid(value, 0, 0x7000, [0x80, 0, 0, 0, 0, 0, 0, 0]));

    private sealed class ChainFilter(IReadOnlyList<EmployeeId> under) : IEmployeeScopeFilter
    {
        public int Calls { get; private set; }

        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => throw new NotSupportedException();

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(under);
        }
    }

    private sealed class Subtrees(IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> trees) : IReportStructure
    {
        public int Calls { get; private set; }

        public ValueTask<IReadOnlyList<Guid>> GetDepartmentSubtreeAsync(Guid department, CancellationToken cancellationToken)
        {
            Calls++;
            return ValueTask.FromResult(trees[department]);
        }

        public ValueTask<IReadOnlyList<TeamMembershipPeriod>> ListTeamMembershipsAsync(
            IReadOnlyCollection<Guid>? teams, DateInterval dates, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetDepartmentNamesAsync(IReadOnlyCollection<Guid> departments, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<IReadOnlyDictionary<Guid, string>> GetTeamNamesAsync(IReadOnlyCollection<Guid> teams, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<EvaluationClosingPolicies> GetLargestEvaluationClosingAsync(DateInterval dates, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
