using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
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
/// Part 4i-3b-2 (<c>PA-F2-004-67</c>, option (A) of the owner; <c>SUPUESTO</c> 225 to 227): an approval with changes is final at any level and closes the
/// instance, and the module of the subject takes it to the worker once.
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

        // SUPUESTO 225 (part 4i-3b-2) replaces the 400 of SUPUESTO 212: a counterproposal of level 1 closes the instance, its own test below
        // (RN_204_a_counterproposal_at_level_1_of_2_…). The approval of level 1 without changes: not final, and level 2 opens for the user the frozen route
        // names, in the same instance and revision.
        clock.Now = Decided;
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

        // Review 5101453147: the correction was not applied after level 1 (it still waits for approval, no answer of the approver, no new event of it).
        var correctionEvents = (await ApprovalApplicationTests.StepsAsync(identity.Database, correction)).Count;
        Pick(await PunchCorrectionAsync(identity.Database, correction), "Status", "AppliedAtUtc").ShouldBe(["PendingApproval", null]);
        (await ApprovalApplicationTests.StepsAsync(identity.Database, correction)).ShouldNotContain(static row => (string?)row["EventType"] == "ApprovedAsIs");
        (await EventsAsync(identity.Database)).ShouldNotContain(static message => message.Type == nameof(CorrectionRespondedV1));

        // The approval of the last level ends the flow: final, and nothing more opens.
        var (last, lastView, _) = await ApprovalDecisionTests.DecideAsync(admin, next, "approve", [], Guid.NewGuid(), ifMatch: null);
        last.ShouldBe(HttpStatusCode.OK, lastView.ToJsonString());
        (await StepsAsync(identity.Database, correction)).Select(static row => row["Status"]).ShouldBe(["Approved", "Approved"]);
        published = (await EventsAsync(identity.Database)).Skip(events + 2).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)]);
        (Read<ApprovalDecidedV1>(published[0]).StepId, Read<ApprovalDecidedV1>(published[0]).Final).ShouldBe((next, true));

        // Review 5101453147: delivered, the final decision applies the correction exactly once, as an acceptance by the approver of the last level.
        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        Pick(await PunchCorrectionAsync(identity.Database, correction), "Status").ShouldBe(["Accepted"]);
        var applied = await ApprovalApplicationTests.StepsAsync(identity.Database, correction);
        applied.Count.ShouldBe(correctionEvents + 1);
        applied.Where(static row => (string?)row["EventType"] == "ApprovedAsIs").ShouldHaveSingleItem()["ActorUserId"].ShouldBe(adminUser);
        (await EventsAsync(identity.Database)).Count(static message => message.Type == nameof(CorrectionRespondedV1)).ShouldBe(1);
        var chain = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;

        // The same final decision delivered again (the inbox of TimeTracking receives it once more): still applied once.
        var again = Read<ApprovalDecidedV1>(published[0]);
        await using (var worker = ApprovalInboxTests.Worker(identity.Database, clock))
        {
            await ApprovalInboxTests.SendAsync(worker, again);
        }

        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        (await ApprovalApplicationTests.StepsAsync(identity.Database, correction)).Count.ShouldBe(applied.Count);
        (await EventsAsync(identity.Database)).Count(static message => message.Type == nameof(CorrectionRespondedV1)).ShouldBe(1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(chain);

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
    public async Task RN_204_a_counterproposal_at_level_1_of_2_closes_the_instance_final_without_opening_level_2_and_its_module_applies_it_once()
    {
        // PA-F2-004-67, option (A) of the owner (31-dic-2026; SUPUESTO 225 and 226): the approval with changes of level 1 is final, publishes its changes
        // with ApprovalDecidedV1.Final and closes the instance: level 2 never opens, no ApprovalStepOpenedV1, no step of the subject is left pending.
        await using var setup = await CorrectionAsync();
        var (identity, api, clock, employee, correction, stepId, boss, manager) = setup;
        var (adminUser, _) = await AdminAsync(identity, api);
        var plain = await CopyAsync(identity.Database, stepId, "Level = 1");
        var flow = await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, TwoLevels(Manager(boss), Named(adminUser)));
        var foreign = await ForeignStepAsync(identity.Database, employee);
        await FreezeAsync(identity.Database, TestDatabase.TenantB, foreign, TwoLevels(Hr, Hr), flow);
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Decided;
        var changes = ApprovalDecisionTests.Proposed(new JsonObject { ["occurredAt"] = "2027-01-15T14:50:00.000Z" });
        var (decided, view, _) = await ApprovalDecisionTests.DecideAsync(
            manager, stepId, "approve", new JsonObject { ["changes"] = changes }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        ((string?)view["status"], (bool?)view["withChanges"]).ShouldBe(("Approved", true));
        var steps = await StepsAsync(identity.Database, correction);
        Pick(steps.ShouldHaveSingleItem(), "Id", "Level", "Status", "FlowInstanceId", "RouteRevision").ShouldBe([stepId, (byte)1, "Approved", flow, 0]);
        steps[0]["DecisionPayloadJson"].ShouldNotBeNull();
        steps.ShouldNotContain(static row => (string?)row["Status"] == "Pending", "no level is left pending");
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantA, flow)).Count.ShouldBe(1, "closing is not a revision");

        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)], "no ApprovalStepOpenedV1");
        var final = Read<ApprovalDecidedV1>(published[0]);
        (final.StepId, final.SubjectId, final.Decision, final.Final).ShouldBe((stepId, correction, ApprovalDecision.Approved, true));
        final.DecisionPayloadJson.ShouldBe((string?)steps[0]["DecisionPayloadJson"], "the canonical changes the step keeps");

        // SUPUESTO 226: the audit log says, with a code and the levels of the route only, that a counterproposal closed the instance; no nextStepId.
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Single(static entry => entry.Action == "ApprovalApproved");
        var scope = JsonNode.Parse(audited.ScopeJson!)!.AsObject();
        ((bool?)scope["withChanges"], (string?)scope["closedBy"], (int?)scope["levelCount"]).ShouldBe((true, "Counterproposal", 2));
        scope.ContainsKey("nextStepId").ShouldBeFalse();
        scope.ToJsonString().ShouldNotContain("14:50", Case.Insensitive, "the changes stay in the step, never in the audit log");

        // Delivered, TimeTracking applies it as its module says (RN-187, RN-161): the request withdrawn by the approver and one counterproposal that waits
        // for the worker, exactly once.
        var before = (await ApprovalApplicationTests.StepsAsync(identity.Database, correction)).Count;
        var responded = await CountOfAsync(identity.Database, nameof(CorrectionRespondedV1));
        var proposed = await CountOfAsync(identity.Database, nameof(CorrectionProposedV1));
        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        Pick(await PunchCorrectionAsync(identity.Database, correction), "Status").ShouldBe(["Withdrawn"]);
        var applied = await ApprovalApplicationTests.StepsAsync(identity.Database, correction);
        applied.Count.ShouldBe(before + 1);
        applied.Where(static row => (string?)row["EventType"] == "ApprovedWithChanges").ShouldHaveSingleItem()["ActorRole"].ShouldBe("Approver");
        (await CounterproposalsAsync(identity.Database, correction)).ShouldBe([("PendingEmployee", new DateTime(2027, 1, 15, 14, 50, 0, DateTimeKind.Utc))]);
        (await CountOfAsync(identity.Database, nameof(CorrectionRespondedV1))).ShouldBe(responded + 1);
        (await CountOfAsync(identity.Database, nameof(CorrectionProposedV1))).ShouldBe(proposed + 1);
        var chain = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;

        // The same final decision delivered again: still applied once (no event, counterproposal, message nor link of the chain more).
        await using (var worker = ApprovalInboxTests.Worker(identity.Database, clock))
        {
            await ApprovalInboxTests.SendAsync(worker, final);
        }

        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        (await ApprovalApplicationTests.StepsAsync(identity.Database, correction)).Count.ShouldBe(applied.Count);
        (await CounterproposalsAsync(identity.Database, correction)).Count.ShouldBe(1);
        (await CountOfAsync(identity.Database, nameof(CorrectionRespondedV1))).ShouldBe(responded + 1);
        (await CountOfAsync(identity.Database, nameof(CorrectionProposedV1))).ShouldBe(proposed + 1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(chain);

        // SUPUESTO 227 (a gate, not a behaviour of the norm): OpenApprovalV1 of the same subject delivered once more, as a new round would be, opens nothing
        // today, because the consumer is idempotent by subject (SUPUESTO 204) and the command carries no round (ADR-020); the instance stays closed.
        var open = (await EventsAsync(identity.Database))
            .Where(static message => message.Type == nameof(OpenApprovalV1))
            .Select(static message => Read<OpenApprovalV1>(message))
            .Single(command => command.SubjectId == correction);
        await using (var worker = ApprovalInboxTests.Worker(identity.Database, clock))
        {
            await ApprovalInboxTests.SendAsync(worker, open);
            await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        }

        Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Id", "Status").ShouldBe([stepId, "Approved"]);
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantA, flow)).Count.ShouldBe(1);

        // The step of 19h of another subject, without an instance, is untouched; tenant B, with an instance of the same id, neither.
        Pick((await StepsAsync(identity.Database, plain)).ShouldHaveSingleItem(), "Status", "FlowInstanceId").ShouldBe(["Pending", null]);
        (await ForeignStepsAsync(identity.Database, foreign)).ShouldBe([("Pending", "HrOfScope")]);
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantB, flow)).Count.ShouldBe(1);

        // Control of the same shape: the same level 1 of the same frozen route, approved without changes, is not final and opens level 2.
        await using var control = await CorrectionAsync();
        var (identity2, api2, clock2, _, correction2, stepId2, boss2, manager2) = control;
        var (adminUser2, _) = await AdminAsync(identity2, api2);
        var flow2 = await FreezeAsync(identity2.Database, TestDatabase.TenantA, stepId2, TwoLevels(Manager(boss2), Named(adminUser2)));
        var events2 = (await EventsAsync(identity2.Database)).Count;
        clock2.Now = Decided;
        var (status2, view2, _) = await ApprovalDecisionTests.DecideAsync(manager2, stepId2, "approve", [], Guid.NewGuid(), ifMatch: null);
        status2.ShouldBe(HttpStatusCode.OK, view2.ToJsonString());
        var steps2 = await StepsAsync(identity2.Database, correction2);
        steps2.Select(static row => $"{row["Level"]}:{row["Status"]}").ShouldBe(["1:Approved", "2:Pending"]);
        steps2[1]["FlowInstanceId"].ShouldBe(flow2);
        var published2 = (await EventsAsync(identity2.Database)).Skip(events2).ToList();
        published2.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1), nameof(ApprovalStepOpenedV1)]);
        Read<ApprovalDecidedV1>(published2[0]).Final.ShouldBeFalse();
        var audited2 = (await AuditLogRows.ReadEntriesAsync(identity2.Database, TestDatabase.TenantA)).Single(static entry => entry.Action == "ApprovalApproved");
        JsonNode.Parse(audited2.ScopeJson!)!.AsObject().ContainsKey("closedBy").ShouldBeFalse();
    }

    [Fact]
    public async Task RN_204_a_counterproposal_at_the_last_level_ends_the_flow_as_before_and_its_module_applies_it_once()
    {
        // Part 4i-3b-2: at the last level a counterproposal ends the flow as in 4i-3a (final, with its changes); it is not a closure before the last level, so
        // the audit log has no closedBy. Level 1 approved once by another user, coherent; level 2 (HR) pending.
        await using var setup = await LevelTwoAsync();
        await ApprovedAsync(setup, "Approved", Guid.CreateVersion7());
        var (identity, _, clock, employee, correction, stepId, _, _) = setup.Setup;
        var events = (await EventsAsync(identity.Database)).Count;

        var changes = ApprovalDecisionTests.Proposed(new JsonObject { ["occurredAt"] = "2027-01-15T14:50:00.000Z" });
        var (decided, view, _) = await ApprovalDecisionTests.DecideAsync(
            setup.Admin, stepId, "approve", new JsonObject { ["changes"] = changes }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        ((bool?)view["withChanges"]).ShouldBe(true);
        (await StatusAsync(identity.Database, stepId)).ShouldBe("Approved");
        (await StepsAsync(identity.Database, correction)).Count.ShouldBe(2, "nothing more opens");
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)]);
        var final = Read<ApprovalDecidedV1>(published[0]);
        (final.StepId, final.Final, final.DecisionPayloadJson is null).ShouldBe((stepId, true, false));
        var scope = JsonNode.Parse((await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Single(static entry => entry.Action == "ApprovalApproved").ScopeJson!)!.AsObject();
        ((bool?)scope["withChanges"]).ShouldBe(true);
        scope.ContainsKey("closedBy").ShouldBeFalse();
        scope.ContainsKey("nextStepId").ShouldBeFalse();

        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        Pick(await PunchCorrectionAsync(identity.Database, correction), "Status").ShouldBe(["Withdrawn"]);
        (await CounterproposalsAsync(identity.Database, correction)).ShouldHaveSingleItem().Status.ShouldBe("PendingEmployee");
        var chain = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;
        await using (var worker = ApprovalInboxTests.Worker(identity.Database, clock))
        {
            await ApprovalInboxTests.SendAsync(worker, final);
        }

        await ApprovalApplicationTests.AppliedAsync(identity.Database, clock);
        (await CounterproposalsAsync(identity.Database, correction)).Count.ShouldBe(1);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(chain);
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

    [Fact]
    public async Task SUPUESTO_213_a_step_the_backfill_puts_in_an_instance_while_it_is_being_decided_is_decided_under_the_lock_as_a_step_of_that_instance()
    {
        // Recommendation of the authorized assistant, comment 8230320059: every step is decided under the lock of its subject, read again under it. Another
        // connection holds the lock (as the backfill does), the decision waits for it, and meanwhile the step of 19h is put in a Backfilled instance of one
        // level, as part 4i-2b writes it; once committed, the decision reads the step again and follows its instance: the only level, so it is final.
        await using var setup = await CorrectionAsync();
        var (identity, _, clock, _, correction, stepId, boss, manager) = setup;
        var events = (await EventsAsync(identity.Database)).Count;
        clock.Now = Decided;
        var flow = Guid.CreateVersion7();
        Task<(HttpStatusCode Status, JsonObject Body, string? ETag)> decision;
        await using (var holder = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync(Token);
            await HoldAsync(holder, transaction, correction);

            decision = ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
            await RequestEndpointsTests.WaitUntilBlockedAsync(identity.Database, holder, decision);
            (await WaitingApplicationLocksAsync(identity.Database)).ShouldBe(1, "the decision waits on the lock of the subject, before reading anything else");
            Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Status", "FlowInstanceId").ShouldBe(["Pending", null]);

            await BackfillAsync(holder, transaction, stepId, flow, boss);
            await transaction.CommitAsync(Token);
        }

        var (status, view, _) = await decision;
        status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Status", "FlowInstanceId", "RouteRevision").ShouldBe(["Approved", flow, 0]);
        (await SnapshotsAsync(identity.Database, TestDatabase.TenantA, flow)).Select(static row => row["Cause"]).ShouldBe(["Backfilled"]);
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)], "the last level of its instance opens nothing");
        (Read<ApprovalDecidedV1>(published[0]).StepId, Read<ApprovalDecidedV1>(published[0]).Final).ShouldBe((stepId, true));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Single(static entry => entry.Action == "ApprovalApproved");
        JsonNode.Parse(audited.ScopeJson!)!.AsObject().ContainsKey("nextStepId").ShouldBeFalse();

        // Control of the same shape, without the race: the step put in the same kind of instance before it is decided decides the same way, at once.
        await using var calm = await CorrectionAsync();
        var (identity2, _, clock2, _, correction2, stepId2, boss2, manager2) = calm;
        var flow2 = Guid.CreateVersion7();
        await using (var connection = await identity2.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
            await BackfillAsync(connection, transaction, stepId2, flow2, boss2);
            await transaction.CommitAsync(Token);
        }

        var events2 = (await EventsAsync(identity2.Database)).Count;
        clock2.Now = Decided;
        var (status2, view2, _) = await ApprovalDecisionTests.DecideAsync(manager2, stepId2, "approve", [], Guid.NewGuid(), ifMatch: null);
        status2.ShouldBe(HttpStatusCode.OK, view2.ToJsonString());
        Pick((await StepsAsync(identity2.Database, correction2)).ShouldHaveSingleItem(), "Status", "FlowInstanceId", "RouteRevision").ShouldBe(["Approved", flow2, 0]);
        var published2 = (await EventsAsync(identity2.Database)).Skip(events2).ToList();
        published2.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)]);
        Read<ApprovalDecidedV1>(published2[0]).Final.ShouldBeTrue();
    }

    [Fact]
    public async Task SUPUESTO_213_a_step_out_of_reach_or_unknown_is_404_without_waiting_for_the_lock_and_one_that_leaves_the_reach_meanwhile_is_404_without_effects()
    {
        // Recommendation of the authorized assistant, comment 8231126871: the reach admits a decision before the lock (404 at once, while another connection
        // still holds it), and is checked again once the step is read under the lock. The authorized decision does wait for it: test (6).
        await using var setup = await CorrectionAsync();
        var (identity, api, clock, _, correction, stepId, _, manager) = setup;
        var (other, _) = await WorkerAsync(identity, api);
        using var outsider = (await ApprovalDecisionTests.ManagerAsync(identity, api, other)).Client;
        clock.Now = Decided;
        var events = (await EventsAsync(identity.Database)).Count;
        var notes = await NotesAsync(identity.Database);
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count;

        await using (var holder = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync(Token);
            await HoldAsync(holder, transaction, correction);

            // A step of the tenant out of the reach of the caller (the manager of another worker) and an id that does not exist: the same 404, both well
            // before the 10 s the lock would make them wait, while it is still held.
            var foreign = ApprovalDecisionTests.DecideAsync(outsider, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
            (await Task.WhenAny(foreign, Task.Delay(TimeSpan.FromSeconds(5), Token))).ShouldBe(foreign, "a step out of reach never waits for the lock");
            var unknown = ApprovalDecisionTests.DecideAsync(outsider, Guid.CreateVersion7(), "approve", [], Guid.NewGuid(), ifMatch: null);
            (await Task.WhenAny(unknown, Task.Delay(TimeSpan.FromSeconds(5), Token))).ShouldBe(unknown, "an unknown id never waits for the lock");
            (await HeldApplicationLocksAsync(identity.Database)).ShouldBe(1, "the lock was still held when both answered");
            var (foreignStatus, foreignProblem, _) = await foreign;
            var (unknownStatus, unknownProblem, _) = await unknown;
            foreignStatus.ShouldBe(HttpStatusCode.NotFound, foreignProblem.ToJsonString());
            unknownStatus.ShouldBe(HttpStatusCode.NotFound, unknownProblem.ToJsonString());
            ((string?)foreignProblem["code"], (string?)foreignProblem["detail"]).ShouldBe(((string?)unknownProblem["code"], (string?)unknownProblem["detail"]), "the same answer");

            // The authorized manager is admitted and waits; meanwhile the step leaves their reach (reassigned to HR of the scope, as A-4 would under the
            // lock) and the lock is released: read again, the step is no longer theirs, so 404 with nothing written.
            var waiting = ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject { ["comment"] = "Procede." }, Guid.NewGuid(), ifMatch: null);
            await RequestEndpointsTests.WaitUntilBlockedAsync(identity.Database, holder, waiting);
            await using (var move = holder.CreateCommand())
            {
                move.Transaction = transaction;
                move.CommandText = "UPDATE req.ApprovalStep SET AssigneeKind = 'HrOfScope', AssigneeEmployeeId = NULL WHERE Id = @id AND Status = 'Pending';";
                move.Parameters.AddWithValue("@id", stepId);
                (await move.ExecuteNonQueryAsync(Token)).ShouldBe(1);
            }

            await transaction.CommitAsync(Token);
            var (status, problem, _) = await waiting;
            status.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
        }

        Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Status", "AssigneeKind", "DecidedByUserId").ShouldBe(["Pending", "HrOfScope", null]);
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        (await NotesAsync(identity.Database)).ShouldBe(notes);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count.ShouldBe(entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SUPUESTO_213_the_membership_the_permission_and_the_scope_of_the_caller_are_resolved_again_under_the_lock_and_a_revocation_meanwhile_has_no_effect(
        bool withInstance)
    {
        // Recommendation of the authorized assistant, comment 8231894039, for a step of 19h (the switches off) and for a step of an instance: a person who was
        // authorized when the decision started waits for the lock of the subject; meanwhile their membership (a), their role (b) or the reach of their role
        // (c) is revoked in the database, and the lock is released. Resolved again under the lock, the decision answers 403 or 404, with nothing written.
        await using var setup = await CorrectionAsync();
        var (identity, api, clock, employee, correction, stepId, boss, _) = setup;
        if (withInstance)
        {
            await FreezeAsync(identity.Database, TestDatabase.TenantA, stepId, TwoLevels(Manager(boss), Hr));
        }

        var (suspendedUser, suspended) = await AdminAsync(identity, api);
        var (revokedUser, revoked) = await AdminAsync(identity, api);
        var (other, _) = await WorkerAsync(identity, api);
        var hrUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(hrUser, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, hrUser, "HrGeneralist", "Employer", await EmployerAsync(identity.Database, employee));
        using var hr = api.CreateClient(await TokenAsync(identity, hrUser));
        var (_, control) = await AdminAsync(identity, api);
        clock.Now = Decided;
        var events = (await EventsAsync(identity.Database)).Count;
        var notes = await NotesAsync(identity.Database);
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count;

        // (a) The membership suspended while waiting: 403, as without the permission.
        var membership = await RevokedWhileWaitingAsync(
            identity, correction, stepId, suspended,
            () => identity.SetMembershipStatusAsync(suspendedUser, TestDatabase.TenantA.Value, MembershipStatus.Suspended),
            HttpStatusCode.Forbidden, "Forbidden");

        // (b) The only role that holds Approval.Decide revoked while waiting: 403.
        var permission = await RevokedWhileWaitingAsync(
            identity, correction, stepId, revoked,
            () => ExecuteAsync(
                identity.Database,
                "UPDATE org.RoleAssignment SET RevokedAtUtc = SYSUTCDATETIME(), RevokedByUserId = @user WHERE UserId = @user AND RevokedAtUtc IS NULL;",
                revokedUser),
            HttpStatusCode.Forbidden, "Forbidden");

        // Comment 8232652069: the same body for both causes, so it tells neither the state of the membership nor which permission is missing.
        Body(permission).ShouldBe(Body(membership));

        // (c) The role of HR moved to the employer of another worker while waiting: it still holds the permission, but no longer reaches this worker: 404.
        var otherEmployer = await EmployerAsync(identity.Database, other);
        await RevokedWhileWaitingAsync(
            identity, correction, stepId, hr,
            async () =>
            {
                await ExecuteAsync(
                    identity.Database,
                    "UPDATE org.RoleAssignment SET RevokedAtUtc = SYSUTCDATETIME(), RevokedByUserId = @user WHERE UserId = @user AND RevokedAtUtc IS NULL;",
                    hrUser);
                await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, hrUser, "HrGeneralist", "Employer", otherEmployer);
            },
            HttpStatusCode.NotFound, "NotFound");

        // Nothing written by any of them: the step still waits, no event, note nor entry.
        Pick((await StepsAsync(identity.Database, correction)).ShouldHaveSingleItem(), "Status", "DecidedByUserId").ShouldBe(["Pending", null]);
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        (await NotesAsync(identity.Database)).ShouldBe(notes);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count.ShouldBe(entries);

        // Control of the same shape: another person authorized all along waits for the same lock and decides once it is released.
        await using (var holder = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync(Token);
            await HoldAsync(holder, transaction, correction);
            var decision = ApprovalDecisionTests.DecideAsync(control, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
            await RequestEndpointsTests.WaitUntilBlockedAsync(identity.Database, holder, decision);
            await transaction.CommitAsync(Token);
            var (status, view, _) = await decision;
            status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        }

        (await StatusAsync(identity.Database, stepId)).ShouldBe("Approved");
        var decided = Read<ApprovalDecidedV1>((await EventsAsync(identity.Database)).Last(static message => message.Type == nameof(ApprovalDecidedV1)));
        (decided.StepId, decided.Final).ShouldBe((stepId, !withInstance), "a step of 19h is its only level; level 1 of the instance opens level 2");
    }

    // The decision of the caller waits for the lock another connection holds; meanwhile the revocation is committed; once released, the answer given.
    private static async Task<JsonObject> RevokedWhileWaitingAsync(
        IdentityServer identity, Guid correction, Guid stepId, HttpClient caller, Func<Task> revoke, HttpStatusCode expected, string code)
    {
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync(Token);
        await HoldAsync(holder, transaction, correction);
        var decision = ApprovalDecisionTests.DecideAsync(caller, stepId, "approve", new JsonObject { ["comment"] = "Procede." }, Guid.NewGuid(), ifMatch: null);
        await RequestEndpointsTests.WaitUntilBlockedAsync(identity.Database, holder, decision);
        await revoke();
        await transaction.CommitAsync(Token);
        var (status, problem, _) = await decision;
        status.ShouldBe(expected, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe(code);
        return problem;
    }

    // What a problem tells the caller, without what changes per request (instance and trace).
    private static (string?, string?, string?, int?) Body(JsonObject problem) =>
        ((string?)problem["code"], (string?)problem["title"], (string?)problem["detail"], (int?)problem["status"]);

    // A statement over the database of the test with one user as @user (as the owner).
    private static async Task ExecuteAsync(TestDatabase database, string text, Guid user)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.AddWithValue("@user", user);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task SUPUESTO_215_a_history_of_the_instance_that_cannot_be_accredited_fails_closed_without_writing_and_a_coherent_one_decides()
    {
        // Recommendation of the authorized assistant, comment 8230320059: under the lock and before writing, every step of the instance is of the same
        // holder, each earlier level has exactly one approval with who and when, and the instance has not ended. Level 2 (HR) is the pending step.
        var other = Guid.CreateVersion7();

        // Control: level 1 approved once by another user, of the same holder; the last level decides and ends the flow.
        await using (var setup = await LevelTwoAsync())
        {
            await ApprovedAsync(setup, "Approved", other);
            var (identity, _, _, _, correction, stepId, _, _) = setup.Setup;
            var (status, view, _) = await ApprovalDecisionTests.DecideAsync(setup.Admin, stepId, "approve", [], Guid.NewGuid(), ifMatch: null);
            status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
            (await StatusAsync(identity.Database, stepId)).ShouldBe("Approved");
            var final = Read<ApprovalDecidedV1>((await EventsAsync(identity.Database)).Last(static message => message.Type == nameof(ApprovalDecidedV1)));
            (final.StepId, final.Final).ShouldBe((stepId, true));
            (await StepsAsync(identity.Database, correction)).Count.ShouldBe(2, "nothing more opens");
        }

        // (1) The last level pending without the approval of level 1.
        await RefusedAsync(static _ => Task.CompletedTask);

        // (2) A step of the instance of another holder (the employee record of the boss), approved at level 1.
        await RefusedAsync(setup => ApprovedAsync(setup, "Approved", other, holder: setup.Setup.Boss));

        // (3) A rejection already in the instance, beside an approval of level 1.
        await RefusedAsync(async setup =>
        {
            await ApprovedAsync(setup, "Approved", other);
            await ApprovedAsync(setup, "Rejected", Guid.CreateVersion7());
        });

        // (4) Two approvals of level 1: whose decision it was cannot be told.
        await RefusedAsync(async setup =>
        {
            await ApprovedAsync(setup, "Approved", other);
            await ApprovedAsync(setup, "Approved", Guid.CreateVersion7());
        });
    }

    // The decision of level 2 after arrange: 500 InternalError without naming the instance, the step still pending, and no event, note nor entry.
    private async Task RefusedAsync(Func<LevelTwo, Task> arrange)
    {
        await using var setup = await LevelTwoAsync();
        await arrange(setup);
        var (identity, _, _, _, _, stepId, _, _) = setup.Setup;
        var events = (await EventsAsync(identity.Database)).Count;
        var notes = await NotesAsync(identity.Database);
        var entries = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count;

        var (status, view, _) = await ApprovalDecisionTests.DecideAsync(
            setup.Admin, stepId, "approve", new JsonObject { ["comment"] = "Procede." }, Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.InternalServerError, view.ToJsonString());
        ((string?)view["code"]).ShouldBe("InternalError");
        view.ToJsonString().ShouldNotContain(setup.Flow.ToString(), Case.Insensitive, "the answer never names the instance");
        (await StatusAsync(identity.Database, stepId)).ShouldBe("Pending");
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        (await NotesAsync(identity.Database)).ShouldBe(notes);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count.ShouldBe(entries);
    }

    // A correction whose step is the pending level 2 (HR) of an instance of two levels, and an administrator who is HR of its scope.
    private async Task<LevelTwo> LevelTwoAsync()
    {
        var setup = await CorrectionAsync();
        var (_, admin) = await AdminAsync(setup.Identity, setup.Api);
        var flow = await FreezeAsync(setup.Identity.Database, TestDatabase.TenantA, setup.StepId, TwoLevels(Manager(setup.Boss), Hr));
        await using (var connection = await setup.Identity.Database.OpenAsync(TestDatabase.TenantA))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE req.ApprovalStep SET Level = 2, AssigneeKind = 'HrOfScope', AssigneeEmployeeId = NULL WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", setup.StepId);
            (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        setup.Clock.Now = Decided;
        return new LevelTwo(setup, admin, flow);
    }

    // A decided step of level 1 in the instance of the pending step, of its holder or of the one given, decided by the user given half an hour before.
    private static async Task ApprovedAsync(LevelTwo setup, string status, Guid decidedBy, Guid? holder = null)
    {
        await using var connection = await setup.Setup.Identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind,
                Status, DueAtUtc, EscalationLevel, DecidedByUserId, DecidedAtUtc, SummaryJson, FlowInstanceId, RouteRevision)
            SELECT @id, TenantId, SubjectModule, SubjectType, SubjectId, COALESCE(@holder, SubjectEmployeeId), RequesterUserId, 1, 'HrOfScope',
                @status, DueAtUtc, 0, @user, '2027-01-16T03:00:00', SummaryJson, FlowInstanceId, RouteRevision
            FROM req.ApprovalStep WHERE Id = @step;
            """;
        command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@holder", (object?)holder ?? DBNull.Value).SqlDbType = System.Data.SqlDbType.UniqueIdentifier;
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@user", decidedBy);
        command.Parameters.AddWithValue("@step", setup.Setup.StepId);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    // The revision 0 Backfilled of one level for the pending step of 19h, and the step in it, in the transaction given (as part 4i-2b writes them).
    private static async Task BackfillAsync(SqlConnection connection, SqlTransaction transaction, Guid step, Guid flow, Guid boss)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO req.ApprovalRouteSnapshot (Id, TenantId, SubjectModule, SubjectType, SubjectId, FlowInstanceId, SubjectKind, Revision, Cause, RouteJson,
                RecordedAtUtc, ActorKind)
            SELECT @id, TenantId, SubjectModule, SubjectType, SubjectId, @flow, 'PunchCorrection', 0, 'Backfilled', @json, SYSUTCDATETIME(), 'System'
            FROM req.ApprovalStep WHERE Id = @step AND Status = 'Pending' AND FlowInstanceId IS NULL;
            UPDATE req.ApprovalStep SET FlowInstanceId = @flow, RouteRevision = 0 WHERE Id = @step AND Status = 'Pending' AND FlowInstanceId IS NULL;
            """;
        command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@flow", flow);
        command.Parameters.AddWithValue("@json", $$"""{"levels":[{"level":1,"assignee":"DirectManager","employeeId":"{{boss:D}}","userId":null}],"backfilled":true}""");
        command.Parameters.AddWithValue("@step", step);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(2, "the step of 19h was still pending and without an instance");
    }

    // The lock of the subject of the correction, taken by another connection until its transaction ends (as the backfill or a reassignment holds it).
    private static async Task HoldAsync(SqlConnection holder, SqlTransaction transaction, Guid correction)
    {
        await using var take = holder.CreateCommand();
        take.Transaction = transaction;
        take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
        take.Parameters.AddWithValue("@resource", RequestsLocks.Subject(TestDatabase.TenantA, "PunchCorrection", correction));
        ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
    }

    // How many application locks (sp_getapplock) are granted in the database of the test.
    private static async Task<int> HeldApplicationLocksAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE request_status = 'GRANT' AND resource_type = 'APPLICATION' AND resource_database_id = DB_ID();";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    // How many sessions of the database of the test wait on an application lock (sp_getapplock).
    private static async Task<int> WaitingApplicationLocksAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE request_status = 'WAIT' AND resource_type = 'APPLICATION' AND resource_database_id = DB_ID();";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<string?> StatusAsync(TestDatabase database, Guid step) =>
        (string?)(await RowAsync(database, "SELECT Status FROM req.ApprovalStep WHERE Id = @id;", step))["Status"];

    private static async Task<Dictionary<string, object?>> PunchCorrectionAsync(TestDatabase database, Guid correction) =>
        await RowAsync(database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);

    // How many messages of the type the outbox holds.
    private static async Task<int> CountOfAsync(TestDatabase database, string type) =>
        (await EventsAsync(database)).Count(message => message.Type == type);

    // The counterproposals linked to a correction (RN-187: a new correction of the approver), with their status and proposed time.
    private static async Task<List<(string Status, DateTime? Proposed)>> CounterproposalsAsync(TestDatabase database, Guid correction)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status, ProposedOccurredAtUtc FROM [time].PunchCorrection WHERE ParentCorrectionId = @id;";
        command.Parameters.AddWithValue("@id", correction);
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, DateTime?)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1)));
        }

        return rows;
    }

    private static async Task<int> NotesAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM req.RequestNote;";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static readonly Level Hr = new("HrOfScope", "HrOfScope", null, null);

    private static Level Manager(Guid employee) => new("DirectManager", "DirectManager", employee, null);

    private static Level Named(Guid user) => new("SpecificUser", "SpecificUser", null, user);

    // The canonical text of a frozen route of two levels (FrozenRouteJson.Write): each level with what it says (an intention of HR from the key, the direct
    // manager or a named user) and who it was resolved to; with require_distinct_approvers frozen as OpenApprovalConsumer writes it (part 4i-3a): with its
    // provenance when given, or the default of the catalogue (true, without valueId). A revision 0 Opened without it fails closed (SUPUESTO 216).
    private static string TwoLevels(Level level1, Level level2, bool? distinct = null)
    {
        static string Id(Guid? id) => id is { } value ? $"\"{value:D}\"" : "null";
        static string Text(int number, Level level) =>
            $"{{\"level\":{number},\"route\":\"{level.Route}\""
            + (level.Route == "SpecificUser" ? $",\"routeUserId\":{Id(level.User)}" : string.Empty)
            + (level.Route == "HrOfScope" ? ",\"policy\":{\"key\":\"Correction.employee_request_approver\",\"valueId\":null,\"value\":\"hr_of_scope\"}" : string.Empty)
            + $",\"assignee\":\"{level.Assignee}\",\"employeeId\":{Id(level.Employee)},\"userId\":{Id(level.User)}}}";
        var distinctApprovers =
            $",\"distinctApprovers\":{{\"key\":\"Approval.require_distinct_approvers\",\"valueId\":{Id(distinct is null ? null : Guid.CreateVersion7())},\"value\":{(distinct ?? true ? "true" : "false")},\"provisional\":false}}";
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

    /// <summary>A correction whose pending step is level 2 of an instance of two levels, with an administrator (HR of its scope).</summary>
    private sealed record LevelTwo(Setup Setup, HttpClient Admin, Guid Flow) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            Admin.Dispose();
            await Setup.DisposeAsync();
        }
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
    internal static async Task PolicyAsync(TestDatabase database, string policy, string key, string valueJson)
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
