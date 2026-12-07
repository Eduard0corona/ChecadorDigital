using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Application;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Approvals;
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
/// The request of the worker (BLK-F1-019 part 19h-2; 07 <c>POST /corrections</c>, RN-161, RN-166, RN-187 "Solicitar"): a worker asks for a change of
/// their own record, which waits for its approver (<c>PendingApproval</c>, without a time to answer) and opens its step in the inbox of approvals through
/// <c>OpenApprovalV1</c> in the same transaction (ADR-020). A new request of the worker, or a proposal of HR, takes its place (RN-160) and cancels its step
/// (<c>CancelApprovalV1</c>); a proposal that waits for the worker is answered, never replaced by a request.
/// </summary>
public sealed class CorrectionRequestTests(SqlServerFixture sql)
{
    private const string Corrections = "/api/v1/corrections";
    private const string Reason = "Entré antes y la app no registró la hora.";

    // 09:00 in Mexico City, when the worker clocks in, and 20:00 of that day, when they ask for the correction.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly LocalDate Workday = new(2027, 1, 15);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_187_the_worker_requests_a_change_of_their_own_record_which_waits_for_its_approver_and_opens_its_step()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (other, otherClient) = await WorkerAsync(identity, api);
        var otherPunch = await RiskSignalAdditionTests.PunchAsync(otherClient, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;

        // The worker simulates it first (07: EMP may simulate), then asks for it: the entry was at 08:45, not at 09:00.
        var (simulated, simulation) = await PostAsync(client, $"{Corrections}/simulate", Simulation(ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z")));
        simulated.ShouldBe(HttpStatusCode.OK, simulation.ToJsonString());
        ((bool)simulation["valid"]!).ShouldBeTrue();
        var key = Guid.NewGuid();
        var (status, answer, location) = await RequestAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"), key);
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        var correction = Guid.Parse((string)answer["correctionId"]!);
        location.ShouldBe($"/api/v1/corrections/{correction}");
        ((string?)answer["status"]).ShouldBe("PendingApproval");
        answer.ContainsKey("responseDueAt").ShouldBeTrue("07 CorrectionProposalResult: required and nullable");
        answer["responseDueAt"].ShouldBeNull("a request waits for its approver, not for the worker (RN-163)");
        ((string?)answer["proposedLocal"]!["referenceTime"]).ShouldBe("2027-01-15T08:45:00.000-06:00");

        // The same key again answers the same request (07 §1.4).
        var (replayed, again, _) = await RequestAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"), key);
        replayed.ShouldBe(HttpStatusCode.Created);
        JsonNode.DeepEquals(again, answer).ShouldBeTrue(again.ToJsonString());

        // The row: origin Employee, PendingApproval, without a time to answer and not extemporaneous (no closed periods yet, SUPUESTO); its first event
        // Requested by its proposer, the worker.
        var recordedAt = Evening.ToDateTimeUtc();
        var row = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction);
        Pick(row, "EmployeeId", "Kind", "TargetPunchId", "Origin", "Status", "ResponseDueAtUtc", "IsExtemporaneous", "ParentCorrectionId", "ProposedAtUtc")
            .ShouldBe([employee, "ChangeTime", punch, "Employee", "PendingApproval", null, false, null, recordedAt]);
        var requester = (Guid)row["ProposedByUserId"]!;
        var first = await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id;", correction);
        Pick(first, "EventType", "FromStatus", "ToStatus", "ActorRole", "ActorUserId", "ActorKind", "RecordedAtUtc", "LedgerSeq")
            .ShouldBe(["Requested", null, "PendingApproval", "Proposer", requester, "User", recordedAt, 2L]);
        ((Guid?)(await RowAsync(identity.Database, "SELECT * FROM [time].PunchView WHERE PunchId = @id;", punch))["OpenCorrectionId"]).ShouldBe(correction);

        // The chain of the worker keeps it as any correction (06 §5.3 CorrectionProposed, origin Employee) and jornada-verify passes.
        var chain = await LedgerTests.ReadChainAsync(identity.Database, employee);
        chain.Columns.Select(static column => column.Type).ShouldBe(["PunchRecorded", "CorrectionProposed"]);
        ChainVerifier.Verify(TestDatabase.TenantA.Value, employee, chain.Entries, chain.Head).IsValid.ShouldBeTrue();
        ((string?)BodyOf(chain.Entries[1])["origin"]).ShouldBe("Employee");

        // In the same transaction: its event, and the command that opens its step, decided on the workday it corrects (ADR-020).
        var events = await EventsAsync(identity.Database);
        events.Where(static message => message.Type == nameof(CorrectionProposedV1)).Select(Read<CorrectionProposedV1>).ShouldHaveSingleItem()
            .ShouldBe(new CorrectionProposedV1(correction, EmployeeId.From(employee), Workday, CorrectionStatusCode.PendingApproval));
        events.Where(static message => message.Type == nameof(OpenApprovalV1)).Select(Read<OpenApprovalV1>).ShouldHaveSingleItem().ShouldBe(new OpenApprovalV1(
            ApprovalSubjectModule.TimeTracking,
            ApprovalSubjectType.PunchCorrection,
            correction,
            EmployeeId.From(employee),
            ApprovalSubjectKind.PunchCorrection,
            UserId.From(requester),
            Workday,
            EffectiveTo: null));

        // The audit log names it a request.
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "CorrectionRequested").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorUserId).ShouldBe(("PunchCorrection", correction.ToString("D"), (Guid?)requester));

