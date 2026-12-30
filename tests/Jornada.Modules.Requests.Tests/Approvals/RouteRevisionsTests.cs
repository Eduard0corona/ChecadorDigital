using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The revisions of a frozen route after a resolution again of RN-205 (BLK-F2-004 part 4i-2a; 06 ENT-ApprovalRouteSnapshot, «Resolución otra vez por
/// RN-205»; resolution of the owner on <c>PA-F2-004-46</c>): the next text changes only the approver of the level of the step, and only a step of the
/// greatest revision decides.
/// </summary>
public sealed class RouteRevisionsTests
{
    private static readonly PolicyReferenceValue Direct =
        new(RouteRules.CorrectionApproverPolicy, Guid.Parse("0199c000-0000-7000-8000-0000000004a1"), "direct_manager");

    private static FrozenRoute Correction(OrgChart? chart = null) =>
        RouteFreezing.BeforeCutover(RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.PunchCorrection), Spec(ApproverKind.DirectManager), Context(chart));

    private static FrozenRoute With(FrozenRoute route, byte level, Assignment next) =>
        route with { Levels = [.. route.Levels.Select(frozen => frozen.Level == level ? frozen with { Assignment = next } : frozen)] };

    [Fact]
    public void RN_205_the_next_revision_is_the_text_of_the_same_route_with_the_new_approver_and_keeps_the_policy_and_the_escalation()
    {
        var frozen = Correction();
        var opened = FrozenRouteJson.Write(frozen, 1, Direct, optionalLevelsDeferred: true);

        // To another manager, to HR of the scope and to a named user (a reassignment): what the level said, its policy and the escalation stay.
        foreach (var next in new[] { Manager(G), Manager(G, ApproverKind.ManagerOfManager), Assignment.Hr, new Assignment(ApproverKind.SpecificUser, S) })
        {
            FrozenRouteJson.Reassign(opened, 1, next).ShouldBe(FrozenRouteJson.Write(With(frozen, 1, next), 1, Direct, optionalLevelsDeferred: true), next.ToString());
        }

        FrozenRouteJson.Reassign(opened, 1, Manager(G)).ShouldBe(
            """{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":"0199c000-0000-7000-8000-0000000004a1","value":"direct_manager"},"assignee":"DirectManager","employeeId":"00000000-0000-7000-8000-000000000003","userId":null}],"escalation":{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null},"optionalLevelsDeferred":true}""");

        // From HR (A-2, no manager when it opened) to the first manager: the text of a revision is also the base of the next one.
        var hr = FrozenRouteJson.Write(Correction(Chart((K, M))), 1, Direct, optionalLevelsDeferred: true);
        FrozenRouteJson.Reassign(FrozenRouteJson.Reassign(hr, 1, Manager(M)), 1, Assignment.Hr).ShouldBe(hr);

        // A frozen route never keeps a delegation: the text of a delegated approver is the text of the approver.
        FrozenRouteJson.Reassign(opened, 1, Manager(G) with { DelegatedFrom = M }).ShouldBe(FrozenRouteJson.Reassign(opened, 1, Manager(G)));
    }

    [Fact]
    public void RN_205_only_the_level_of_the_step_changes_in_a_route_of_two_levels()
    {
        // Leave keeps its two mandatory levels (the consumer never opens it before the cutover; the text is still the same rule).
        var leave = RouteFreezing.BeforeCutover(RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.Leave), null, Context());
        var opened = FrozenRouteJson.Write(leave, null, null, optionalLevelsDeferred: true);

        FrozenRouteJson.Reassign(opened, 1, Manager(G)).ShouldBe(FrozenRouteJson.Write(With(leave, 1, Manager(G)), null, null, optionalLevelsDeferred: true));
        FrozenRouteJson.Reassign(opened, 2, new Assignment(ApproverKind.SpecificUser, S))
            .ShouldBe(FrozenRouteJson.Write(With(leave, 2, new Assignment(ApproverKind.SpecificUser, S)), null, null, optionalLevelsDeferred: true));
    }

    [Fact]
    public void A_text_that_is_not_a_frozen_route_or_does_not_have_the_level_of_the_step_fails_closed()
    {
        var opened = FrozenRouteJson.Write(Correction(), 1, Direct, optionalLevelsDeferred: true);

        Should.Throw<ArgumentException>(() => FrozenRouteJson.Reassign(opened, 2, Manager(G)), "a level the route does not have");
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Reassign("[]", 1, Manager(G)), "not an object");
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Reassign("""{"levels":{}}""", 1, Manager(G)), "levels that are not an array");
        Should.Throw<ArgumentException>(
            () => FrozenRouteJson.Reassign("""{"levels":[{"level":1},{"level":1}]}""", 1, Manager(G)), "a level twice");
    }

    [Fact]
    public void PA_F2_004_46_a_step_decides_only_with_the_greatest_revision_of_its_instance()
    {
        RouteRevisions.IsCurrent(0, 0).ShouldBeTrue("the opening, before any resolution again");
        RouteRevisions.IsCurrent(2, 2).ShouldBeTrue();
        RouteRevisions.IsCurrent(0, 1).ShouldBeFalse("a screen read before RN-205 never authorizes the former approver");
        RouteRevisions.IsCurrent(1, 2).ShouldBeFalse();
        RouteRevisions.IsCurrent(3, 2).ShouldBeFalse("a revision that is not committed is not current");
        RouteRevisions.IsCurrent(0, null).ShouldBeFalse("an instance without its frozen route fails closed");
        RouteRevisions.IsCurrent(null, 0).ShouldBeFalse("a step of an instance always names its revision");
    }
}
