using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The advance of an instance of a frozen route to its next level (BLK-F2-004 part 4i-3a; RN-200, RN-201, RN-204; <c>SUPUESTO</c> 209 and 210 of the note):
/// how many levels the current revision has, who the next one waits for as the frozen route keeps it, that approver checked again, and
/// <c>Approval.require_distinct_approvers</c> frozen with its provenance.
/// </summary>
public sealed class FrozenRouteAdvanceTests
{
    private static readonly Guid ValueId = Guid.Parse("0199c000-0000-7000-8000-0000000004a2");

    // Level 1: the direct manager M; level 2: the user S the route names.
    private static readonly FrozenRoute TwoLevels = new(
        [
            new FrozenLevel(1, Spec(ApproverKind.DirectManager), Manager(M)),
            new FrozenLevel(2, new ApproverSpec(ApproverKind.SpecificUser, S), new Assignment(ApproverKind.SpecificUser, S)),
        ],
        NoEscalation);

    private static readonly ConflictSet Conflicts = new(W, Person(W));

    [Fact]
    public void RN_204_an_approval_before_the_last_level_of_the_frozen_route_opens_the_next_one_and_a_rejection_or_the_last_approval_ends_it()
    {
        var text = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true);
        var count = FrozenRouteAdvance.LevelCount(text);
        count.ShouldBe(2);

        ApprovalChain.AfterDecision(1, count, ApprovalDecision.Approved).ShouldBe(new ChainOutcome(null, 2));
        ApprovalChain.AfterDecision(1, count, ApprovalDecision.Approved).Final.ShouldBeFalse("Final = false: the module waits for the last level");
        ApprovalChain.AfterDecision(2, count, ApprovalDecision.Approved).ShouldBe(new ChainOutcome(ApprovalDecision.Approved, null));
        ApprovalChain.AfterDecision(1, count, ApprovalDecision.Rejected).ShouldBe(new ChainOutcome(ApprovalDecision.Rejected, null));

