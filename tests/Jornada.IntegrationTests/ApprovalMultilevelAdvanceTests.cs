using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.ApprovalManagerChangeTests;
using static Jornada.IntegrationTests.ApprovalRouteRevisionTests;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The advance of an instance of a frozen route of two levels (BLK-F2-004 part 4i-3a; RN-200, RN-201, RN-204; <c>SUPUESTO</c> 209 to 212 of the note): the
/// approval of level 1 is not final and opens level 2 in its transaction, with the same instance and revision and the approver the frozen route keeps, and
/// <c>ApprovalStepOpenedV1</c>; the approval of the last level or a rejection ends the flow. <c>Approval.require_distinct_approvers</c> and the approver of
/// each level are read from the frozen route, never from the policy of the day. A step of 19h decides as before. While <c>OpenApprovalConsumer</c> opens one
/// level only (until the mark of the cutover, part 4i-3b), the instance of two levels is given by SQL: its revision 0 and the step of level 1 in it.
/// </summary>
public sealed class ApprovalMultilevelAdvanceTests(SqlServerFixture sql)
{
    // 09:00 in Mexico City, when the worker clocks in; 20:00 of that day, when the correction is asked for; 21:30, when level 1 is decided.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Decided = Instant.FromUtc(2027, 1, 16, 3, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_204_approving_level_1_opens_level_2_for_its_frozen_approver_and_approving_the_last_level_ends_the_flow()
    {
        await using var setup = await CorrectionAsync();
        var (identity, api, clock, employee, correction, stepId, boss, manager) = setup;
        var (adminUser, admin) = await AdminAsync(identity, api);

        // A step of 19h of another subject of the same worker, without an instance; the instance of the correction with its two levels.
        var plain = await CopyAsync(identity.Database, stepId, "Level = 1");
        var flow = await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, TwoLevels(Manager(boss), Named(adminUser)));

        // Tenant B has an instance with the same id: never read nor written.
        var foreign = await ForeignStepAsync(identity.Database, employee);
        await FreezeAsync(identity.Database, TestDatabase.TenantB, foreign, TwoLevels(Hr, Hr), flow);
        var events = (await EventsAsync(identity.Database)).Count;

