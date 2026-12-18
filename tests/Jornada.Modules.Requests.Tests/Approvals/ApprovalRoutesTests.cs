using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

public sealed class ApprovalRoutesTests
{
    private static readonly Dictionary<string, decimal> NoFacts = [];

    [Fact]
    public void RN_200_the_direct_manager_in_force_when_the_subject_was_created_decides_the_first_level()
    {
        var frozen = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.ManagerOfManager)), NoFacts, Context());

        frozen.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Manager(G, ApproverKind.ManagerOfManager)]);
        frozen.Levels.Select(static level => level.Level).ShouldBe([(byte)1, (byte)2]);
    }

    [Fact]
    public void RN_200_a_level_with_a_threshold_applies_only_above_it_and_the_levels_that_apply_are_numbered_again()
    {
        RouteDefinition route = new(
            [
                new RouteLevel(1, Spec(ApproverKind.DirectManager)),
                new RouteLevel(2, Spec(ApproverKind.HrOfScope), new RouteThreshold("days", 10)),
                new RouteLevel(3, new ApproverSpec(ApproverKind.SpecificUser, S)),
            ],
            NoEscalation);

        var twelve = ApprovalRoutes.Freeze(route, new Dictionary<string, decimal> { ["days"] = 12 }, Context());
        var ten = ApprovalRoutes.Freeze(route, new Dictionary<string, decimal> { ["days"] = 10 }, Context());
        var unknown = ApprovalRoutes.Freeze(route, NoFacts, Context());

        twelve.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr, new Assignment(ApproverKind.SpecificUser, S)]);
        ten.Levels.Select(static level => (level.Level, level.Assignment)).ShouldBe([((byte)1, Manager(M)), ((byte)2, new Assignment(ApproverKind.SpecificUser, S))]);
        unknown.Levels.Count.ShouldBe(3);
    }

    [Fact]
    public void A_2_a_worker_without_a_manager_and_a_manager_without_one_send_their_levels_to_HR_of_the_scope()
    {
        var none = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.ManagerOfManager)), NoFacts, Context(Chart((K, M))));
        var top = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.ManagerOfManager)), NoFacts, Context(Chart((W, M))));

        none.Levels.Select(static level => level.Assignment).ShouldBe([Assignment.Hr, Assignment.Hr]);
        top.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
    }

    [Fact]
    public void RN_201_a_manager_who_asked_for_the_request_of_their_worker_passes_it_up_the_chain()
    {
        var frozen = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager)), NoFacts, Context(requester: Person(M)));
        var byUser = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager)), NoFacts, Context(requester: new Party(Person(M).User, null)));

        frozen.Levels[0].Assignment.ShouldBe(Manager(G, ApproverKind.ManagerOfManager));
        byUser.Levels[0].Assignment.ShouldBe(Manager(M), "a requester known only by their user is a different person from a manager known by their record");
    }

    [Fact]
    public void RN_201_the_same_person_on_two_levels_goes_up_to_the_next_one_only_when_the_policy_asks_for_distinct_approvers()
    {
        var route = Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.DirectManager), new ApproverSpec(ApproverKind.SpecificUser, Party.OfEmployee(M)));

        var distinct = ApprovalRoutes.Freeze(route, NoFacts, Context());
        var repeated = ApprovalRoutes.Freeze(route, NoFacts, Context(distinct: false));

        distinct.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Manager(G, ApproverKind.ManagerOfManager), Assignment.Hr]);
        repeated.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Manager(M), new Assignment(ApproverKind.SpecificUser, Party.OfEmployee(M))]);
    }

    [Fact]
    public void RN_201_with_a_conflict_on_every_level_each_level_goes_to_HR_and_never_to_the_worker_or_the_requester()
    {
        // M asked for the request of W and has no manager above: the manager, the manager above and the user the route names are all M.
        var route = Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.ManagerOfManager), new ApproverSpec(ApproverKind.SpecificUser, Person(M)));
        var selfRoute = Route(Spec(ApproverKind.DirectManager), new ApproverSpec(ApproverKind.SpecificUser, Person(W)));

        var frozen = ApprovalRoutes.Freeze(route, NoFacts, Context(Chart((W, M)), requester: Person(M)));
        var own = ApprovalRoutes.Freeze(selfRoute, NoFacts, Context(Chart((W, W))));

        frozen.Levels.Select(static level => level.Assignment).ShouldBe([Assignment.Hr, Assignment.Hr, Assignment.Hr]);
        own.Levels.Select(static level => level.Assignment).ShouldBe([Assignment.Hr, Assignment.Hr]);
    }

    [Fact]
    public void A_cycle_in_the_chart_of_managers_ends_in_HR_instead_of_going_round()
    {
        // M and G manage each other; M asked for it and G already decides the first level.
        var route = Route(new ApproverSpec(ApproverKind.SpecificUser, Party.OfEmployee(G)), Spec(ApproverKind.DirectManager));

        var frozen = ApprovalRoutes.Freeze(route, NoFacts, Context(Chart((W, M), (M, G), (G, M)), requester: Person(M)));

        frozen.Levels.Select(static level => level.Assignment).ShouldBe([new Assignment(ApproverKind.SpecificUser, Party.OfEmployee(G)), Assignment.Hr]);
    }

    [Fact]
    public void A_route_has_levels_in_order_from_one_and_its_first_level_has_no_condition()
    {
        Should.Throw<ArgumentException>(() => new RouteDefinition([], NoEscalation));
        Should.Throw<ArgumentException>(() => new RouteDefinition([new RouteLevel(2, Spec(ApproverKind.DirectManager))], NoEscalation));
        Should.Throw<ArgumentException>(() => new RouteDefinition([new RouteLevel(1, Spec(ApproverKind.HrOfScope), new RouteThreshold("days", 10))], NoEscalation));
        Should.Throw<ArgumentException>(() => new ApproverSpec(ApproverKind.SpecificUser));
        Should.Throw<ArgumentException>(() => new ApproverSpec(ApproverKind.DirectManager, S));
    }

    [Fact]
    public void RN_205_a_change_of_manager_moves_the_pending_levels_of_the_chain_and_keeps_the_decided_ones()
    {
        // A (M) → B (K) from the date of the change; K reports to T. Two requests wait for A on the first level; a third one A already approved waits for HR.
        var route = Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.HrOfScope));
        var chained = Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.ManagerOfManager));
        var before = Context();
        var after = Context(Chart((W, K), (K, T), (M, G)));

        var pending = ApprovalRoutes.AfterManagerChange(ApprovalRoutes.Freeze(route, NoFacts, before), 1, after, []);
        var atHr = ApprovalRoutes.AfterManagerChange(ApprovalRoutes.Freeze(route, NoFacts, before), 2, after, [Person(M)]);
        var derived = ApprovalRoutes.AfterManagerChange(ApprovalRoutes.Freeze(chained, NoFacts, before), 1, after, []);

        pending.Levels.Select(static level => level.Assignment).ShouldBe([Manager(K), Assignment.Hr]);
        atHr.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
        derived.Levels.Select(static level => level.Assignment).ShouldBe([Manager(K), Manager(T, ApproverKind.ManagerOfManager)]);
    }

    [Fact]
    public void RN_205_a_level_resolved_again_climbs_past_whoever_decided_an_earlier_one_also_by_delegation()
    {
        // L approved the first level by delegation of M; the new manager K reports to L.
        var frozen = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager), Spec(ApproverKind.ManagerOfManager)), NoFacts, Context());
        var after = Context(Chart((W, K), (K, L), (L, T)));

        var changed = ApprovalRoutes.AfterManagerChange(frozen, 2, after, [Person(L)]);

        changed.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Manager(T, ApproverKind.ManagerOfManager)]);
    }

    [Fact]
    public void RN_205_a_specific_user_after_the_level_that_changes_is_compared_again_with_the_new_approvers_before_it()
    {
        // K is named on the second level; the new manager of the worker is K. Before the change M decided nothing yet; M was named on the second
        // level of the other route and went to HR because M approves the first one.
        var namedK = Route(Spec(ApproverKind.DirectManager), new ApproverSpec(ApproverKind.SpecificUser, Party.OfEmployee(K)));
        var namedM = Route(Spec(ApproverKind.DirectManager), new ApproverSpec(ApproverKind.SpecificUser, Party.OfEmployee(M)));
        var after = Context(Chart((W, K), (K, T)));

        var frozenK = ApprovalRoutes.Freeze(namedK, NoFacts, Context());
        var frozenM = ApprovalRoutes.Freeze(namedM, NoFacts, Context());
        var changedK = ApprovalRoutes.AfterManagerChange(frozenK, 1, after, []);
        var changedM = ApprovalRoutes.AfterManagerChange(frozenM, 1, after, []);

        frozenK.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), new Assignment(ApproverKind.SpecificUser, Party.OfEmployee(K))]);
        changedK.Levels.Select(static level => level.Assignment).ShouldBe([Manager(K), Assignment.Hr]);
        changedK.Levels.Select(static level => level.Assignment).ShouldBe(ApprovalRoutes.Freeze(namedK, NoFacts, after).Levels.Select(static level => level.Assignment));
        frozenM.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
        changedM.Levels.Select(static level => level.Assignment).ShouldBe([Manager(K), new Assignment(ApproverKind.SpecificUser, Party.OfEmployee(M))]);
    }

    [Fact]
    public void RN_205_a_new_manager_who_asked_for_the_request_passes_it_up_the_chain()
    {
        var frozen = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager)), NoFacts, Context(requester: Person(K)));

        var changed = ApprovalRoutes.AfterManagerChange(frozen, 1, Context(Chart((W, K), (K, T)), requester: Person(K)), []);

        frozen.Levels[0].Assignment.ShouldBe(Manager(M));
        changed.Levels[0].Assignment.ShouldBe(Manager(T, ApproverKind.ManagerOfManager));
    }

    [Theory]
    [InlineData("direct_manager", true, RequestsVocabulary.DirectManager)]
    [InlineData("direct_manager", false, RequestsVocabulary.HrOfScope)]
    [InlineData("hr_of_scope", true, RequestsVocabulary.HrOfScope)]
    [InlineData(null, true, RequestsVocabulary.HrOfScope)]
    public void RN_161_the_first_level_of_BLK_F1_019_agrees_with_the_core_for_a_route_of_one_level(string? policy, bool hasManager, string kind)
    {
        var chart = hasManager ? Chart((W, M)) : Chart((K, M));
        var core = ApprovalRoutes.Freeze(Route(Spec(policy == "direct_manager" ? ApproverKind.DirectManager : ApproverKind.HrOfScope)), NoFacts, Context(chart));

        var first = ApprovalRoute.FirstLevel(policy, W, hasManager ? M : null);

        first.AssigneeKind.ShouldBe(kind);
        core.Levels[0].Assignment.Kind.ToString().ShouldBe(first.AssigneeKind);
        (core.Levels[0].Assignment.Approver is { } approver ? approver.Employee : null).ShouldBe(first.AssigneeEmployeeId);
    }

    [Fact]
    public void RN_201_a_worker_who_would_be_their_own_manager_goes_to_HR_in_the_first_level_of_BLK_F1_019_and_in_the_core()
    {
        var core = ApprovalRoutes.Freeze(Route(Spec(ApproverKind.DirectManager)), NoFacts, Context(Chart((W, W))));

        ApprovalRoute.FirstLevel(ApprovalRoute.DirectManagerPolicy, W, W).ShouldBe(new ApprovalAssignee(RequestsVocabulary.HrOfScope, null));
        core.Levels[0].Assignment.ShouldBe(Assignment.Hr);
    }

    [Fact]
    public void The_kinds_of_approver_and_the_statuses_of_a_step_are_the_values_of_their_columns_and_every_kind_of_the_port_has_a_route_kind()
    {
        Enum.GetNames<ApproverKind>().ShouldBe(RequestsVocabulary.AssigneeKinds);
        Enum.GetNames<StepStatus>().ShouldBe(RequestsVocabulary.StepStatuses);
        Enum.GetValues<ApprovalSubjectKind>().Select(RouteSubjectKinds.From).ShouldBe([RouteSubjectKind.PunchCorrection]);
    }
}
