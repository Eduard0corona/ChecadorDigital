using Jornada.Modules.Requests.Domain.Approvals;
using NodaTime;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The levels of each kind, the validation of a route, the seeded routes and the most specific route of a worker (06 ENT-ApprovalRoute; 02 §5.3; RN-161,
/// RN-200, RN-203; PA-F2-004-43, PA-F2-004-44 and PA-F2-004-50; BLK-F2-004 part 4h-1).
/// </summary>
public sealed class RouteRulesTests
{
    private static readonly EscalationRule Hr48 = new(Duration.FromHours(48), EscalationClock.Business, [Spec(ApproverKind.HrOfScope)]);

    [Fact]
    public void PA_F2_004_44_the_twelve_seeded_routes_have_only_their_mandatory_levels_the_values_of_RN_203_and_pass_the_validation()
    {
        RouteDefaults.All.Select(static route => route.Kind).ShouldBe(Enum.GetValues<RouteSubjectKind>(), "one per SubjectKind of 06");
        foreach (var route in RouteDefaults.All)
        {
            RouteRules.Validate(route).ShouldBeEmpty(route.Kind.ToString());
            route.Levels.ShouldAllBe(static level => level.When == null, "06: a mandatory level never takes a condition");
            RouteJson.ReadLevels(RouteJson.WriteLevels(route.Levels)).ShouldNotBeNull();
            RouteJson.ReadEscalation(RouteJson.WriteEscalation(route.Escalation)).ShouldNotBeNull();
        }

        string Texts(RouteSubjectKind kind)
        {
            var route = RouteDefaults.All.Single(route => route.Kind == kind);
            return $"{RouteJson.WriteLevels(route.Levels)} {RouteJson.WriteEscalation(route.Escalation)}";
        }

        Texts(RouteSubjectKind.Leave).ShouldBe(
            """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope"}] {"mode":"Escalation","window":"PT24H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""",
            "06: boss and HR, both mandatory and unconditional");
        Texts(RouteSubjectKind.MedicalLeave).ShouldBe("""[{"level":1,"assignee":"HrOfScope"}] {"mode":"NoticeOnly","notify":"HrOfScope"}""", "PA-F2-004-50");
        Texts(RouteSubjectKind.PunchCorrection).ShouldBe(
            """[{"level":1,"assignee":"PolicyReference","policy":"Correction.employee_request_approver"}] {"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""");
        Texts(RouteSubjectKind.LateArrivalPermission).ShouldBe(
            """[{"level":1,"assignee":"DirectManager"}] {"mode":"Escalation","window":"PT2H","clock":"Natural","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":"PT60M"}""");
        Texts(RouteSubjectKind.Vacation).ShouldEndWith("""{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":null}""");
        Texts(RouteSubjectKind.Overtime).ShouldEndWith("""{"mode":"Escalation","window":"PT4H","clock":"Business","destinations":["ManagerOfManager"],"leadBeforeStart":null}""");
        Texts(RouteSubjectKind.BusinessTrip).ShouldEndWith("""{"mode":"Escalation","window":"PT24H","clock":"Business","destinations":["ManagerOfManager"],"leadBeforeStart":null}""");
    }

    [Fact]
    public void RF_ADM_009_an_optional_level_is_activated_only_with_a_threshold_of_the_catalogue_of_its_kind()
    {
        RouteConfiguration Vacation(ConfiguredLevel second) =>
            new(RouteSubjectKind.Vacation, [new(1, LevelAssignee.DirectManager), second], Hr48);

        RouteRules.Validate(Vacation(new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 10)))).ShouldBeEmpty("vacaciones > 10 días → + RH");
        Fields(Vacation(new(2, LevelAssignee.HrOfScope))).ShouldBe(["levels[1].when"], "PA-F2-004-44: no «siempre» by omission");
        Fields(Vacation(new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("hours", 10)))).ShouldBe(["levels[1].when"], "a fact outside the catalogue");
        Fields(Vacation(new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 1.5m)))).ShouldBe(["levels[1].when"]);
        Fields(Vacation(new(2, LevelAssignee.ManagerOfManager, when: new RouteThreshold("days", 10)))).ShouldBe(["levels[1].assignee"], "06: the RH of vacation is always HrOfScope");

        // The 2nd level of overtime takes the manager of the manager, HR or a specific user (SUPUESTO of 06), never the direct manager nor a reference.
        foreach (var assignee in new[] { LevelAssignee.ManagerOfManager, LevelAssignee.HrOfScope })
        {
            RouteRules.Validate(new RouteConfiguration(
                RouteSubjectKind.Overtime,
                [new(1, LevelAssignee.DirectManager), new(2, assignee, when: new RouteThreshold("minutes", 120))],
                RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.Overtime).Escalation)).ShouldBeEmpty();
        }

        RouteRules.Validate(new RouteConfiguration(
            RouteSubjectKind.OvertimeRatification,
            [new(1, LevelAssignee.DirectManager), new(2, LevelAssignee.SpecificUser, User(7), when: new RouteThreshold("minutes", 60))],
            Hr48)).ShouldBeEmpty();

        // A justification has no fact in the catalogue: its optional level cannot be activated, and the limitation is in the note.
        Fields(new RouteConfiguration(
            RouteSubjectKind.Justification,
            [new(1, LevelAssignee.DirectManager), new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 1))],
            Hr48)).ShouldBe(["levels[1].when"]);
    }

    [Fact]
    public void PA_F2_004_50_a_level_outside_the_two_classes_or_a_mandatory_one_removed_replaced_or_conditioned_is_refused()
    {
        var leave = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.Leave);
        Fields(leave with { Levels = [.. leave.Levels, new(3, LevelAssignee.SpecificUser, User(7))] }).ShouldBe(["levels[2]"], "06: un nivel 3 SpecificUser en Leave");
        Fields(leave with { Levels = [.. leave.Levels, new(3, LevelAssignee.SpecificUser, User(7), when: new RouteThreshold("days", 3))] })
            .ShouldBe(["levels[2]"], "con o sin when");
        Fields(leave with { Levels = [leave.Levels[0]] }).ShouldBe(["levels"], "the HR of Leave is not removed");
        Fields(leave with { Levels = [leave.Levels[0], new(2, LevelAssignee.ManagerOfManager)] }).ShouldBe(["levels[1].assignee"], "nor replaced");
        Fields(leave with { Levels = [leave.Levels[0], new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("days", 3))] }).ShouldBe(["levels[1].when"]);
        Fields(leave with { Levels = [leave.Levels[0], new(3, LevelAssignee.HrOfScope)] }).ShouldContain("levels[1].level");

        var late = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.LateArrivalPermission);
        Fields(late with { Levels = [.. late.Levels, new(2, LevelAssignee.ManagerOfManager, when: new RouteThreshold("days", 1))] })
            .ShouldBe(["levels[1]"], "06: un nivel 2 ManagerOfManager en LateArrivalPermission");
        Fields(late with { Levels = [new(1, LevelAssignee.HrOfScope)] }).ShouldBe(["levels[0].assignee"]);
        Fields(late with { Levels = [] }).ShouldBe(["levels"]);
    }

    [Fact]
    public void PA_F2_004_43_level_1_of_PunchCorrection_is_always_the_reference_and_no_other_route_takes_one()
    {
        var correction = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.PunchCorrection);
        Fields(correction with { Levels = [new(1, LevelAssignee.DirectManager)] }).ShouldBe(["levels[0].assignee"], "the route does not choose another first approver");
        Fields(correction with { Levels = [new(1, LevelAssignee.PolicyReference, policy: "Correction.other")] }).ShouldBe(["levels[0].assignee"]);
        Fields(correction with { Levels = [.. correction.Levels, new(2, LevelAssignee.HrOfScope)] }).ShouldBe(["levels[1]"]);

        var trip = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.BusinessTrip);
        Fields(trip with { Levels = [.. correction.Levels] }).ShouldBe(["levels[0].assignee"]);

        // Frozen, the reference is what the key says (RN-161), resolved by the caller with the criterion of 19h.
        var frozen = ApprovalRoutes.Freeze(correction.ToDefinition(Spec(ApproverKind.DirectManager)), new Dictionary<string, decimal>(), Context());
        frozen.Levels.Single().Assignment.ShouldBe(Manager(M));
        Should.Throw<ArgumentException>(() => correction.ToDefinition());
    }

    [Fact]
    public void PA_F2_004_50_the_notice_without_escalation_is_only_for_MedicalLeave_and_MedicalLeave_never_gets_a_window()
    {
        var notice = EscalationRule.NoticeOnly(Spec(ApproverKind.HrOfScope));
        foreach (var route in RouteDefaults.All.Where(static route => route.Kind != RouteSubjectKind.MedicalLeave))
        {
            Fields(route with { Escalation = notice }).ShouldBe(["escalation.mode"], route.Kind.ToString());
        }

        var medical = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.MedicalLeave);
        Fields(medical with { Escalation = Hr48 }).ShouldBe(["escalation.mode"], "RN-203: no window is invented for it");
        Fields(medical with { Escalation = EscalationRule.NoticeOnly(Spec(ApproverKind.ManagerOfManager)) }).ShouldBe(["escalation.mode"]);
    }

    [Fact]
    public void RN_203_at_most_two_escalations_between_the_manager_of_the_manager_and_HR_and_the_lead_only_in_the_three_permissions()
    {
        var vacation = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.Vacation);
        EscalationRule With(params ApproverKind[] destinations) => new(Duration.FromHours(48), EscalationClock.Business, [.. destinations.Select(Spec)]);

        Fields(vacation with { Escalation = With(ApproverKind.ManagerOfManager, ApproverKind.HrOfScope, ApproverKind.ManagerOfManager) })
            .ShouldBe(["escalation.destinations"], "RN-203: un tercer escalamiento");
        Fields(vacation with { Escalation = With() }).ShouldBe(["escalation.destinations"], "an Escalation that never escalates");
        Fields(vacation with { Escalation = With(ApproverKind.HrOfScope, ApproverKind.HrOfScope) }).ShouldBe(["escalation.destinations"]);
        Fields(vacation with { Escalation = With(ApproverKind.DirectManager) }).ShouldBe(["escalation.destinations"]);
        RouteRules.Validate(vacation with { Escalation = With(ApproverKind.HrOfScope) }).ShouldBeEmpty();

        var lead = new EscalationRule(Duration.FromHours(2), EscalationClock.Natural, [Spec(ApproverKind.HrOfScope)], Duration.FromMinutes(30));
        Fields(vacation with { Escalation = lead }).ShouldBe(["escalation.leadBeforeStart"]);
        RouteRules.Validate(RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.HourlyLeave) with { Escalation = lead }).ShouldBeEmpty();
        Should.Throw<ArgumentException>(() => new EscalationRule(Duration.Zero, EscalationClock.Business, [Spec(ApproverKind.HrOfScope)]), "a window is positive");
    }

    [Fact]
    public void RF_ADM_009_CA2_a_route_of_vacation_over_ten_days_with_HR_goes_through_the_manager_and_then_HR_for_twelve_days()
    {
        var route = new RouteConfiguration(
            RouteSubjectKind.Vacation,
            RouteJson.ReadLevels("""[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]""").ShouldNotBeNull(),
            Hr48);
        RouteRules.Validate(route).ShouldBeEmpty();

        var twelve = ApprovalRoutes.Freeze(route.ToDefinition(), new Dictionary<string, decimal> { ["days"] = 12 }, Context());
        twelve.Levels.Select(static level => level.Assignment).ShouldBe([Manager(M), Assignment.Hr]);
        ApprovalRoutes.Freeze(route.ToDefinition(), new Dictionary<string, decimal> { ["days"] = 10 }, Context()).Levels.Count.ShouldBe(1);
    }

    [Fact]
    public void RN_200_the_route_of_a_policy_group_wins_over_the_one_of_the_employer_and_this_over_the_one_of_the_tenant()
    {
        Guid employer = new("10000000-0000-7000-8000-000000000001"), otherEmployer = new("10000000-0000-7000-8000-000000000002");
        Guid low = new("20000000-0000-7000-8000-000000000001"), high = new("20000000-0000-7000-8000-000000000002");
        RouteCandidate tenant = new(Guid.NewGuid(), 1, RouteScopeType.Tenant, null);
        RouteCandidate ofEmployer = new(Guid.NewGuid(), 3, RouteScopeType.Employer, employer);
        RouteCandidate ofOtherEmployer = new(Guid.NewGuid(), 1, RouteScopeType.Employer, otherEmployer);
        RouteCandidate ofLow = new(Guid.NewGuid(), 1, RouteScopeType.PolicyGroup, low);
        RouteCandidate ofHigh = new(Guid.NewGuid(), 2, RouteScopeType.PolicyGroup, high);
        RouteCandidate[] all = [tenant, ofEmployer, ofOtherEmployer, ofLow, ofHigh];

        RouteScopes.MostSpecific(all, employer, [new(low, 1), new(high, 5)]).ShouldBe(ofHigh, "the group with the highest priority (RN-220)");
        RouteScopes.MostSpecific(all, employer, [new(low, 5), new(high, 5)]).ShouldBe(ofLow, "on the same priority, the lowest id");
        RouteScopes.MostSpecific(all, employer, []).ShouldBe(ofEmployer, "no group of theirs has a route");
        RouteScopes.MostSpecific(all, null, []).ShouldBe(tenant, "no labour relation on the date");
        RouteScopes.MostSpecific([tenant, ofOtherEmployer, ofLow], employer, [new(high, 1)]).ShouldBe(tenant, "routes of others never apply");
        RouteScopes.MostSpecific([ofOtherEmployer], employer, []).ShouldBeNull("no route reaches the worker");
    }

    [Fact]
    public void A_route_the_validation_accepts_is_written_and_read_back_the_same_at_the_limits_of_the_canonical_text()
    {
        // MINOR 5054822198 of #532: Validate applies the limits of RouteJson, so a valid route never fails to be written (a 500) or to be read back (a row
        // FindAsync refuses), and what is past them is a violation of its field.
        var overtime = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.Overtime);
        var hourly = RouteDefaults.All.Single(static route => route.Kind == RouteSubjectKind.HourlyLeave);
        RouteConfiguration Threshold(decimal value) =>
            overtime with { Levels = [new(1, LevelAssignee.DirectManager), new(2, LevelAssignee.HrOfScope, when: new RouteThreshold("minutes", value))] };
        RouteConfiguration Window(Duration window) => overtime with { Escalation = new EscalationRule(window, EscalationClock.Business, [Spec(ApproverKind.HrOfScope)]) };
        RouteConfiguration Lead(Duration lead) =>
            hourly with { Escalation = new EscalationRule(Duration.FromHours(2), EscalationClock.Natural, [Spec(ApproverKind.HrOfScope)], lead) };

        var largestWindow = Duration.FromHours(999_999) + Duration.FromMinutes(59);
        foreach (var route in new[] { Threshold(0), Threshold(int.MaxValue), Window(largestWindow), Window(Duration.FromMinutes(1)), Lead(Duration.Zero), Lead(Duration.FromMinutes(999_999)) })
        {
            RouteRules.Validate(route).ShouldBeEmpty();
            var levels = RouteJson.WriteLevels(route.Levels);
            var escalation = RouteJson.WriteEscalation(route.Escalation);
            var back = new RouteConfiguration(route.Kind, RouteJson.ReadLevels(levels).ShouldNotBeNull(levels), RouteJson.ReadEscalation(escalation).ShouldNotBeNull(escalation));
            (RouteJson.WriteLevels(back.Levels), RouteJson.WriteEscalation(back.Escalation)).ShouldBe((levels, escalation));
            RouteRules.Validate(back).ShouldBeEmpty();
        }

        RouteJson.WriteEscalation(Window(largestWindow).Escalation).ShouldContain("\"window\":\"PT999999H59M\"");
        RouteJson.WriteEscalation(Lead(Duration.FromMinutes(999_999)).Escalation).ShouldContain("\"leadBeforeStart\":\"PT999999M\"");

        Fields(Threshold(int.MaxValue + 1m)).ShouldBe(["levels[1].when"], "the writer takes no threshold past int.MaxValue");
        Fields(Window(Duration.FromHours(1_000_000))).ShouldBe(["escalation.window"], "PT1000000H would not be read back");
        Fields(Window(Duration.FromSeconds(90))).ShouldBe(["escalation.window"], "whole minutes");
        Fields(Lead(Duration.FromMinutes(1_000_000))).ShouldBe(["escalation.leadBeforeStart"], "PT1000000M would not be read back");
        Fields(Lead(Duration.FromSeconds(30))).ShouldBe(["escalation.leadBeforeStart"], "whole minutes");

        // The writer refuses the same values, so nothing past the limits is ever stored.
        Should.Throw<ArgumentException>(() => RouteJson.WriteWindow(Duration.FromHours(1_000_000)));
        Should.Throw<ArgumentException>(() => RouteJson.WriteLead(Duration.FromMinutes(1_000_000)));
        RouteJson.ReadEscalation("""{"mode":"Escalation","window":"PT1000000H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""").ShouldBeNull();
    }

    private static List<string> Fields(RouteConfiguration route) => [.. RouteRules.Validate(route).Select(static violation => violation.Field)];
}