        // Its step: without a direct manager, HR of its scope decides it (RN-161, part 19h-1).
        await using var worker = ApprovalInboxTests.Worker(identity.Database, clock);
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, correction), "AssigneeKind", "Status", "RequesterUserId")
            .ShouldBe(["HrOfScope", "Pending", requester]);
        (await ApprovalInboxTests.ItemsAsync(hr)).ShouldBe([correction]);

        // The worker reaches only their own record: another one does not exist for them, to simulate nor to request.
        (await PostAsync(client, $"{Corrections}/simulate", Simulation(ChangeTime(other, otherPunch, "2027-01-15T14:45:00.000Z")))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await RequestAsync(client, ChangeTime(other, otherPunch, "2027-01-15T14:45:00.000Z"), Guid.NewGuid())).Status.ShouldBe(HttpStatusCode.NotFound);
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", other)).ShouldBe(0);
    }

    [Fact]
    public async Task RN_166_the_worker_requests_only_workdays_of_their_window_and_HR_proposes_outside_it()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));

        // Noon of 15-feb in Mexico City: 15-jan is before today − 30 days (P.Correction.employee_request_window_days = 30, 03 §12.3), and nothing is kept.
        clock.Now = Instant.FromUtc(2027, 2, 15, 18, 0);
        var (late, problem, _) = await RequestAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"), Guid.NewGuid());
        late.ShouldBe(HttpStatusCode.UnprocessableEntity, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("CorrectionWindowExpired");
        (await CountAsync(identity.Database, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = @id;", employee)).ShouldBe(0);
        (await LedgerTests.ReadChainAsync(identity.Database, employee)).Entries.Count.ShouldBe(1);

        // The last millisecond of 14-feb there: 15-jan is today − 30 days, still inside.
        clock.Now = Instant.FromUtc(2027, 2, 15, 5, 59, 59) + Duration.FromMilliseconds(999);
        var (inside, answer, _) = await RequestAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"), Guid.NewGuid());
        inside.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());

        // The window is the one of the worker: HR proposes outside it, and its proposal takes the place of the request.
        clock.Now = Instant.FromUtc(2027, 2, 15, 18, 0);
        var (proposed, proposal, _) = await RequestAsync(hr, ChangeTime(employee, punch, "2027-01-15T14:50:00.000Z"), Guid.NewGuid());
        proposed.ShouldBe(HttpStatusCode.Created, proposal.ToJsonString());
        ((string?)proposal["status"]).ShouldBe("PendingEmployee");
    }

    [Fact]
    public async Task RN_160_a_new_request_or_a_proposal_of_HR_replaces_a_request_and_cancels_its_step_and_the_worker_answers_a_proposal_instead()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        await using var worker = ApprovalInboxTests.Worker(identity.Database, clock);
        clock.Now = Evening;
        var first = await CreatedAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        ((string?)(await ApprovalInboxTests.StepAsync(identity.Database, first))["Status"]).ShouldBe("Pending");

        // The worker asks again for the same punch: the new request takes the place of the first one, which its proposer withdraws, and its step is
        // cancelled, by nobody (no decision).
        clock.Now = Evening + Duration.FromMinutes(5);
        var before = (await EventsAsync(identity.Database)).Count;
        var second = await CreatedAsync(client, ChangeTime(employee, punch, "2027-01-15T14:40:00.000Z"));
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", first), "Status").ShouldBe(["Withdrawn"]);
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", second), "Status", "ParentCorrectionId")
            .ShouldBe(["PendingApproval", first]);
        Pick(await WithdrawalAsync(identity.Database, first), "FromStatus", "ToStatus", "ActorRole").ShouldBe(["PendingApproval", "Withdrawn", "Proposer"]);
        (await CancelsAsync(identity.Database)).ShouldBe([new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, first, ApprovalCancelReason.Superseded)]);

        // In one transaction and in the order they are consumed: the end of the first request, the cancellation of its step, the new request and its step.
        (await EventsAsync(identity.Database)).Skip(before).Select(static message => message.Type)
            .ShouldBe([nameof(CorrectionRespondedV1), nameof(CancelApprovalV1), nameof(CorrectionProposedV1), nameof(OpenApprovalV1)]);
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        var cancelledAt = (Evening + Duration.FromMinutes(5)).ToDateTimeUtc();
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, first), "Status", "DecidedByUserId", "DecidedAtUtc", "DecisionPayloadJson", "UpdatedAtUtc")
            .ShouldBe(["Cancelled", null, null, null, cancelledAt]);
        ((string?)(await ApprovalInboxTests.StepAsync(identity.Database, second))["Status"]).ShouldBe("Pending");
        (await ApprovalInboxTests.ItemsAsync(hr)).ShouldBe([second]);

        // The command again, as the outbox may deliver it: nothing more changes.
        clock.Now = Evening + Duration.FromMinutes(6);
        await ApprovalInboxTests.SendAsync(worker, new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, first, ApprovalCancelReason.Superseded));
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, first), "Status", "UpdatedAtUtc").ShouldBe(["Cancelled", cancelledAt]);

        // HR proposes another value for the punch: it takes the place of the request (RN-187: HR replaces it) and cancels its step; a proposal waits for
        // the worker, so it opens none.
        clock.Now = Evening + Duration.FromMinutes(10);
        var third = await CreatedAsync(hr, ChangeTime(employee, punch, "2027-01-15T14:30:00.000Z"));
        Pick(await WithdrawalAsync(identity.Database, second), "FromStatus", "ToStatus", "ActorRole").ShouldBe(["PendingApproval", "Withdrawn", "Hr"]);
        (await CancelsAsync(identity.Database)).ShouldBe(
        [
            new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, first, ApprovalCancelReason.Superseded),
            new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, first, ApprovalCancelReason.Superseded),
            new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, second, ApprovalCancelReason.Superseded),
        ]);
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        ((string?)(await ApprovalInboxTests.StepAsync(identity.Database, second))["Status"]).ShouldBe("Cancelled");
        (await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe(2);
        (await ApprovalInboxTests.ItemsAsync(hr)).ShouldBeEmpty();

        // The worker answers the proposal of HR (accepts it or rejects it, with another value if they want); a request does not replace it.
        var (refused, problem, _) = await RequestAsync(client, ChangeTime(employee, punch, "2027-01-15T14:35:00.000Z"), Guid.NewGuid());
        refused.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("CorrectionAlreadyOpen");
        ((string?)problem["detail"]).ShouldBe("El marcaje ya tiene una corrección que te propusieron: respóndela en lugar de solicitar otra.");
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", third), "Status").ShouldBe(["PendingEmployee"]);
    }

    [Fact]
    public async Task SEC_003_a_cancellation_of_another_tenant_or_outside_the_port_leaves_the_pending_step_as_it_is_and_is_delivered_without_a_retry()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        await using var worker = ApprovalInboxTests.Worker(identity.Database, clock);
        clock.Now = Evening;
        var request = await CreatedAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);

        // An open step has not changed yet (UpdatedAtUtc NULL); any later write would stamp it.
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, request), "Status", "UpdatedAtUtc").ShouldBe(["Pending", null]);

        // A command of B that names the pending step of A: run as A, it would cancel it; in B the step is not found, so nothing changes in either tenant.
        clock.Now = Evening + Duration.FromMinutes(5);
        await ApprovalInboxTests.SendAsync(worker, new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, request, ApprovalCancelReason.Superseded), TestDatabase.TenantB);
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, request), "Status", "UpdatedAtUtc").ShouldBe(["Pending", null], "the command of B did not run as A");
        (await ApprovalInboxTests.CountAsync(identity.Database, TestDatabase.TenantB)).ShouldBe(0);

        // A subject or a reason outside the port (a newer sender): dropped, and delivered without an error, so it is not retried (DeliverAsync checks it).
        await ApprovalInboxTests.SendAsync(worker, new CancelApprovalV1((ApprovalSubjectType)7, request, ApprovalCancelReason.Superseded));
        await ApprovalInboxTests.SendAsync(worker, new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, request, (ApprovalCancelReason)7));
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, request), "Status", "UpdatedAtUtc").ShouldBe(["Pending", null], "a command outside the port is dropped");

        // Control: the same command, of A and inside the port, cancels the step.
        await ApprovalInboxTests.SendAsync(worker, new CancelApprovalV1(ApprovalSubjectType.PunchCorrection, request, ApprovalCancelReason.Superseded));
        await ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, request), "Status", "UpdatedAtUtc")
            .ShouldBe(["Cancelled", (Evening + Duration.FromMinutes(5)).ToDateTimeUtc()]);
    }

    [Fact]
    public async Task RN_160_a_cancellation_delivered_while_the_opening_of_its_step_has_not_committed_waits_for_it_and_cancels_the_step()
    {
        // With read committed snapshot, as Azure SQL runs (05 §11.3, ADR-019): without the lock of the subject the cancellation would read no step,
        // finish at once and leave it pending; with locking reads it would wait for the row instead, and the test would pass without the lock.
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        await using var worker = ApprovalInboxTests.Worker(identity.Database, clock);
        clock.Now = Evening;
        var first = await CreatedAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var open = Read<OpenApprovalV1>((await EventsAsync(identity.Database)).Single(static message => message.Type == nameof(OpenApprovalV1)));
        await ApprovalInboxTests.SetAsideAsync(identity.Database);

        // One worker delivers the opening of the first request: it reads its card while the request still waits and writes its step, not committed yet.
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opening = Task.Run(
            async () =>
            {
                using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
                await using var scope = worker.CreateAsyncScope();
                var consumer = scope.ServiceProvider.GetRequiredService<OpenApprovalConsumer>();
                var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
                    async token =>
                    {
                        await consumer.HandleAsync(open, new IntegrationEventContext(Guid.CreateVersion7(), TestDatabase.TenantA, Evening), token);
                        written.SetResult();
                        await commit.Task.WaitAsync(token);
                        return Result.Success(0);
                    },
                    Token);
                result.IsSuccess.ShouldBeTrue();
            },
            Token);
        await written.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        // Meanwhile the worker asks again: the first request is withdrawn and its cancellation committed. Another worker delivers it: it waits for the
        // lock the opening holds instead of finding no step (the snapshot does not show the step that has not committed) and leaving it pending.
        clock.Now = Evening + Duration.FromMinutes(5);
        var second = await CreatedAsync(client, ChangeTime(employee, punch, "2027-01-15T14:40:00.000Z"));
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", first), "Status").ShouldBe(["Withdrawn"]);
        var cancelling = ApprovalInboxTests.DeliverAsync(worker, identity.Database);
        await Task.Delay(TimeSpan.FromMilliseconds(500), Token);
        cancelling.IsCompleted.ShouldBeFalse("the cancellation waits for the lock of its subject");

        commit.SetResult();
        await opening;
        await cancelling;
        Pick(await ApprovalInboxTests.StepAsync(identity.Database, first), "Status", "DecidedByUserId", "UpdatedAtUtc")
            .ShouldBe(["Cancelled", null, (Evening + Duration.FromMinutes(5)).ToDateTimeUtc()]);
        ((string?)(await ApprovalInboxTests.StepAsync(identity.Database, second))["Status"]).ShouldBe("Pending");
        (await ApprovalInboxTests.CountAsync(identity.Database)).ShouldBe(2);
    }

    [Fact]
    public async Task RN_201_HR_who_is_also_a_worker_asks_for_a_correction_of_their_own_record_as_its_worker()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));

        // A worker who is also HR of their own work site, so the grant of HR reaches their record.
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, person);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        using var client = api.CreateClient(await TokenAsync(identity, person));
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        clock.Now = Evening;

        // Nobody proposes to themselves (RN-201 (1)): it is a request that someone else approves.
        var (status, answer, _) = await RequestAsync(client, ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"), Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        ((string?)answer["status"]).ShouldBe("PendingApproval");
        Pick(await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", Guid.Parse((string)answer["correctionId"]!)), "Origin")
            .ShouldBe(["Employee"]);
    }

    private static JsonObject ChangeTime(Guid employee, Guid punch, string at) => new()
    {
        ["employeeId"] = employee.ToString(),
        ["workdayDate"] = "2027-01-15",
        ["kind"] = "ChangeTime",
        ["targetPunchId"] = punch.ToString(),
        ["proposed"] = new JsonObject { ["occurredAt"] = at },
        ["reasonCode"] = "AppFailure",
        ["reasonText"] = Reason,
    };

    // The body of the simulation is the change alone: it has no reason, and a field it does not know is refused (07 CorrectionSimulationRequest).
    private static JsonObject Simulation(JsonObject request)
    {
        request.Remove("reasonCode");
        request.Remove("reasonText");
        return request;
    }

    private static async Task<Guid> CreatedAsync(HttpClient client, JsonObject body)
    {
        var (status, answer, _) = await RequestAsync(client, body, Guid.NewGuid());
        status.ShouldBe(HttpStatusCode.Created, answer.ToJsonString());
        return Guid.Parse((string)answer["correctionId"]!);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> RequestAsync(HttpClient client, JsonObject body, Guid key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Corrections, UriKind.Relative)) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key.ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.OriginalString);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, string path, JsonObject body)
    {
        using var response = await client.PostAsJsonAsync(new Uri(path, UriKind.Relative), body, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static async Task<List<CancelApprovalV1>> CancelsAsync(TestDatabase database) =>
        [.. (await EventsAsync(database)).Where(static message => message.Type == nameof(CancelApprovalV1)).Select(Read<CancelApprovalV1>)];

    private static Task<Dictionary<string, object?>> WithdrawalAsync(TestDatabase database, Guid correction) =>
        RowAsync(database, "SELECT * FROM [time].PunchCorrectionEvent WHERE CorrectionId = @id AND EventType = 'Withdrawn';", correction);

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];

    private static async Task<int> CountAsync(TestDatabase database, string query, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@id", id);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
