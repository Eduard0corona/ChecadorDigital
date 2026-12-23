using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
using NodaTime;
using NodaTime.Text;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

public sealed class ApprovalDelegationsTests
{
    // Mariana (M) is on vacation from 10 to 20 May with Luis (L) as her delegate for permissions; Luis is in her team, and her manager is G.
    private static readonly LocalDate May10 = new(2027, 5, 10);
    private static readonly LocalDate May12 = new(2027, 5, 12);
    private static readonly LocalDate May20 = new(2027, 5, 20);

    private static readonly OrgChart Team = Chart((W, M), (L, M), (M, G), (G, T));

    private static ApprovalDelegation Vacation(bool reassignPending = false, bool ended = false, EmployeeId? from = null, EmployeeId? to = null) =>
        new(Guid.CreateVersion7(), from ?? M, to ?? L, May10, May20, new HashSet<RouteSubjectKind> { RouteSubjectKind.LateArrivalPermission }, reassignPending, ended);

    [Fact]
    public void RN_202_a_new_step_of_the_team_goes_to_the_delegate_by_delegation_of_the_manager()
    {
        var opened = ApprovalDelegations.Apply(Manager(M), RouteSubjectKind.LateArrivalPermission, May12, [Vacation()], Context(Team), []);

        opened.ShouldBe(new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), DelegatedFrom: M));
    }

    [Fact]
    public void RN_201_the_request_of_the_delegate_goes_to_the_manager_of_the_delegator_and_to_HR_when_there_is_none()
    {
        var context = Context(Team, subject: L);
        var top = Context(Chart((L, M)), subject: L);

        var opened = ApprovalDelegations.Apply(Manager(M), RouteSubjectKind.LateArrivalPermission, May12, [Vacation()], context, []);
        var withoutManager = ApprovalDelegations.Apply(Manager(M), RouteSubjectKind.LateArrivalPermission, May12, [Vacation()], top, []);

        opened.ShouldBe(Manager(G, ApproverKind.ManagerOfManager));
        withoutManager.ShouldBe(Assignment.Hr);
    }

    [Fact]
    public void RN_201_a_delegate_who_decided_an_earlier_level_passes_the_next_one_to_the_manager_of_the_delegator_when_approvers_must_differ()
    {
        Party[] earlier = [Party.OfEmployee(L)];

        var distinct = ApprovalDelegations.Apply(Manager(M), RouteSubjectKind.LateArrivalPermission, May12, [Vacation()], Context(Team), earlier);
        var repeated = ApprovalDelegations.Apply(Manager(M), RouteSubjectKind.LateArrivalPermission, May12, [Vacation()], Context(Team, distinct: false), earlier);

        distinct.ShouldBe(Manager(G, ApproverKind.ManagerOfManager));
        repeated.ShouldBe(new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), DelegatedFrom: M));
    }

    [Theory]
    [InlineData("2027-05-09", "LateArrivalPermission", false, false)]
    [InlineData("2027-05-10", "LateArrivalPermission", false, true)]
    [InlineData("2027-05-20", "LateArrivalPermission", false, true)]
    [InlineData("2027-05-21", "LateArrivalPermission", false, false)]
    [InlineData("2027-05-12", "Vacation", false, false)]
    [InlineData("2027-05-12", "LateArrivalPermission", true, false)]
    public void RN_202_a_delegation_applies_on_its_days_both_included_for_its_kinds_and_not_once_ended(string day, string kind, bool ended, bool delegated)
    {
        var on = LocalDatePattern.Iso.Parse(day).Value;

        var opened = ApprovalDelegations.Apply(Manager(M), Enum.Parse<RouteSubjectKind>(kind), on, [Vacation(ended: ended)], Context(Team), []);

        opened.ShouldBe(delegated ? new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), DelegatedFrom: M) : Manager(M));
    }

    [Fact]
    public void RN_202_a_delegation_does_not_chain_and_a_step_already_delegated_is_not_delegated_again()
    {
        var luisAway = Vacation(from: L, to: K);
        var delegated = new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), DelegatedFrom: M);

        var opened = ApprovalDelegations.Apply(Manager(M), RouteSubjectKind.LateArrivalPermission, May12, [Vacation(), luisAway], Context(Team), []);
        var again = ApprovalDelegations.Apply(delegated, RouteSubjectKind.LateArrivalPermission, May12, [luisAway], Context(Team), []);

        opened.ShouldBe(delegated);
        again.ShouldBeSameAs(delegated);
    }

    [Fact]
    public void RN_202_a_pending_step_moves_to_the_delegate_only_when_the_delegation_says_so_and_HR_is_never_delegated()
    {
        var context = Context(Team);

        ApprovalDelegations.Reassign(Vacation(), Manager(M), RouteSubjectKind.LateArrivalPermission, May12, context, []).ShouldBeNull();
        ApprovalDelegations.Reassign(Vacation(reassignPending: true), Manager(M), RouteSubjectKind.LateArrivalPermission, May12, context, [])
            .ShouldBe(new Assignment(ApproverKind.DirectManager, Party.OfEmployee(L), DelegatedFrom: M));
        ApprovalDelegations.Reassign(Vacation(reassignPending: true), Manager(G), RouteSubjectKind.LateArrivalPermission, May12, context, []).ShouldBeNull();
        ApprovalDelegations.Reassign(Vacation(reassignPending: true), Assignment.Hr, RouteSubjectKind.LateArrivalPermission, May12, context, []).ShouldBeNull();
    }

    [Fact]
    public void A_delegation_goes_to_another_person_between_ordered_dates_for_at_least_one_kind()
    {
        var kinds = new HashSet<RouteSubjectKind> { RouteSubjectKind.Vacation };

        Should.Throw<ArgumentException>(() => new ApprovalDelegation(Guid.CreateVersion7(), M, M, May10, May20, kinds, false));
        Should.Throw<ArgumentException>(() => new ApprovalDelegation(Guid.CreateVersion7(), M, L, May20, May10, kinds, false));
        Should.Throw<ArgumentException>(() => new ApprovalDelegation(Guid.CreateVersion7(), M, L, May10, May20, new HashSet<RouteSubjectKind>(), false));
    }
}
