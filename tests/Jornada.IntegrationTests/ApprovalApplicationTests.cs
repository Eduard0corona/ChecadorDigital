using System.Buffers.Text;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// TimeTracking applies the decision of the approver of a request of the worker (BLK-F1-019 part 19h-3b; ADR-020 <c>ApprovalDecidedV1</c>, RN-187 from
/// <c>PendingApproval</c>, RN-161, RN-200): the worker delivers the event and the correction takes its step, once, with the approver as its actor and its
/// entry in the chain of the worker; approved as it was, it is applied as an acceptance; rejected, it frees the punch; approved with changes, it is
/// withdrawn for a counterproposal that waits for the worker.
/// </summary>
public sealed class ApprovalApplicationTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Reason = "El trabajador avisó que entró antes.";
    private const string Comment = "Revisé la cámara de la entrada.";

    // 09:00 in Mexico City, when the worker clocks in; 20:00 of that day, when the correction is asked for; 21:30, when it is decided; a minute later,
    // when the worker delivers the decision to TimeTracking.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Decided = Instant.FromUtc(2027, 1, 16, 3, 30);
    private static readonly Instant Applied = Instant.FromUtc(2027, 1, 16, 3, 31);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_200_a_request_approved_as_it_was_is_applied_as_an_acceptance_once_with_the_approver_in_its_step_and_its_entry()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (bossUser, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        clock.Now = Decided;
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Applied;
        await AppliedAsync(identity.Database, clock);

        // RN-187: agreed by the approver and applied as an acceptance (RN-162), at the time TimeTracking applies it, with no note of its own.
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(row, "Status", "StatusChangedAtUtc", "AppliedAtUtc").ShouldBe(["Accepted", Applied.ToDateTimeUtc(), Applied.ToDateTimeUtc()]);
        var steps = await StepsAsync(identity.Database, correction);
        Pick(steps[^1], "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "NoteId", "RecordedAtUtc")
            .ShouldBe(["ApprovedAsIs", "PendingApproval", "Accepted", "Approver", bossUser, null, Applied.ToDateTimeUtc()]);
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "EffectiveOccurredAtUtc", "IsCorrected", "OpenCorrectionId").ShouldBe([new DateTime(2027, 1, 15, 14, 45, 0, DateTimeKind.Utc), true, null]);

        // The chain of the worker: the step of the approver, with the content they approved; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns[^1].Type.ShouldBe("CorrectionResponded");
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        Same(BodyOf(chain.Entries[^1]), new JsonObject
        {
            ["correctionId"] = correction.ToString(),
            ["event"] = "ApprovedAsIs",
            ["actorRole"] = "Approver",
            ["actor"] = bossUser.ToString(),
            ["contentSha256"] = content,
            ["deviceId"] = null,
            ["ipCommitment"] = null,
            ["reauthAt"] = null,
            ["noteCommitment"] = null,
        });

        // The answer for Notifications and Attendance, and the days of the old and new time (05 §11.2); the audit log names the step, never the comment.
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(WorkdayInputsChangedV1)]);
        Read<CorrectionRespondedV1>(published[0]).ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Accepted));
        Read<WorkdayInputsChangedV1>(published[1]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.CorrectionApplied));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionApprovedAsIs").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId).ShouldBe(("PunchCorrection", correction.ToString("D")));
        var auditScope = JsonNode.Parse(audited.ScopeJson!)!;
        ((string?)auditScope["approvalStepId"], (string?)auditScope["decidedBy"], (string?)auditScope["counterProposalId"])
            .ShouldBe((stepId.ToString("D"), bossUser.ToString("D"), (string?)null));
        var change = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)change["field"], (string?)change["before"], (string?)change["after"]).ShouldBe(("Status", (string?)"PendingApproval", (string?)"Accepted"));
        (audited.ScopeJson + audited.ChangesJson).ShouldNotContain("cámara");

        // The same decision delivered again: the correction no longer waits for approval, so nothing more is written and nothing is retried.
        var again = Read<ApprovalDecidedV1>((await EventsAsync(identity.Database)).Single(static message => message.Type == nameof(ApprovalDecidedV1)));
        again.DecidedByEmployeeId.ShouldNotBeNull("Requests names the employee record of who decided");
        var before = (await EventsAsync(identity.Database)).Count;
        await using (var worker = ApprovalInboxTests.Worker(identity.Database, clock))
        {
            await ApprovalInboxTests.SendAsync(worker, again);
        }

        await AppliedAsync(identity.Database, clock);
        (await StepsAsync(identity.Database, correction)).Count.ShouldBe(steps.Count);
        (await EventsAsync(identity.Database)).Count.ShouldBe(before + 1, "only the decision sent again");
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(chain.Entries.Count);
    }

    [Fact]
    public async Task RN_187_a_request_rejected_by_its_approver_frees_the_punch_and_the_worker_can_ask_again()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (bossUser, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        clock.Now = Decided;
        (await ApprovalDecisionTests.DecideAsync(manager, stepId, "reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), ifMatch: null)).Status
            .ShouldBe(HttpStatusCode.OK);
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Applied;
        await AppliedAsync(identity.Database, clock);

        // RN-187: rejected by the approver. Its comment stays with the step in Requests (CK_PunchCorrectionEvent_Note admits this rejection without a note).
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(row, "Status", "StatusChangedAtUtc", "AppliedAtUtc").ShouldBe(["Rejected", Applied.ToDateTimeUtc(), null]);
        Pick((await StepsAsync(identity.Database, correction))[^1], "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "NoteId")
            .ShouldBe(["Rejected", "PendingApproval", "Rejected", "Approver", bossUser, null]);
        (await ApprovalInboxTests.StepAsync(identity.Database, correction))["NoteId"].ShouldNotBeNull();

        // RN-165: the value in force does not change, and the punch is free again.
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "EffectiveOccurredAtUtc", "IsCorrected", "OpenCorrectionId").ShouldBe([new DateTime(2027, 1, 15, 15, 0, 0, DateTimeKind.Utc), false, null]);
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1)]);
        Read<CorrectionRespondedV1>(published[0]).ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Rejected));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionRejected").ShouldHaveSingleItem();
        ((string?)JsonNode.Parse(audited.ScopeJson!)!["approvalStepId"]).ShouldBe(stepId.ToString("D"));
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns[^1].Type.ShouldBe("CorrectionResponded");
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // A rejected request waits for nobody: the worker asks again, and the new request reaches the inbox of the manager.
        clock.Now = Applied + Duration.FromMinutes(5);
        var (next, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:40:00.000Z"));
        await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, next);
        (await ApprovalInboxTests.ItemsAsync(manager)).ShouldBe([next]);
    }

    [Fact]
    public async Task RN_187_a_request_approved_with_changes_is_withdrawn_for_a_counterproposal_of_the_manager_that_waits_for_the_worker()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (bossUser, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        clock.Now = Decided;
        var changes = ApprovalDecisionTests.Proposed(new JsonObject { ["occurredAt"] = "2027-01-15T14:50:00.000Z" });
        (await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject { ["changes"] = changes }, Guid.NewGuid(), ifMatch: null)).Status
            .ShouldBe(HttpStatusCode.OK);
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Applied;
        await AppliedAsync(identity.Database, clock);

        // RN-187: the request is withdrawn by the step of the approver.
        var parent = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(parent, "Status", "StatusChangedAtUtc", "AppliedAtUtc").ShouldBe(["Withdrawn", Applied.ToDateTimeUtc(), null]);
        Pick((await StepsAsync(identity.Database, correction))[^1], "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "NoteId")
            .ShouldBe(["ApprovedWithChanges", "PendingApproval", "Withdrawn", "Approver", bossUser, null]);

        // Its counterproposal: a proposal of the direct manager, linked to it, for the same punch, with its reason and its own time to answer (RN-163).
        var counter = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE ParentCorrectionId = @id;", correction);
        var counterId = (Guid)counter["Id"]!;
        Pick(counter, "EmployeeId", "Kind", "TargetPunchId", "ProposedOccurredAtUtc", "ReasonCode", "Origin", "ProposedByUserId", "Status", "ProposedAtUtc", "ResponseDueAtUtc")
            .ShouldBe([
                employee,
                "ChangeTime",
                punch,
                new DateTime(2027, 1, 15, 14, 50, 0, DateTimeKind.Utc),
                "ForgotToPunch",
                "Manager",
                bossUser,
                "PendingEmployee",
                Applied.ToDateTimeUtc(),
                new DateTime(2027, 1, 21, 5, 59, 59, 999, DateTimeKind.Utc),
            ]);
        Pick((await StepsAsync(identity.Database, counterId)).ShouldHaveSingleItem(), "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId")
            .ShouldBe(["CounterProposed", null, "PendingEmployee", "Proposer", bossUser]);
        var reason = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)counter["ReasonNoteId"]!);
        var requested = await RowAsync(identity.Database, "SELECT * FROM [time].PunchNote WHERE Id = @id;", (Guid)parent["ReasonNoteId"]!);
        Pick(reason, "Kind", "SubjectId", "Text", "AuthorUserId").ShouldBe(["CorrectionReason", counterId, Reason, requested["AuthorUserId"]]);

        // RN-160: the punch is held for the counterproposal, and its value in force waits for the answer of the worker.
        var view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "EffectiveOccurredAtUtc", "OpenCorrectionId").ShouldBe([new DateTime(2027, 1, 15, 15, 0, 0, DateTimeKind.Utc), counterId]);

        // The answer to the request, then the new proposal for Notifications; the chain has both, and jornada-verify passes.
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(CorrectionProposedV1)]);
        Read<CorrectionRespondedV1>(published[0]).ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Withdrawn));
        Read<CorrectionProposedV1>(published[1]).ShouldBe(new CorrectionProposedV1(counterId, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.PendingEmployee));
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.TakeLast(2).Select(static column => column.Type).ShouldBe(["CorrectionResponded", "CorrectionProposed"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();

        // The audit log: the request approved with changes, naming its counterproposal, and the counterproposal proposed, naming the request and the step.
        var entries = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        var approved = entries.Where(static entry => entry.Action == "CorrectionApprovedWithChanges").ShouldHaveSingleItem();
        ((string?)JsonNode.Parse(approved.ScopeJson!)!["counterProposalId"]).ShouldBe(counterId.ToString("D"));
        var proposed = entries.Where(entry => entry.Action == "CorrectionProposed" && entry.EntityId == counterId.ToString("D")).ShouldHaveSingleItem();
        var proposedScope = JsonNode.Parse(proposed.ScopeJson!)!;
        ((string?)proposedScope["parentCorrectionId"], (string?)proposedScope["approvalStepId"]).ShouldBe((correction.ToString("D"), stepId.ToString("D")));

        // The worker reads it as a proposal of their manager and accepts it (RN-161): the counterproposal is the value in force.
        var (status, detail) = await PunchReadTests.GetAsync(client, $"{Corrections}/{counterId}");
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        ((string?)detail["origin"], (string?)detail["parentCorrectionId"], (string?)detail["status"]).ShouldBe(("Manager", correction.ToString(), "PendingEmployee"));
        ((string?)detail["reason"]!["text"]).ShouldBe(Reason);
        clock.Now = Applied + Duration.FromMinutes(5);
        var (accepted, answer) = await CorrectionAcceptanceTests.AcceptAsync(client, counterId, (string)detail["contentSha256"]!, Guid.NewGuid());
        accepted.ShouldBe(HttpStatusCode.OK, answer.ToJsonString());
        view = await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch);
        Pick(view, "EffectiveOccurredAtUtc", "OpenCorrectionId").ShouldBe([new DateTime(2027, 1, 15, 14, 50, 0, DateTimeKind.Utc), null]);
    }

    [Fact]
    public async Task SUPUESTO_271_the_counterproposal_of_a_manager_deciding_for_a_worker_without_an_adscription_in_force_is_of_HR_by_its_real_author()
    {
        // Decision of the owner in the session of #600 ("Dejarlo como Hr"): the origin follows GetDirectManagerAsync at DecidedAt. A worker without an
        // adscription in force then (ended the day before, with the assignment of the manager still open: data the API does not leave) has no direct manager
        // accredited, so the counterproposal of that manager is of HR; its author is still the manager who decided. The control of the same shape, placed
        // that day, is of the manager.
        var decided = Instant.FromUtc(2027, 1, 16, 18, 0);
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (ana, anaClient) = await WorkerAsync(identity, api);
        var (bruno, brunoClient) = await WorkerAsync(identity, api);
        var anaPunch = await RiskSignalAdditionTests.PunchAsync(anaClient, Nine);
        var brunoPunch = await RiskSignalAdditionTests.PunchAsync(brunoClient, Nine);
        var (anaBossUser, _, anaBoss) = await ApprovalDecisionTests.ManagerAsync(identity, api, ana);
        var (brunoBossUser, _, brunoBoss) = await ApprovalDecisionTests.ManagerAsync(identity, api, bruno);
        clock.Now = Evening;
        var (anaCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(anaClient, CorrectionAcceptanceTests.ChangeTime(ana, anaPunch, "2027-01-15T14:45:00.000Z"));
        var (brunoCorrection, _) = await CorrectionAcceptanceTests.ProposedAsync(brunoClient, CorrectionAcceptanceTests.ChangeTime(bruno, brunoPunch, "2027-01-15T14:45:00.000Z"));
        var (anaStep, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, anaCorrection);
        var (brunoStep, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, brunoCorrection);

        // Ana's adscription ends on the 16th (the day of the decision is out, ValidTo exclusive); Bruno's, the control, on the 17th.
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-16' WHERE EmployeeId = '{ana:D}' AND ValidTo IS NULL;
                UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-17' WHERE EmployeeId = '{bruno:D}' AND ValidTo IS NULL;
                """);
        }

        clock.Now = decided;
        var changes = ApprovalDecisionTests.Proposed(new JsonObject { ["occurredAt"] = "2027-01-15T14:50:00.000Z" });
        (await ApprovalDecisionTests.DecideAsync(anaBoss, anaStep, "approve", new JsonObject { ["changes"] = changes.DeepClone() }, Guid.NewGuid(), ifMatch: null)).Status
            .ShouldBe(HttpStatusCode.OK, "the team of a manager is the open assignment (ManagerClosure), not the adscription");
        (await ApprovalDecisionTests.DecideAsync(brunoBoss, brunoStep, "approve", new JsonObject { ["changes"] = changes.DeepClone() }, Guid.NewGuid(), ifMatch: null)).Status
            .ShouldBe(HttpStatusCode.OK);
        clock.Now = decided + Duration.FromMinutes(1);
        await AppliedAsync(identity.Database, clock);

        var anaCounter = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE ParentCorrectionId = @id;", anaCorrection);
        var brunoCounter = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE ParentCorrectionId = @id;", brunoCorrection);
        Pick(anaCounter, "Origin", "ProposedByUserId", "Status").ShouldBe(["Hr", anaBossUser, "PendingEmployee"], "no direct manager accredited at DecidedAt");
        Pick(brunoCounter, "Origin", "ProposedByUserId", "Status").ShouldBe(["Manager", brunoBossUser, "PendingEmployee"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", anaCorrection), "Status").ShouldBe(["Withdrawn"]);

        // The same decision of Ana's step delivered again (review 8296601574): the very ApprovalDecidedV1 that Requests published, sent once more through
        // the outbox, finds the request withdrawn, so it adds nothing: one child of the mother with the same id, origin, author and state, the mother
        // withdrawn once, and no event besides the one sent again.
        var anaDecision = (await EventsAsync(identity.Database))
            .Where(static message => message.Type == nameof(ApprovalDecidedV1))
            .Select(static message => Read<ApprovalDecidedV1>(message))
            .Single(decision => decision.StepId == anaStep);
        var motherSteps = (await StepsAsync(identity.Database, anaCorrection)).Count;
        var childSteps = (await StepsAsync(identity.Database, (Guid)anaCounter["Id"]!)).Count;
        var events = (await EventsAsync(identity.Database)).Count;
        await using (var worker = ApprovalInboxTests.Worker(identity.Database, clock))
        {
            await ApprovalInboxTests.SendAsync(worker, anaDecision);
        }

        await AppliedAsync(identity.Database, clock);
        var children = await RowsAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE ParentCorrectionId = @id;", anaCorrection);
        Pick(children.ShouldHaveSingleItem(), "Id", "Origin", "ProposedByUserId", "Status").ShouldBe([anaCounter["Id"], "Hr", anaBossUser, "PendingEmployee"]);
        (await StepsAsync(identity.Database, anaCorrection)).Count.ShouldBe(motherSteps, "the mother is withdrawn once");
        (await StepsAsync(identity.Database, anaCorrection)).Count(static step => (string?)step["ToStatus"] == "Withdrawn").ShouldBe(1);
        (await StepsAsync(identity.Database, (Guid)anaCounter["Id"]!)).Count.ShouldBe(childSteps);
        (await EventsAsync(identity.Database)).Count.ShouldBe(events + 1, "only the decision sent again");
    }

    // Every row of a query over one id.
    private static async Task<List<Dictionary<string, object?>>> RowsAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, index => reader.IsDBNull(index) ? null : reader.GetValue(index)));
        }

        return rows;
    }

    [Fact]
    public async Task RN_161_an_added_punch_is_approved_as_it_was_only_while_the_worker_had_a_labour_relation_at_its_time()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, AddedExit(employee));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        clock.Now = Decided;

        // The relation of the worker no longer covers the time of the punch (its hiring date was moved): approving it as it was is 409, and the step waits.
        await HiredAsync(identity.Database, employee, "2027-01-16");
        var (refused, problem, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject(), Guid.NewGuid(), ifMatch: null);
        refused.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("CorrectionNotApplicable");
        (await ApprovalInboxTests.StepAsync(identity.Database, correction))["Status"].ShouldBe("Pending");

        // Restored, it is approved; then the relation changes again before TimeTracking applies it: the decision no longer fits, and it is dropped
        // without writing anything (not retried); the request stays as it was.
        await HiredAsync(identity.Database, employee, "2000-01-01");
        (await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject(), Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.OK);
        await HiredAsync(identity.Database, employee, "2027-01-16");
        var events = (await EventsAsync(identity.Database)).Count;
        var steps = (await StepsAsync(identity.Database, correction)).Count;
        var entries = (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count;

        clock.Now = Applied;
        await AppliedAsync(identity.Database, clock);
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("PendingApproval");
        (await StepsAsync(identity.Database, correction)).Count.ShouldBe(steps);
        (await EventsAsync(identity.Database)).Count.ShouldBe(events);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(entries);
    }

    [Fact]
    public async Task RN_161_an_added_punch_approved_as_it_was_records_its_punch_by_the_approver_after_the_step_with_its_entry_in_the_chain()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var entry = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", punch);
        var (bossUser, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, content) = await CorrectionAcceptanceTests.ProposedAsync(client, AddedExit(employee));
        var (stepId, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        clock.Now = Decided;
        var (decided, decision, _) = await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject(), Guid.NewGuid(), ifMatch: null);
        decided.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        var events = (await EventsAsync(identity.Database)).Count;

        clock.Now = Applied;
        await AppliedAsync(identity.Database, clock);

        // RN-162: with a labour relation at its time, approved as it was is accepted with the punch it created, at the time TimeTracking applies it.
        var recordedAt = Applied.ToDateTimeUtc();
        var exit = new DateTime(2027, 1, 16, 0, 0, 0, DateTimeKind.Utc);
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(row, "Status", "StatusChangedAtUtc", "AppliedAtUtc").ShouldBe(["Accepted", recordedAt, recordedAt]);
        var created = row["CreatedPunchId"].ShouldBeOfType<Guid>();
        created.ShouldNotBe(punch);
        Pick((await StepsAsync(identity.Database, correction))[^1], "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "NoteId", "RecordedAtUtc")
            .ShouldBe(["ApprovedAsIs", "PendingApproval", "Accepted", "Approver", bossUser, null, recordedAt]);

        // RF-COR-001: a punch of its own, channel Correction, recorded by the approver who decided it, where the worker was placed at its time.
        var added = await RowAsync(identity.Database, "SELECT * FROM [time].Punch WHERE Id = @id;", created);
        Pick(added, "EmployeeId", "EmployerId", "WorkSiteId", "ClientPunchId", "PunchType", "Channel", "CorrectionId", "CapturedOffline", "RecordedByUserId")
            .ShouldBe([employee, entry["EmployerId"], entry["WorkSiteId"], created, "ClockOut", "Correction", correction, false, bossUser]);
        Pick(added, "TrustedOccurredAtUtc", "TrustedTimeSource", "TimeEvidenceStatus", "ReceivedAtUtc", "RecordedAtUtc", "InitialStatus")
            .ShouldBe([exit, "Unverifiable", "UnanchoredEstimate", recordedAt, recordedAt, "Valid"]);
        ((byte[])added["EnvelopeSha256"]!).ShouldBe(Base64Url.DecodeFromChars(content), "the content the worker asked for and the approver agreed");
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", created),
                "EmployeeId", "OriginalOccurredAtUtc", "EffectiveOccurredAtUtc", "EffectivePunchType", "CurrentStatus", "IsCorrected", "OpenCorrectionId")
            .ShouldBe([employee, exit, exit, "ClockOut", "Valid", true, null]);

        // 05 §5.5: the step of the approver, then the punch it created, under the employer of the request; jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed", "CorrectionResponded", "PunchRecorded"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        var envelopes = chain.Entries.Select(static stored => LedgerEntryV1.Parse(stored.CanonicalBytes)).ToList();
        envelopes[3].Source.ShouldBe(created);
        envelopes[3].Employer.ShouldBe(envelopes[1].Employer);
        Pick(BodyOf(chain.Entries[2]), "event", "actorRole", "actor").ShouldBe(["ApprovedAsIs", "Approver", bossUser.ToString()]);
        Pick(BodyOf(chain.Entries[3]), "punchType", "channel", "clientPunchId", "occurredAt", "receivedAt", "status", "correctionId")
            .ShouldBe(["ClockOut", "Correction", created.ToString(), "2027-01-16T00:00:00.000Z", "2027-01-16T03:31:00.000Z", "Valid", correction.ToString()]);

        // The answer, the punch (channel Correction) and the days around its time (RN-004).
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(CorrectionRespondedV1), nameof(PunchRecordedV1), nameof(WorkdayInputsChangedV1)]);
        Read<CorrectionRespondedV1>(published[0]).ShouldBe(new CorrectionRespondedV1(correction, EmployeeId.From(employee), new LocalDate(2027, 1, 15), CorrectionStatusCode.Accepted));
        Read<PunchRecordedV1>(published[1]).ShouldBe(new PunchRecordedV1(
            created, EmployeeId.From(employee), PunchTypeCode.ClockOut, Instant.FromDateTimeUtc(exit), PunchStatusCode.Valid, PunchChannelCode.Correction, Offline: false));
        Read<WorkdayInputsChangedV1>(published[2]).ShouldBe(
            new WorkdayInputsChangedV1(EmployeeId.From(employee), new LocalDate(2027, 1, 14), new LocalDate(2027, 1, 16), WorkdayInputsChange.CorrectionApplied));
    }

    // 18:00 in Mexico City of the 15th, the exit the worker forgot to record.
    private static JsonObject AddedExit(Guid employee) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = "2027-01-15",
        ["kind"] = "AddPunch",
        ["proposed"] = new JsonObject { ["punchType"] = "ClockOut", ["occurredAt"] = "2027-01-16T00:00:00.000Z" },
        ["reasonCode"] = "ForgotToPunch",
        ["reasonText"] = "Salí a las 18:00 y olvidé marcar.",
    };

    // The worker delivers every message of the outbox, the decisions to TimeTracking among them: each one without an error, so none is retried.
    internal static async Task AppliedAsync(TestDatabase database, FieldEncryptionTests.MutableClock clock)
    {
        await using (var worker = ApprovalInboxTests.Worker(database, clock))
        {
            await ApprovalInboxTests.DeliverAsync(worker, database);
        }

        (await EventsAsync(database)).Where(static message => message.Type == nameof(ApprovalDecidedV1))
            .Select(static message => (message.ProcessedAtUtc is not null, message.LastError)).ShouldAllBe(static delivery => delivery.Item1 && delivery.LastError == null);
    }

    /// <summary>Each event of the correction, oldest first, with all its columns.</summary>
    internal static async Task<List<Dictionary<string, object?>>> StepsAsync(TestDatabase database, Guid correction)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id ORDER BY LedgerSeq;";
        command.Parameters.AddWithValue("@id", correction);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<Dictionary<string, object?>>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, index => reader.IsDBNull(index) ? null : reader.GetValue(index)));
        }

        return rows;
    }

    // The hiring date of the relation of the worker, changed as an administration outside the API would.
    private static async Task HiredAsync(TestDatabase database, Guid employee, string date)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE org.Employment SET HireDate = @date WHERE EmployeeId = @id;";
        command.Parameters.AddWithValue("@id", employee);
        command.Parameters.AddWithValue("@date", DateOnly.ParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static object?[] Pick(JsonObject node, params string[] fields) =>
    [
        .. fields.Select(field => node[field] switch
        {
            null => (object?)null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            JsonValue value when value.TryGetValue<bool>(out var flag) => flag,
            var other => other.ToJsonString(),
        }),
    ];
}
