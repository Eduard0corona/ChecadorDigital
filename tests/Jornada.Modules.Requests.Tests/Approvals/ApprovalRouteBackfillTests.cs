using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using static Jornada.Modules.Requests.Tests.Approvals.Fixtures;

namespace Jornada.Modules.Requests.Tests.Approvals;

/// <summary>
/// The texts of the backfill of the frozen routes (BLK-F2-004 part 4i-2b; 06 ENT-ApprovalStep, «Flujos en curso al desplegar 4i» and «La ruta congelada
/// se conserva»; 06 ENT-ApprovalRouteSnapshot <c>Backfilled</c> and <c>BackfilledReassignment</c>) and <c>Approval.require_distinct_approvers</c> of the
/// worker (RN-201 (3)).
/// </summary>
public sealed class ApprovalRouteBackfillTests
{
    private const string Escalation = "\"escalation\":{\"mode\":\"Escalation\",\"window\":\"PT48H\",\"clock\":\"Business\",\"destinations\":[\"HrOfScope\"],\"leadBeforeStart\":null}";

    private const string Policy = "\"policy\":{\"key\":\"Correction.employee_request_approver\",\"valueId\":\"0199c000-0000-7000-8000-0000000004a1\",\"value\":\"direct_manager\"}";

    [Fact]
    public void RN_200_the_revision_0_of_a_flow_of_19h_is_built_from_its_pending_steps_alone_without_escalation_nor_policy()
    {
        // The step of a manager: the level, who it waits for and "backfilled"; no route of then, no rule of escalation, no org.PolicyValue nor its value.
        FrozenRouteJson.Backfilled([(1, PendingStepRoutes.Undelegated(Step("DirectManager", employee: M)))]).ShouldBe(
            """{"levels":[{"level":1,"assignee":"DirectManager","employeeId":"00000000-0000-7000-8000-000000000002","userId":null}],"backfilled":true}""");

        // HR of the scope is a pool, with neither id; a named user with their user; a step delegated by its manager (RN-202) names the manager.
        FrozenRouteJson.Backfilled([(1, PendingStepRoutes.Undelegated(Step("HrOfScope")))])
            .ShouldBe("""{"levels":[{"level":1,"assignee":"HrOfScope","employeeId":null,"userId":null}],"backfilled":true}""");
        FrozenRouteJson.Backfilled([(1, PendingStepRoutes.Undelegated(Step("SpecificUser", user: S.User)))])
            .ShouldBe("""{"levels":[{"level":1,"assignee":"SpecificUser","employeeId":null,"userId":"00000000-0000-7000-9000-000000000007"}],"backfilled":true}""");
        FrozenRouteJson.Backfilled([(1, PendingStepRoutes.Undelegated(Step("DirectManager", employee: G, delegatedFrom: M)))])
            .ShouldBe(FrozenRouteJson.Backfilled([(1, Manager(M))]), "a frozen route never keeps a delegation");

        // Each level once, in its order; nothing to build from, or a level twice, fails closed.
        FrozenRouteJson.Backfilled([(2, Assignment.Hr), (1, Manager(M))]).ShouldStartWith("""{"levels":[{"level":1,""");
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Backfilled([]));
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Backfilled([(1, Manager(M)), (1, Assignment.Hr)]));
    }

    [Fact]
    public void RN_205_a_revision_BackfilledReassignment_copies_the_route_before_whole_and_changes_only_the_approver_of_the_level()
    {
        // An instance opened by 4i: the policy, the escalation and the deferred optional levels stay; only the approver changes, and it is marked.
        var opened = $$"""{"levels":[{"level":1,"route":"DirectManager",{{Policy}},"assignee":"DirectManager","employeeId":"00000000-0000-7000-8000-000000000002","userId":null}],{{Escalation}},"optionalLevelsDeferred":true}""";
        var reconstructed = FrozenRouteJson.Reconstruct(opened, 1, PendingStepRoutes.Undelegated(Step("HrOfScope")));
        reconstructed.ShouldBe(
            $$"""{"levels":[{"level":1,"route":"DirectManager",{{Policy}},"assignee":"HrOfScope","employeeId":null,"userId":null}],{{Escalation}},"optionalLevelsDeferred":true,"reconstructed":true}""");

        // A Backfilled revision before had no rule of escalation, so the reconstruction still has none, and it keeps "backfilled".
        var backfilled = FrozenRouteJson.Backfilled([(1, Manager(M))]);
        FrozenRouteJson.Reconstruct(backfilled, 1, Manager(G)).ShouldBe(
            """{"levels":[{"level":1,"assignee":"DirectManager","employeeId":"00000000-0000-7000-8000-000000000003","userId":null}],"backfilled":true,"reconstructed":true}""");

        // A reconstruction of a reconstruction is marked once, last; a revision ManagerChanged after it is observed, so it drops the mark (SUPUESTO 205).
        FrozenRouteJson.Reconstruct(reconstructed, 1, Manager(G)).ShouldBe(FrozenRouteJson.Reconstruct(opened, 1, Manager(G)));
        FrozenRouteJson.Reassign(reconstructed, 1, Manager(G)).ShouldBe(FrozenRouteJson.Reassign(opened, 1, Manager(G)));
        FrozenRouteJson.Reassign(backfilled, 1, Manager(G)).ShouldContain("\"backfilled\":true", Case.Sensitive, "the instance stays a backfilled one");

        // A route without the level of the step fails closed.
        Should.Throw<ArgumentException>(() => FrozenRouteJson.Reconstruct(backfilled, 2, Manager(G)));
    }

    [Fact]
    public void RN_201_require_distinct_approvers_is_the_value_of_the_worker_and_true_when_Organization_does_not_place_them()
    {
        ApprovalRoute.RequireDistinctApprovers(new ApprovalPolicies(RequireDistinctApprovers: false)).ShouldBeFalse();
        ApprovalRoute.RequireDistinctApprovers(new ApprovalPolicies(RequireDistinctApprovers: true)).ShouldBeTrue();
        ApprovalRoute.RequireDistinctApprovers(null).ShouldBeTrue("the default of the catalogue, the strictest reading");
    }

    private static ApprovalStep Step(string kind, EmployeeId? employee = null, UserId? user = null, EmployeeId? delegatedFrom = null) => new()
    {
        SubjectModule = "TimeTracking",
        SubjectType = "PunchCorrection",
        SubjectId = Guid.CreateVersion7(),
        SubjectEmployeeId = W,
        Level = 1,
        AssigneeKind = kind,
        AssigneeEmployeeId = employee,
        AssigneeUserId = user,
        DelegatedFromEmployeeId = delegatedFrom,
        Status = RequestsVocabulary.Pending,
    };
}