        // SUPUESTO 212: an intermediate level does not approve with changes (the module would never receive them); nothing is written.
        clock.Now = Decided;
        var (refused, problem, _) = await ApprovalDecisionTests.DecideAsync(
            manager, stepId, "approve", new JsonObject { ["changes"] = new JsonObject { ["proposed"] = new JsonObject() } }, Guid.NewGuid(), ifMatch: null);
        refused.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().ContainsKey("changes").ShouldBeTrue(problem.ToJsonString());
        (await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem()["Status"].ShouldBe("Pending");

        // The approval of level 1: not final, and level 2 opens for the user the frozen route names, in the same instance and revision.
        var (decided, view, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        var steps = await StepsAsync(identity.Database, correction);
        steps.Count.ShouldBe(2);
        Pick(steps[0], "Id", "Level", "Status", "FlowInstanceId", "RouteRevision").ShouldBe([stepId, (byte)1, "Approved", flow, 0]);
        Pick(steps[1], "Level", "Status", "AssigneeKind", "AssigneeUserId", "AssigneeEmployeeId", "DelegatedFromEmployeeId", "FlowInstanceId", "RouteRevision", "DueAtUtc")
            .ShouldBe([(byte)2, "Pending", "SpecificUser", adminUser, null, null, flow, 0, Decided.Plus(Duration.FromHours(48)).ToDateTimeUtc()]);
        steps[1]["SummaryJson"].ShouldBe(steps[0]["SummaryJson"], "the same card");
        var next = (Guid)steps[1]["Id"]!;
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantA, flow)).Count.ShouldBe(1, "the advance is not a revision");

        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1), nameof(ApprovalStepOpenedV1)]);
        Read<ApprovalDecidedV1>(published[0]).Final.ShouldBeFalse("the module waits for the last level");
        Read<ApprovalStepOpenedV1>(published[1]).ShouldBe(
            new ApprovalStepOpenedV1(next, ApprovalSubjectType.PunchCorrection, correction, UserId.From(adminUser), 2));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Single(static entry => entry.Action == "ApprovalApproved");
        ((string?)JsonNode.Parse(audited.ScopeJson!)!["nextStepId"]).ShouldBe(next.ToString("D"));

        // The worker delivers both: TimeTracking skips a decision that is not final, and nobody consumes the opening yet (ADR-IMP-008).
        await DeliverAsync(identity.Database, clock);
        (await EventsAsync(identity.Database)).Skip(events).ShouldAllBe(static message => message.ProcessedAtUtc != null && message.LastError == null);

        // The approval of the last level ends the flow: final, and nothing more opens.
        var (last, lastView, _) = await ApprovalDecisionTests.DecideAsync(admin, next, "approve", [], Guid.NewGuid(), ifMatch: null);
        last.ShouldBe(HttpStatusCode.OK, lastView.ToJsonString());
        (await StepsAsync(identity.Database, correction)).Select(static row => row["Status"]).ShouldBe(["Approved", "Approved"]);
        published = (await EventsAsync(identity.Database)).Skip(events + 2).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)]);
        (Read<ApprovalDecidedV1>(published[0]).StepId, Read<ApprovalDecidedV1>(published[0]).Final).ShouldBe((next, true));

        // The step of 19h, without an instance, is untouched by it; tenant B neither.
        Pick((await StepsAsync(identity.Database, plain)).ShouldHaveSingleItem(), "Status", "FlowInstanceId").ShouldBe(["Pending", null]);
        (await ForeignStepsAsync(identity.Database, foreign)).ShouldBe([("Pending", "HrOfScope")]);
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB, flow)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RN_204_rejecting_level_1_ends_the_flow_without_opening_level_2()
    {
        await using var setup = await CorrectionAsync();
        var (identity, _, clock, _, correction, stepId, boss, manager) = setup;
        var flow = await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, TwoLevels(Manager(boss), Hr));
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Decided;
        var (rejected, view, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "reject", new JsonObject { ["comment"] = "No procede." }, Guid.NewGuid(), ifMatch: null);
        rejected.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Status", "FlowInstanceId").ShouldBe(["Rejected", flow]);
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)], "no ApprovalStepOpenedV1");
        (Read<ApprovalDecidedV1>(published[0]).Decision, Read<ApprovalDecidedV1>(published[0]).Final).ShouldBe((ApprovalDecision.Rejected, true));

        // A step of 19h, without an instance, decides as before (final, one level): ApprovalDecisionTests, unchanged.
    }

    [Fact]
    public async Task SUPUESTO_209_frozen_require_distinct_approvers_true_keeps_a_person_from_deciding_two_levels_whatever_the_policy_of_the_day_says()
    {
        await using var setup = await CorrectionAsync();
        var (identity, api, clock, _, correction, stepId, boss, _) = setup;
        var (_, admin) = await AdminAsync(identity, api);
        var (_, colleague) = await AdminAsync(identity, api);

        // Level 1 and level 2 frozen with an intention of HR (the key said hr_of_scope) and require_distinct_approvers true. Then the policy of the
        // tenant changes: the key sends the requests to the direct manager and the same person may decide two levels. Neither is read again.
        await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, TwoLevels(Hr, Hr, distinct: true));
        await PolicyAsync(identity.Database, "Correction", "employee_request_approver", "\"direct_manager\"");
        await PolicyAsync(identity.Database, "Approval", "require_distinct_approvers", "false");

        clock.Now = Decided;
        (await ApprovalDecisionTests.DecideAsync(admin, stepId, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.OK);
        var opened = (await StepsAsync(identity.Database, correction))[^1];
        Pick(opened, "Level", "Status", "AssigneeKind", "AssigneeEmployeeId").ShouldBe([(byte)2, "Pending", "HrOfScope", null], "HR as frozen, never the boss");
        opened["AssigneeEmployeeId"].ShouldNotBe(boss);
        var next = (Guid)opened["Id"]!;
        var events = (await EventsAsync(identity.Database)).Count;

        // The same HR person may not decide level 2: 403 ConflictOfInterest, nothing written.
        var (refused, problem, _) = await ApprovalDecisionTests.DecideAsync(admin, next, "approve", [], Guid.NewGuid(), ifMatch: null);
        refused.ShouldBe(HttpStatusCode.Forbidden, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ConflictOfInterest");
        (await StepsAsync(identity.Database, correction))[^1]["Status"].ShouldBe("Pending");
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);

        // Control of the same shape: another HR person decides it, and the flow ends.
        (await ApprovalDecisionTests.DecideAsync(colleague, next, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.OK);
        Read<ApprovalDecidedV1>((await EventsAsync(identity.Database)).Skip(events).Single()).Final.ShouldBeTrue();
    }

    [Fact]
    public async Task SUPUESTO_209_frozen_require_distinct_approvers_false_lets_the_same_person_decide_both_levels_though_the_policy_of_the_day_says_true()
    {
        await using var setup = await CorrectionAsync();
        var (identity, api, clock, _, correction, stepId, _, _) = setup;
        var (_, admin) = await AdminAsync(identity, api);

        // Frozen false with its provenance; the policy of the day is the default of the catalogue, true.
        await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, TwoLevels(Hr, Hr, distinct: false));

        clock.Now = Decided;
        (await ApprovalDecisionTests.DecideAsync(admin, stepId, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.OK);
        var next = (Guid)(await StepsAsync(identity.Database, correction))[^1]["Id"]!;
        var events = (await EventsAsync(identity.Database)).Count;
        var (decided, view, _) = await ApprovalDecisionTests.DecideAsync(admin, next, "approve", [], Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        (await StepsAsync(identity.Database, correction)).Select(static row => row["Status"]).ShouldBe(["Approved", "Approved"]);
        Read<ApprovalDecidedV1>((await EventsAsync(identity.Database)).Skip(events).Single()).Final.ShouldBeTrue();
    }

    [Fact]
    public async Task SUPUESTO_210_a_frozen_named_approver_who_decided_level_1_or_is_no_longer_active_passes_level_2_to_HR_of_the_scope()
    {
        // Review 5101436136: the handler hands Revalidate whoever decided the earlier levels, the decider included, and the status of the named user.
        await using var setup = await CorrectionAsync();
        var (identity, api, clock, _, correction, stepId, _, _) = setup;
        var (adminUser, admin) = await AdminAsync(identity, api);

        // (1) Level 2 frozen for the same HR person who decides level 1, with require_distinct_approvers true: level 2 goes to HR of the scope.
        await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, TwoLevels(Hr, Named(adminUser), distinct: true));
        clock.Now = Decided;
        (await ApprovalDecisionTests.DecideAsync(admin, stepId, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.OK);
        Pick((await StepsAsync(identity.Database, correction))[^1], "Level", "Status", "AssigneeKind", "AssigneeUserId", "AssigneeEmployeeId")
            .ShouldBe([(byte)2, "Pending", "HrOfScope", null, null], "never the person who decided level 1");

        // (2) Control of the same shape: level 2 frozen for another HR person, active, opens for them; then (3) the same, suspended, goes to HR.
        await using var second = await CorrectionAsync();
        var (identity2, api2, clock2, _, correction2, stepId2, _, _) = second;
        var (_, deciderClient) = await AdminAsync(identity2, api2);
        var (namedUser, _) = await AdminAsync(identity2, api2);
        await FreezeAsync(identity2.Database, TestDatabase.TenantA, stepId2, TwoLevels(Hr, Named(namedUser), distinct: true));
        clock2.Now = Decided;
        (await ApprovalDecisionTests.DecideAsync(deciderClient, stepId2, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.OK);
        Pick((await StepsAsync(identity2.Database, correction2))[^1], "Level", "AssigneeKind", "AssigneeUserId")
            .ShouldBe([(byte)2, "SpecificUser", namedUser], "the frozen approver, active and distinct");

        await using var third = await CorrectionAsync();
        var (identity3, api3, clock3, _, correction3, stepId3, _, _) = third;
        var (_, deciderClient3) = await AdminAsync(identity3, api3);
        var (goneUser, _) = await AdminAsync(identity3, api3);
        await FreezeAsync(identity3.Database, TestDatabase.TenantA, stepId3, TwoLevels(Hr, Named(goneUser), distinct: true));
        await identity3.SetMembershipStatusAsync(goneUser, TestDatabase.TenantA.Value, MembershipStatus.Suspended);
        clock3.Now = Decided;
        (await ApprovalDecisionTests.DecideAsync(deciderClient3, stepId3, "approve", [], Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.OK);
        Pick((await StepsAsync(identity3.Database, correction3))[^1], "Level", "AssigneeKind", "AssigneeUserId")
            .ShouldBe([(byte)2, "HrOfScope", null], "a named user no longer active never receives the step");
    }

    private static readonly Level Hr = new("HrOfScope", "HrOfScope", null, null);

    private static Level Manager(Guid employee) => new("DirectManager", "DirectManager", employee, null);

    private static Level Named(Guid user) => new("SpecificUser", "SpecificUser", null, user);

    // The canonical text of a frozen route of two levels (FrozenRouteJson.Write): each level with what it says (an intention of HR from the key, the direct
    // manager or a named user) and who it was resolved to; with require_distinct_approvers frozen when given (part 4i-3a), or without it (read as true).
    private static string TwoLevels(Level level1, Level level2, bool? distinct = null)
    {
        static string Id(Guid? id) => id is { } value ? $"\"{value:D}\"" : "null";
        static string Text(int number, Level level) =>
            $"{{\"level\":{number},\"route\":\"{level.Route}\""
            + (level.Route == "SpecificUser" ? $",\"routeUserId\":{Id(level.User)}" : string.Empty)
            + (level.Route == "HrOfScope" ? ",\"policy\":{\"key\":\"Correction.employee_request_approver\",\"valueId\":null,\"value\":\"hr_of_scope\"}" : string.Empty)
            + $",\"assignee\":\"{level.Assignee}\",\"employeeId\":{Id(level.Employee)},\"userId\":{Id(level.User)}}}";
        var distinctApprovers = distinct is { } value
            ? $",\"distinctApprovers\":{{\"key\":\"Approval.require_distinct_approvers\",\"valueId\":{Id(Guid.CreateVersion7())},\"value\":{(value ? "true" : "false")},\"provisional\":false}}"
            : string.Empty;
        return $"{{\"levels\":[{Text(1, level1)},{Text(2, level2)}],"
            + "\"escalation\":{\"mode\":\"Escalation\",\"window\":\"PT48H\",\"clock\":\"Business\",\"destinations\":[\"HrOfScope\"],\"leadBeforeStart\":null},"
            + $"\"optionalLevelsDeferred\":true{distinctApprovers}}}";
    }

    // A worker with a direct manager whose correction of the 15th opened its step of 19h (the switch off), as the other tests of 4i build it.
    private async Task<Setup> CorrectionAsync()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        var identity = await IdentityServer.StartAsync(sql);
        var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ApprovalRoutesReadinessTests.CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, boss, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        return new Setup(identity, api, clock, employee, correction, stepId, boss, manager);
    }

    /// <summary>What a level of the frozen route says (<c>route</c>) and who it was resolved to.</summary>
    private sealed record Level(string Route, string Assignee, Guid? Employee, Guid? User);

    private sealed record Setup(
        IdentityServer Identity, ApiServer Api, FieldEncryptionTests.MutableClock Clock, Guid Employee, Guid Correction, Guid StepId, Guid Boss, HttpClient Manager)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Manager.Dispose();
            await Api.DisposeAsync();
            await Identity.DisposeAsync();
        }
    }

    // An administrator of tenant A (Approval.Decide on the whole tenant, so HR of the scope of every worker), with their user.
    private static async Task<(Guid User, HttpClient Client)> AdminAsync(IdentityServer identity, ApiServer api)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, "TenantAdmin", "Tenant", null);
        return (user, api.CreateClient(await TokenAsync(identity, user)));
    }

    // A value of a policy of the tenant from the 1st of January (as the owner of the tenant would save it).
    private static async Task PolicyAsync(TestDatabase database, string policy, string key, string valueJson)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ValidTo, ChangeReason, CreatedByUserId)
            VALUES (NEWID(), @tenant, @policy, @key, @value, 'Tenant', NULL, '2027-01-01', NULL, N'Prueba', NEWID());
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@policy", policy);
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", valueJson);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }
}
