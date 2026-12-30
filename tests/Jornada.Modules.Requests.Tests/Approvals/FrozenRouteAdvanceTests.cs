using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.SharedKernel;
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
        FrozenRouteJson.RequireDistinctApprovers(opened, rootBackfilled: false, []).ShouldBeFalse("an explicit false is legitimate");

        // A revision keeps it (RN-205 and the backfill copy the text, never the revision 0), so every resolution of the instance reads the same value.
        FrozenRouteJson.RequireDistinctApprovers(opened, rootBackfilled: false, [FrozenRouteJson.Reassign(opened, 1, Manager(G))]).ShouldBeFalse();
        FrozenRouteJson.RequireDistinctApprovers(opened, rootBackfilled: false, [FrozenRouteJson.Reconstruct(opened, 2, Assignment.Hr)]).ShouldBeFalse();

        var provisional = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true, new DistinctApproversValue(null, true, true));
        provisional.ShouldEndWith(""","distinctApprovers":{"key":"Approval.require_distinct_approvers","valueId":null,"value":true,"provisional":true}}""");
        FrozenRouteJson.RequireDistinctApprovers(provisional, rootBackfilled: false, []).ShouldBeTrue();
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true, new DistinctApproversValue(null, false, true)));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true, new DistinctApproversValue(ValueId, true, true)));

        // A Backfilled revision 0 reads the strictest value without it; a malformed one fails closed.
        FrozenRouteJson.RequireDistinctApprovers(FrozenRouteJson.Backfilled([(1, Manager(M))]), rootBackfilled: true, []).ShouldBeTrue();
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(opened.Replace("\"value\":false", "\"value\":\"false\"", StringComparison.Ordinal), false, []));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers("""{"levels":[],"distinctApprovers":true}""", false, []));
    }

    [Fact]
    public void SUPUESTO_216_the_frozen_require_distinct_approvers_is_accredited_whole_from_the_revision_0_and_every_later_revision_keeps_it()
    {
        // Recommendation of the authorized assistant, comment 8230320059. Controls: an explicit false, a provisional true, a default true without valueId.
        var opened = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true, new DistinctApproversValue(ValueId, false, false));
        FrozenRouteJson.RequireDistinctApprovers(opened, false, []).ShouldBeFalse();
        var byDefault = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true, new DistinctApproversValue(null, true, false));
        FrozenRouteJson.RequireDistinctApprovers(byDefault, false, []).ShouldBeTrue();

        // A revision 0 Opened without the property fails closed (no environment froze routes before part 4i-3a); a Backfilled one reads true, and only
        // with its mark; a Backfilled one never carries it (the backfill never writes it), and an Opened one never carries the mark.
        var legacy = FrozenRouteJson.Write(TwoLevels, null, null, optionalLevelsDeferred: true);
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(legacy, false, []));
        var backfilled = FrozenRouteJson.Backfilled([(1, Manager(M))]);
        FrozenRouteJson.RequireDistinctApprovers(backfilled, true, []).ShouldBeTrue();
        FrozenRouteJson.RequireDistinctApprovers(backfilled, true, [FrozenRouteJson.Reconstruct(backfilled, 1, Manager(G))]).ShouldBeTrue("control: a later revision without it");
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(backfilled, false, []), "the mark of the backfill on an Opened revision 0");
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(legacy, true, []), "a Backfilled revision 0 without its mark");
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(
            backfilled.Replace("\"backfilled\":true", "\"backfilled\":true,\"distinctApprovers\":" + Distinct("null", "true", "false"), StringComparison.Ordinal), true, []));

        // Malformed: each rule of the shape, with the same text otherwise as the control.
        string With(string distinct) => opened[..opened.IndexOf(",\"distinctApprovers\"", StringComparison.Ordinal)] + ",\"distinctApprovers\":" + distinct + "}";
        FrozenRouteJson.RequireDistinctApprovers(With(Distinct($"\"{ValueId:D}\"", "false", "false")), false, []).ShouldBeFalse("control of the same shape");
        string[] malformed =
        [
            "true",
            "{}",
            Distinct("null", "true", "false")[..^1] + ",\"extra\":1}",
            """{"key":"Approval.require_distinct_approvers","valueId":null,"value":true}""",
            """{"key":"Approval.require_distinct_approvers","value":true,"provisional":false,"other":null}""",
            Distinct("null", "true", "false").Replace("Approval.require_distinct_approvers", "approval.require_distinct_approvers", StringComparison.Ordinal),
            Distinct("null", "true", "false").Replace("\"Approval.require_distinct_approvers\"", "1", StringComparison.Ordinal),
            Distinct("\"not-an-id\"", "false", "false"),
            Distinct($"\"{ValueId:N}\"", "false", "false"),
            Distinct("1", "false", "false"),
            Distinct("null", "\"true\"", "false"),
            Distinct("null", "1", "false"),
            Distinct("null", "true", "null"),
            Distinct("null", "false", "true"),
            Distinct($"\"{ValueId:D}\"", "true", "true"),
        ];
        foreach (var distinct in malformed)
        {
            Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(With(distinct), false, []), distinct);
        }

        // A later revision with another value or another provenance than the revision 0, or without it, fails closed; the identical object passes.
        var reassigned = FrozenRouteJson.Reassign(opened, 1, Manager(G));
        FrozenRouteJson.RequireDistinctApprovers(opened, false, [reassigned, FrozenRouteJson.Reassign(reassigned, 2, Assignment.Hr)]).ShouldBeFalse();
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(opened, false, [reassigned.Replace("\"value\":false", "\"value\":true", StringComparison.Ordinal)]));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(opened, false, [reassigned.Replace($"\"{ValueId:D}\"", "null", StringComparison.Ordinal)]));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(opened, false, [FrozenRouteJson.Reassign(legacy, 1, Manager(G))]));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.RequireDistinctApprovers(backfilled, true, [FrozenRouteJson.Reconstruct(backfilled, 1, Manager(G))[..^1] + "," + "\"distinctApprovers\":" + Distinct("null", "true", "false") + "}"]));

        // The value is read from the revision 0, never from the current revision: a later revision never turns it off.
        FrozenRouteJson.RequireDistinctApprovers(byDefault, false, [FrozenRouteJson.Reassign(byDefault, 1, Manager(G))]).ShouldBeTrue();
    }

    [Fact]
    public void SUPUESTO_214_an_approver_known_only_by_their_record_abstains_to_HR_when_an_earlier_decider_has_no_record_that_resolves_today()
    {
        // Recommendation of the authorized assistant, comment 8230320059: the record of today only adds a conflict, it never proves two people different.
        var unresolved = new Party(User(9), null);
        FrozenRouteAdvance.Revalidate(Manager(G), Conflicts, [unresolved], requireDistinctApprovers: true, approverActive: true).ShouldBe(Assignment.Hr);

        // Controls of the same shape: the earlier decider with a record of today that is another one keeps the frozen manager; without
        // require_distinct_approvers nothing is compared; an approver named by their user is told apart by the user kept with the decision.
        FrozenRouteAdvance.Revalidate(Manager(G), Conflicts, [Person(K)], requireDistinctApprovers: true, approverActive: true).ShouldBe(Manager(G));
        FrozenRouteAdvance.Revalidate(Manager(G), Conflicts, [unresolved], requireDistinctApprovers: false, approverActive: true).ShouldBe(Manager(G));
        var named = new Assignment(ApproverKind.SpecificUser, S);
        FrozenRouteAdvance.Revalidate(named, Conflicts, [unresolved], requireDistinctApprovers: true, approverActive: true).ShouldBe(named);
        FrozenRouteAdvance.Revalidate(named, Conflicts, [new Party(S.User, null)], requireDistinctApprovers: true, approverActive: true).ShouldBe(Assignment.Hr);
    }

    [Fact]
    public void SUPUESTO_215_the_history_of_the_instance_is_accredited_before_deciding_and_an_approval_is_never_inferred()
    {
        // Recommendation of the authorized assistant, comment 8230320059. Control: level 1 approved by K, a replacement of RN-205 superseded, level 2 pending.
        var level2 = Step(2, InstanceStepStatus.Pending);
        var approved = Step(1, InstanceStepStatus.Approved, User(6));
        var superseded = Step(1, InstanceStepStatus.Superseded);
        FrozenRouteAdvance.AccreditHistory(level2, [superseded, approved, level2], 2).ShouldBe([User(6)]);
        var first = Step(1, InstanceStepStatus.Pending);
        FrozenRouteAdvance.AccreditHistory(first, [superseded, first], 2).ShouldBeEmpty();
        var level3 = Step(3, InstanceStepStatus.Pending);
        FrozenRouteAdvance.AccreditHistory(level3, [Step(2, InstanceStepStatus.Approved, User(6)), approved, level3], 3).ShouldBe([User(6), User(6)], "in order of level");

        IReadOnlyCollection<InstanceStep>[] broken =
        [
            [level2],
            [superseded, level2],
            [approved with { SubjectEmployeeId = K }, level2],
            [approved with { RequesterUserId = User(8) }, level2],
            [approved with { SubjectId = Guid.CreateVersion7() }, level2],
            [approved with { SubjectType = "Other" }, level2],
            [approved with { SubjectModule = "Other" }, level2],
            [approved, Step(1, InstanceStepStatus.Rejected, User(8)), level2],
            [approved, Step(1, InstanceStepStatus.Cancelled), level2],
            [approved, Step(1, InstanceStepStatus.Approved, User(8)), level2],
            [approved with { DecidedBy = null }, level2],
            [approved with { DecidedAtUtc = null }, level2],
            [approved, Step(2, InstanceStepStatus.Approved, User(8)), level2],
            [approved, Step(3, InstanceStepStatus.Approved, User(8)), level2],
            [approved, Step(1, InstanceStepStatus.Pending), level2],
            [approved],
            [approved, level2, level2],
        ];
        foreach (var instance in broken)
        {
            var refusal = Should.Throw<InvalidOperationException>(() => FrozenRouteAdvance.AccreditHistory(level2, instance, 2));
            refusal.Message.ShouldNotContain(level2.Id.ToString(), Case.Insensitive, "the message names no id");
        }

        Should.Throw<InvalidOperationException>(() => FrozenRouteAdvance.AccreditHistory(level2, [approved, level2], 1), "a level the revision does not have");
        Should.Throw<InvalidOperationException>(() => FrozenRouteAdvance.AccreditHistory(level2 with { Status = InstanceStepStatus.Approved }, [approved, level2], 2));
    }

    private static readonly Guid Subject = Guid.Parse("0199c000-0000-7000-8000-0000000004a3");

    private static InstanceStep Step(byte level, InstanceStepStatus status, UserId? decidedBy = null) => new(
        Guid.CreateVersion7(),
        "TimeTracking",
        "PunchCorrection",
        Subject,
        W,
        User(1),
        level,
        status,
        decidedBy,
        decidedBy is null ? null : new DateTime(2027, 1, 16, 3, 30, 0, DateTimeKind.Utc));

    // The "distinctApprovers" object with its key and the given valueId, value and provisional, as JSON texts.
    private static string Distinct(string valueId, string value, string provisional) =>
        $$"""{"key":"Approval.require_distinct_approvers","valueId":{{valueId}},"value":{{value}},"provisional":{{provisional}}}""";
}