        // A route of one level (19h, or a revision Backfilled) ends with its first decision.
        var backfilled = FrozenRouteJson.Backfilled([(1, Manager(M))]);
        ApprovalChain.AfterDecision(1, FrozenRouteAdvance.LevelCount(backfilled), ApprovalDecision.Approved).Final.ShouldBeTrue();
    }

    [Fact]
    public void SUPUESTO_210_the_next_approver_is_the_one_the_frozen_route_keeps_and_agrees_with_what_its_level_says()
    {
        var text = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true);
        FrozenRouteAdvance.FrozenApprover(text, 1).ShouldBe(Manager(M));
        FrozenRouteAdvance.FrozenApprover(text, 2).ShouldBe(new Assignment(ApproverKind.SpecificUser, S));

        // A level of HR, as frozen (an intention of HR, or A-2), waits for HR; a level without "route" (Backfilled) waits for who it names.
        var leave = RouteFreezing.BeforeCutover(RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.Leave), null, Context());
        FrozenRouteAdvance.FrozenApprover(FrozenRouteJson.Write(leave, null, null, optionalLevelsDeferred: true), 2).ShouldBe(Assignment.Hr);
        FrozenRouteAdvance.FrozenApprover(FrozenRouteJson.Backfilled([(1, Manager(G, ApproverKind.ManagerOfManager))]), 1)
            .ShouldBe(Manager(G, ApproverKind.ManagerOfManager));

        // An intention of HR or of a named user never passes to a manager, and a manager never to a named user: no writer leaves those shapes.
        string Forged(string level2) => text.Replace(
            $$"""{"level":2,"route":"SpecificUser","routeUserId":"{{S.User!.Value.Value:D}}","assignee":"SpecificUser","employeeId":"{{S.Employee!.Value.Value:D}}","userId":"{{S.User!.Value.Value:D}}"}""",
            level2,
            StringComparison.Ordinal);
        var manager = $$"""{"level":2,"route":"{0}","assignee":"DirectManager","employeeId":"{{G.Value:D}}","userId":null}""";
        Forged(manager.Replace("{0}", "DirectManager", StringComparison.Ordinal)).ShouldNotBe(text, "the level was replaced");
        FrozenRouteAdvance.FrozenApprover(Forged(manager.Replace("{0}", "DirectManager", StringComparison.Ordinal)), 2).ShouldBe(Manager(G), "control");
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.FrozenApprover(Forged(manager.Replace("{0}", "HrOfScope", StringComparison.Ordinal)), 2));
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.FrozenApprover(Forged(manager.Replace("{0}", "SpecificUser", StringComparison.Ordinal)), 2));
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.FrozenApprover(
            Forged($$"""{"level":2,"route":"SpecificUser","routeUserId":"{{User(8).Value:D}}","assignee":"SpecificUser","employeeId":null,"userId":"{{S.User!.Value.Value:D}}"}"""), 2));
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.FrozenApprover(
            Forged($$"""{"level":2,"route":"DirectManager","assignee":"SpecificUser","employeeId":null,"userId":"{{S.User!.Value.Value:D}}"}"""), 2));
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.FrozenApprover(Forged("""{"level":2,"route":"DirectManager","assignee":"DirectManager","employeeId":null,"userId":null}"""), 2));

        // Not a frozen route, a level it does not have, or levels out of order: it fails closed.
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.FrozenApprover(text, 3));
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.LevelCount("[]"));
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.LevelCount("""{"levels":[]}"""));
        Should.Throw<ArgumentException>(() => FrozenRouteAdvance.LevelCount(text.Replace("\"level\":2", "\"level\":3", StringComparison.Ordinal)));
    }

    [Fact]
    public void RN_201_the_next_approver_is_checked_again_and_goes_to_HR_never_to_a_manager_by_itself()
    {
        var named = new Assignment(ApproverKind.SpecificUser, S);

        // require_distinct_approvers frozen true: the named user who decided level 1 (known by their user) passes level 2 to HR; frozen false keeps it.
        FrozenRouteAdvance.Revalidate(named, Conflicts, [new Party(S.User, null)], requireDistinctApprovers: true, approverActive: true).ShouldBe(Assignment.Hr);
        FrozenRouteAdvance.Revalidate(named, Conflicts, [new Party(S.User, null)], requireDistinctApprovers: false, approverActive: true).ShouldBe(named);
        FrozenRouteAdvance.Revalidate(named, Conflicts, [Person(K)], requireDistinctApprovers: true, approverActive: true).ShouldBe(named, "control: another decider");

        // A manager kept by their record is the same person as the user who decided with that record.
        FrozenRouteAdvance.Revalidate(Manager(G), Conflicts, [Person(G)], requireDistinctApprovers: true, approverActive: true).ShouldBe(Assignment.Hr);
        FrozenRouteAdvance.Revalidate(Manager(G), Conflicts, [Person(M)], requireDistinctApprovers: true, approverActive: true).ShouldBe(Manager(G));

        // The worker or the requester never decides (RN-201 (1)), whatever the policy; a named user who is no longer an active member, neither.
        FrozenRouteAdvance.Revalidate(Manager(W), Conflicts, [], requireDistinctApprovers: false, approverActive: true).ShouldBe(Assignment.Hr);
        FrozenRouteAdvance.Revalidate(named, new ConflictSet(W, S), [], requireDistinctApprovers: false, approverActive: true).ShouldBe(Assignment.Hr);
        FrozenRouteAdvance.Revalidate(named, Conflicts, [], requireDistinctApprovers: false, approverActive: false).ShouldBe(Assignment.Hr);

        // HR stays HR; a frozen approver never carries a delegation into the new step (SUPUESTO 42).
        FrozenRouteAdvance.Revalidate(Assignment.Hr, Conflicts, [], requireDistinctApprovers: true, approverActive: true).ShouldBe(Assignment.Hr);
        FrozenRouteAdvance.Revalidate(Manager(G) with { DelegatedFrom = M }, Conflicts, [], requireDistinctApprovers: true, approverActive: true).ShouldBe(Manager(G));
    }

    [Fact]
    public void SUPUESTO_209_require_distinct_approvers_is_frozen_with_its_provenance_and_read_from_the_route_never_from_the_policy_of_the_day()
    {
        // The value and its org.PolicyValue, or true marked provisional without a placement.
        ApprovalRoute.DistinctApprovers(new ApprovalPolicies(false, ValueId)).ShouldBe(new DistinctApproversValue(ValueId, false, false));
        ApprovalRoute.DistinctApprovers(new ApprovalPolicies(true)).ShouldBe(new DistinctApproversValue(null, true, false));
        ApprovalRoute.DistinctApprovers(null).ShouldBe(new DistinctApproversValue(null, true, true));

        var opened = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true, new DistinctApproversValue(ValueId, false, false));
        opened.ShouldBe(
            """{"levels":[{"level":1,"route":"DirectManager","assignee":"DirectManager","employeeId":"00000000-0000-7000-8000-000000000002","userId":null},{"level":2,"route":"SpecificUser","routeUserId":"00000000-0000-7000-9000-000000000007","assignee":"SpecificUser","employeeId":"00000000-0000-7000-8000-000000000007","userId":"00000000-0000-7000-9000-000000000007"}],"escalation":{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":[],"leadBeforeStart":null},"optionalLevelsDeferred":true,"distinctApprovers":{"key":"Approval.require_distinct_approvers","valueId":"0199c000-0000-7000-8000-0000000004a2","value":false,"provisional":false}}""");
        FrozenRouteJson.RequireDistinctApprovers(opened).ShouldBeFalse();

        // A revision keeps it (RN-205 copies the text), so every resolution of the instance reads the same value.
        FrozenRouteJson.RequireDistinctApprovers(FrozenRouteJson.Reassign(opened, 1, Manager(G))).ShouldBeFalse();

        var provisional = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true, new DistinctApproversValue(null, true, true));
        provisional.ShouldEndWith(""","distinctApprovers":{"key":"Approval.require_distinct_approvers","valueId":null,"value":true,"provisional":true}}""");
        FrozenRouteJson.RequireDistinctApprovers(provisional).ShouldBeTrue();

        // A text without it (before part 4i-3a, or Backfilled) reads the strictest value; a malformed one fails closed.
        FrozenRouteJson.RequireDistinctApprovers(FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true)).ShouldBeTrue();
        FrozenRouteJson.RequireDistinctApprovers(FrozenRouteJson.Backfilled([(1, Manager(M))])).ShouldBeTrue();
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(opened.Replace("\"value\":false", "\"value\":\"false\"", StringComparison.Ordinal)));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers("""{"levels":[],"distinctApprovers":true}"""));
    }
}
