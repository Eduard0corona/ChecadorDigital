using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The freezing of a route before the cutover and its canonical text (BLK-F2-004 part 4i-1; RN-200, RN-204; 06 ENT-ApprovalRouteSnapshot and «Corte de 19h
/// a 4i"; resolution of the owner on <c>PA-F2-004-43</c>): the mandatory levels only, the reference of <c>PunchCorrection</c> resolved by the caller with
/// what the key said, and one text for each value, with only ids and enumerations.
/// </summary>
public sealed class RouteFreezingTests
{
    private static readonly Guid PolicyValue = Guid.Parse("0199c000-0000-7000-8000-0000000004a1");

    private static RouteConfiguration Seeded(RouteSubjectKind kind) => RouteDefaults.All.Single(route => route.Kind == kind);

    private static readonly PolicyReferenceValue Direct = new(RouteRules.CorrectionApproverPolicy, PolicyValue, "direct_manager");

    [Fact]
    public void RN_200_the_route_of_a_correction_is_frozen_with_the_direct_manager_the_key_names_and_its_text_keeps_the_version_of_the_policy()
    {
        var frozen = RouteFreezing.BeforeCutover(Seeded(RouteSubjectKind.PunchCorrection), Spec(ApproverKind.DirectManager), Context());

        frozen.Levels.ShouldHaveSingleItem().Assignment.ShouldBe(Manager(M));
        FrozenRouteJson.Write(frozen, 1, Direct, optionalLevelsDeferred: true).ShouldBe(
            """{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":"0199c000-0000-7000-8000-0000000004a1","value":"direct_manager"},"assignee":"DirectManager","employeeId":"00000000-0000-7000-8000-000000000002","userId":null}],"escalation":{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null},"optionalLevelsDeferred":true}""");
    }

    [Fact]
    public void A_2_RN_161_without_a_manager_or_with_the_key_saying_HR_the_level_goes_to_HR_of_the_scope_and_the_text_says_what_the_route_asked_for()
    {
        // Without a manager the level the key gives to the direct manager goes to HR (A-2): the text keeps both, so RN-205 can resolve it again.
        var noManager = RouteFreezing.BeforeCutover(Seeded(RouteSubjectKind.PunchCorrection), Spec(ApproverKind.DirectManager), Context(Chart((K, M))));
        noManager.Levels.ShouldHaveSingleItem().Assignment.ShouldBe(Assignment.Hr);
        FrozenRouteJson.Write(noManager, 1, Direct with { ValueId = null }, optionalLevelsDeferred: true).ShouldStartWith(
            """{"levels":[{"level":1,"route":"DirectManager","policy":{"key":"Correction.employee_request_approver","valueId":null,"value":"direct_manager"},"assignee":"HrOfScope","employeeId":null,"userId":null}]""");

        // The key says hr_of_scope; and a worker without a placement that day has no value at all, which 19h sends to HR as well.
        var hr = RouteFreezing.BeforeCutover(Seeded(RouteSubjectKind.PunchCorrection), Spec(ApproverKind.HrOfScope), Context());
        hr.Levels.ShouldHaveSingleItem().Assignment.ShouldBe(Assignment.Hr);
        FrozenRouteJson.Write(hr, 1, new PolicyReferenceValue(RouteRules.CorrectionApproverPolicy, null, null), optionalLevelsDeferred: true).ShouldStartWith(
            """{"levels":[{"level":1,"route":"HrOfScope","policy":{"key":"Correction.employee_request_approver","valueId":null,"value":null},"assignee":"HrOfScope","employeeId":null,"userId":null}]""");
    }

    [Fact]
    public void RN_201_A_1_a_manager_who_is_the_requester_passes_the_level_up_the_chain()
    {
        var frozen = RouteFreezing.BeforeCutover(Seeded(RouteSubjectKind.PunchCorrection), Spec(ApproverKind.DirectManager), Context(requester: Person(M)));

        frozen.Levels.ShouldHaveSingleItem().Assignment.ShouldBe(Manager(G, ApproverKind.ManagerOfManager));
    }

    [Fact]
    public void Corte_de_19h_a_4i_an_optional_level_the_tenant_activated_is_not_applied_and_Leave_keeps_its_two_mandatory_levels()
    {
        // Vacation with the optional HR above 10 days (PA-F2-004-44): before the cutover only the manager decides, whatever the days.
        var vacation = Seeded(RouteSubjectKind.Vacation);
        var withOptional = vacation with { Levels = [.. vacation.Levels, new ConfiguredLevel(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 10))] };
        RouteRules.Validate(withOptional).ShouldBeEmpty("a version the API accepts (appliesAfterCutover)");
        var frozen = RouteFreezing.BeforeCutover(withOptional, null, Context());
        frozen.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M)]);
        FrozenRouteJson.Write(frozen, null, null, optionalLevelsDeferred: true).ShouldEndWith(""","optionalLevelsDeferred":true}""");

        // Leave has two mandatory levels: both are frozen (the consumer never opens such a flow before the cutover).
        RouteFreezing.BeforeCutover(Seeded(RouteSubjectKind.Leave), null, Context()).Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
    }

    [Fact]
    public void SUPUESTO_221_after_the_cutover_an_optional_level_applies_when_its_condition_holds_and_one_the_facts_cannot_evaluate_fails_closed()
    {
        // Vacation with the optional HR above 10 days (PA-F2-004-44), a version the API accepts.
        var vacation = Seeded(RouteSubjectKind.Vacation);
        var withOptional = vacation with { Levels = [.. vacation.Levels, new ConfiguredLevel(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 10))] };
        RouteRules.Validate(withOptional).ShouldBeEmpty();
        RouteFreezing.AfterCutover(withOptional, null, new Dictionary<string, decimal> { ["days"] = 12 }, Context())
            .Levels.Select(static level => (level.Level, level.Assignment)).ShouldBe([((byte)1, Manager(M)), ((byte)2, Assignment.Hr)]);
        RouteFreezing.AfterCutover(withOptional, null, new Dictionary<string, decimal> { ["days"] = 10 }, Context())
            .Levels.Select(static level => level.Assignment).ShouldBe([Manager(M)], "the threshold is strictly greater");

        // Without the fact (no contract gives the facts of a subject today): never guessed, never left out in silence.
        RouteFreezing.NoFacts.ShouldBeEmpty();
        var refused = Should.Throw<InvalidOperationException>(() => RouteFreezing.AfterCutover(withOptional, null, RouteFreezing.NoFacts, Context()));
        refused.Message.ShouldBe("An optional level of the route has a condition the facts of the subject cannot evaluate; the route is not frozen.");
        Should.Throw<InvalidOperationException>(
            () => RouteFreezing.AfterCutover(withOptional, null, new Dictionary<string, decimal> { ["minutes"] = 600 }, Context()), "another fact");

        // Control of the same shape: the same route before the cutover defers the optional level and never reads a fact.
        RouteFreezing.BeforeCutover(withOptional, null, Context()).Levels.Select(static level => level.Assignment).ShouldBe([Manager(M)]);
    }

    [Fact]
    public void SUPUESTO_221_after_the_cutover_a_correction_freezes_as_before_and_an_unconditional_level_after_the_mandatory_ones_is_frozen_too()
    {
        // The route of a correction has no optional level (PA-F2-004-44): after the cutover it freezes as before, and its text says nothing was deferred.
        var correction = Seeded(RouteSubjectKind.PunchCorrection);
        var after = RouteFreezing.AfterCutover(correction, Spec(ApproverKind.DirectManager), RouteFreezing.NoFacts, Context());
        var before = RouteFreezing.BeforeCutover(correction, Spec(ApproverKind.DirectManager), Context());
        after.Levels.ShouldBe(before.Levels);
        FrozenRouteJson.Write(after, 1, Direct, optionalLevelsDeferred: false).ShouldEndWith(""","optionalLevelsDeferred":false}""");

        // A level 2 without a condition, outside the closed set of the kind (only by SQL, as the integration test forges it): frozen after the cutover with
        // RN-201 over both levels, and deferred before it.
        var forged = correction with { Levels = [.. correction.Levels, new ConfiguredLevel(2, LevelAssignee.HrOfScope)] };
        RouteRules.Validate(forged).ShouldNotBeEmpty("no API nor seed writes it");
        RouteFreezing.AfterCutover(forged, Spec(ApproverKind.DirectManager), RouteFreezing.NoFacts, Context())
            .Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
        RouteFreezing.BeforeCutover(forged, Spec(ApproverKind.DirectManager), Context()).Levels.Select(static level => level.Assignment).ShouldBe([Manager(M)]);

        // Like before the cutover, a route that does not start with the mandatory levels of its kind, or a reference without its value, is refused.
        Should.Throw<ArgumentException>(() => RouteFreezing.AfterCutover(
            correction with { Levels = [new ConfiguredLevel(1, LevelAssignee.DirectManager)] }, Spec(ApproverKind.DirectManager), RouteFreezing.NoFacts, Context()));
        Should.Throw<ArgumentException>(() => RouteFreezing.AfterCutover(correction, null, RouteFreezing.NoFacts, Context()));
    }

    [Fact]
    public void SUPUESTO_224_after_the_cutover_every_level_resolves_over_the_whole_chart_and_a_chart_cut_at_the_first_manager_would_send_it_to_HR()
    {
        // The whole chain above the worker, W → M → G (nobody in conflict): what the consumer reads after the mark.
        var full = Chart((W, M), (M, G));
        var correction = Seeded(RouteSubjectKind.PunchCorrection);

        // (a) An optional ManagerOfManager resolves to G; (b) a level 2 DirectManager with require_distinct_approvers climbs to G; (c) with the reference
        // saying HR, an optional DirectManager still resolves to M.
        var managerOfManager = correction with { Levels = [.. correction.Levels, new ConfiguredLevel(2, LevelAssignee.ManagerOfManager)] };
        var directTwice = correction with { Levels = [.. correction.Levels, new ConfiguredLevel(2, LevelAssignee.DirectManager)] };
        RouteFreezing.AfterCutover(managerOfManager, Spec(ApproverKind.DirectManager), RouteFreezing.NoFacts, Context(full))
            .Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Manager(G, ApproverKind.ManagerOfManager)]);
        RouteFreezing.AfterCutover(directTwice, Spec(ApproverKind.DirectManager), RouteFreezing.NoFacts, Context(full))
            .Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Manager(G, ApproverKind.ManagerOfManager)]);
        RouteFreezing.AfterCutover(directTwice, Spec(ApproverKind.HrOfScope), RouteFreezing.NoFacts, Context(full))
            .Levels.Select(static level => level.Assignment).ShouldBe([Assignment.Hr, Manager(M)]);

        // Control of the same shape: the chart of one level (cut at M, or empty when the reference says HR) sends the same levels to HR.
        RouteFreezing.AfterCutover(managerOfManager, Spec(ApproverKind.DirectManager), RouteFreezing.NoFacts, Context(Chart((W, M))))
            .Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
        RouteFreezing.AfterCutover(directTwice, Spec(ApproverKind.DirectManager), RouteFreezing.NoFacts, Context(Chart((W, M))))
            .Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
        RouteFreezing.AfterCutover(directTwice, Spec(ApproverKind.HrOfScope), RouteFreezing.NoFacts, Context(new OrgChart(new Dictionary<Jornada.SharedKernel.EmployeeId, Jornada.SharedKernel.EmployeeId>())))
            .Levels.Select(static level => level.Assignment).ShouldBe([Assignment.Hr, Assignment.Hr]);
    }

    [Fact]
    public void A_route_that_does_not_start_with_the_mandatory_levels_of_its_kind_or_a_reference_without_its_value_is_refused()
    {
        var correction = Seeded(RouteSubjectKind.PunchCorrection);
        Should.Throw<ArgumentException>(() => RouteFreezing.BeforeCutover(
            correction with { Levels = [new ConfiguredLevel(1, LevelAssignee.DirectManager)] }, Spec(ApproverKind.DirectManager), Context()));
        Should.Throw<ArgumentException>(() => RouteFreezing.BeforeCutover(correction, null, Context()), "the reference is resolved with the value of its key");

        var frozen = RouteFreezing.BeforeCutover(correction, Spec(ApproverKind.DirectManager), Context());
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Write(frozen, 1, null, optionalLevelsDeferred: true));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Write(frozen, null, Direct, optionalLevelsDeferred: true));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Write(frozen, 2, Direct, optionalLevelsDeferred: true), "a level the route does not have");
    }

    [Fact]
    public void The_text_of_a_specific_user_names_both_the_user_of_the_route_and_whom_it_resolved_to_and_the_notice_without_escalation_has_no_window()
    {
        var route = new RouteDefinition(
            [new RouteLevel(1, new ApproverSpec(ApproverKind.SpecificUser, new Party(S.User, null)))],
            EscalationRule.NoticeOnly(new ApproverSpec(ApproverKind.HrOfScope)));
        var frozen = ApprovalRoutes.Freeze(route, new Dictionary<string, decimal>(), Context());

        FrozenRouteJson.Write(frozen, null, null, optionalLevelsDeferred: false).ShouldBe(
            """{"levels":[{"level":1,"route":"SpecificUser","routeUserId":"00000000-0000-7000-9000-000000000007","assignee":"SpecificUser","employeeId":null,"userId":"00000000-0000-7000-9000-000000000007"}],"escalation":{"mode":"NoticeOnly","notify":"HrOfScope"},"optionalLevelsDeferred":false}""");
    }

    [Fact]
    public void The_switch_of_part_4i_1_is_off_by_default()
    {
        new ApprovalFlowOptions().FreezeRoutes.ShouldBeFalse("19h keeps opening the steps until the gates of 4i are met");
        var options = new ApprovalFlowOptions();
        new ApprovalFlowOptionsSetup().Configure(options);
        options.FreezeRoutes.ShouldBeFalse("a container without configuration keeps the default");

        Duration.FromHours(48).ShouldBe(ApprovalRoute.DecisionWindow, "the step escalates as in 19h until part 4j reads the frozen rule");
    }

    [Fact]
    public void RN_200_a_date_without_ready_routes_says_whether_kinds_are_to_be_seeded_or_fall_in_a_gap_and_both_when_both_happen()
    {
        // Recommendation of the authorized assistant (comment 8205878449): a kind with versions never hides another without any, nor the other way round.
        OpenApprovalConsumer.Diagnose([], []).ShouldBe(OpenApprovalConsumer.ReadinessGap.None);
        OpenApprovalConsumer.Diagnose(["Vacation", "Overtime"], []).ShouldBe(OpenApprovalConsumer.ReadinessGap.NotSeeded, "nothing of the tenant: 1917");
        OpenApprovalConsumer.Diagnose(["Vacation", "Overtime"], ["Overtime", "Vacation"]).ShouldBe(OpenApprovalConsumer.ReadinessGap.NotCovered, "versions that do not reach the date: 1918");
        OpenApprovalConsumer.Diagnose(["Vacation", "Overtime"], ["Overtime"])
            .ShouldBe(OpenApprovalConsumer.ReadinessGap.NotSeeded | OpenApprovalConsumer.ReadinessGap.NotCovered, "both signals, never one for the two");
        OpenApprovalConsumer.Diagnose(["Vacation"], ["vacation"]).ShouldBe(OpenApprovalConsumer.ReadinessGap.NotSeeded, "the kinds compare as the binary collation does");
    }
}
