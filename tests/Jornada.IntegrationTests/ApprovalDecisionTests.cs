using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests.Contracts.Approvals;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The decision of a step of the inbox (BLK-F1-019 part 19h-3; 07 API-Approvals <c>approve</c> and <c>reject</c>, RN-200..204, A-4): whoever the step is
/// assigned to, or HR of the scope, decides it once, never about their own record (RN-201); TimeTracking checks the correction first
/// (<c>IApprovalSubjectValidator</c>); the step keeps who, when and the <c>changes</c>, the comment stays apart in <c>req.RequestNote</c>, and
/// <c>ApprovalDecidedV1</c> goes to the module of the subject.
/// </summary>
public sealed class ApprovalDecisionTests(SqlServerFixture sql)
{
    private const string Comment = "Revisé la cámara de la entrada: llegó a las 8:45.";

    // 09:00 in Mexico City, when the worker clocks in; 20:00 of that day, when the correction is asked for; 21:30, when it is decided.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Decided = Instant.FromUtc(2027, 1, 16, 3, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_200_the_direct_manager_approves_the_request_once_and_the_step_keeps_who_and_when_with_the_comment_apart()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (bossUser, bossEmployee, manager) = await ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, tag) = await OpenedAsync(identity.Database, clock, correction);
        clock.Now = Decided;
        var events = (await EventsAsync(identity.Database)).Count;

        // ADR-020: every type of subject of the port has the module that checks its decisions.
        using (var tenantScope = Jornada.Infrastructure.Tenancy.TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetServices<IApprovalSubjectValidator>().Select(static validator => validator.SubjectType)
                .ShouldBe(Enum.GetValues<ApprovalSubjectType>(), ignoreOrder: true);
        }

        // An etag that is no longer the version of the step: 412, and nothing is decided.
        var (stale, staleProblem, _) = await DecideAsync(manager, stepId, "approve", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), "\"AAAAAAAAAAA\"");
        stale.ShouldBe(HttpStatusCode.PreconditionFailed, staleProblem.ToJsonString());
        ((string?)staleProblem["code"]).ShouldBe("ConcurrencyConflict");
        (await ApprovalInboxTests.StepAsync(identity.Database, correction))["Status"].ShouldBe("Pending");

        // RN-200: the manager approves it with the etag of the inbox and a comment.
        var key = Guid.NewGuid();
        var (status, view, etag) = await DecideAsync(manager, stepId, "approve", new JsonObject { ["comment"] = Comment }, key, tag);
        status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        var row = await ApprovalInboxTests.StepAsync(identity.Database, correction);
        var version = EntityTag((byte[])row["RowVersion"]!);
        JsonNode.DeepEquals(view, new JsonObject
        {
            ["stepId"] = stepId.ToString(),
            ["subjectType"] = "PunchCorrection",
            ["subjectId"] = correction.ToString(),
            ["status"] = "Approved",
            ["decidedAt"] = "2027-01-16T03:30:00.000Z",
            ["withChanges"] = false,
            ["etag"] = version,
        }).ShouldBeTrue(view.ToJsonString());
        etag.ShouldBe(version);
        version.ShouldNotBe(tag);
        Pick(row, "Status", "DecidedByUserId", "DecidedAtUtc", "DecisionPayloadJson").ShouldBe(["Approved", bossUser, Decided.ToDateTimeUtc(), null]);

        // The comment is a note apart with its commitment (as 06 ENT-PunchNote), never in the step, the event or the audit log.
        var note = await RowAsync(identity.Database, "SELECT * FROM req.RequestNote WHERE Id = @id;", (Guid)row["NoteId"]!);
        Pick(note, "EmployeeId", "Kind", "SubjectId", "Text", "AuthorUserId", "CreatedAtUtc", "RetainUntilUtc", "SuppressedAtUtc")
            .ShouldBe([employee, "DecisionComment", stepId, Comment, bossUser, Decided.ToDateTimeUtc(), null, null]);
        ((byte[])note["Commitment"]!).ShouldBe(HMACSHA256.HashData((byte[])note["Salt"]!, Encoding.UTF8.GetBytes(Comment)));

        // ApprovalDecidedV1 for TimeTracking, which applies it (part 19h-3b); one level, so final.
        var published = (await EventsAsync(identity.Database)).Skip(events).ToList();
        published.Select(static message => message.Type).ShouldBe([nameof(ApprovalDecidedV1)]);
        published[0].PayloadJson.ShouldNotContain("cámara");
        Read<ApprovalDecidedV1>(published[0]).ShouldBe(new ApprovalDecidedV1(
            stepId,
            ApprovalSubjectType.PunchCorrection,
            correction,
            ApprovalDecision.Approved,
            Final: true,
            DecisionPayloadJson: null,
            UserId.From(bossUser),
            EmployeeId.From(bossEmployee),
            Decided));
        var audited = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Where(static entry => entry.Action == "ApprovalApproved").ShouldHaveSingleItem();
        (audited.EntityType, audited.EntityId, audited.ActorKind, audited.ActorUserId).ShouldBe(("ApprovalStep", stepId.ToString("D"), "User", (Guid?)bossUser));
        var change = JsonNode.Parse(audited.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)change["field"], (string?)change["before"], (string?)change["after"]).ShouldBe(("Status", (string?)"Pending", (string?)"Approved"));
        var auditScope = JsonNode.Parse(audited.ScopeJson!)!;
        ((string?)auditScope["subjectId"], (string?)auditScope["employeeId"], (bool?)auditScope["withChanges"]).ShouldBe((correction.ToString("D"), employee.ToString("D"), (bool?)false));
        (audited.ScopeJson + audited.ChangesJson).ShouldNotContain("cámara");

        // The same key gives the same decision and nothing more (07 §1.4); another decision finds it resolved (RN-203); the inbox no longer has it.
        var (replayed, again, _) = await DecideAsync(manager, stepId, "approve", new JsonObject { ["comment"] = Comment }, key, ifMatch: null);
        replayed.ShouldBe(HttpStatusCode.OK);
        JsonNode.DeepEquals(again, view).ShouldBeTrue(again.ToJsonString());
        var (twice, problem, _) = await DecideAsync(manager, stepId, "reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), ifMatch: null);
        twice.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("RequestAlreadyResolved");
        (await EventsAsync(identity.Database)).Count.ShouldBe(events + 1);
        (await ApprovalInboxTests.ItemsAsync(manager)).ShouldBeEmpty();

        // Until the worker delivers the decision to TimeTracking (part 19h-3b, ApprovalApplicationTests), the correction waits as it was.
        (await RowAsync(identity.Database, "SELECT * FROM [time].PunchCorrection WHERE Id = @id;", correction))["Status"].ShouldBe("PendingApproval");
    }

    [Fact]
    public async Task RN_182_HR_of_the_scope_rejects_a_step_of_the_direct_manager_only_with_a_comment()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        await ManagerAsync(identity, api, employee);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee));
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await OpenedAsync(identity.Database, clock, correction);
        clock.Now = Decided;

        // RN-182, RN-184: a rejection says why; a rejection carries no changes; a comment has at most 1,000 characters.
        foreach (var body in new[] { new JsonObject(), new JsonObject { ["comment"] = "   " }, new JsonObject { ["comment"] = new string('x', 1001) } })
        {
            var (refused, problem, _) = await DecideAsync(hr, stepId, "reject", body, Guid.NewGuid(), ifMatch: null);
            refused.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            problem["errors"]!.AsObject().ContainsKey("comment").ShouldBeTrue(problem.ToJsonString());
        }

        var withChanges = new JsonObject { ["comment"] = Comment, ["changes"] = new JsonObject() };
        (await DecideAsync(hr, stepId, "reject", withChanges, Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.BadRequest, "an unknown member is refused");

        // A-4: HR of the scope decides it although it waits for the direct manager; the key is required.
        (await DecideAsync(hr, stepId, "reject", new JsonObject { ["comment"] = Comment }, key: null, ifMatch: null)).Status.ShouldBe((HttpStatusCode)428);
        var (status, view, _) = await DecideAsync(hr, stepId, "reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        ((string?)view["status"], (bool?)view["withChanges"]).ShouldBe(("Rejected", (bool?)false));
        var row = await ApprovalInboxTests.StepAsync(identity.Database, correction);
        Pick(row, "Status", "AssigneeKind", "DecisionPayloadJson").ShouldBe(["Rejected", "DirectManager", null]);
        var decided = Read<ApprovalDecidedV1>((await EventsAsync(identity.Database)).Single(static message => message.Type == nameof(ApprovalDecidedV1)));
        (decided.StepId, decided.Decision, decided.Final, decided.DecisionPayloadJson, decided.DecidedByUserId.Value)
            .ShouldBe((stepId, ApprovalDecision.Rejected, true, (string?)null, (Guid)row["DecidedByUserId"]!));
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static entry => entry.Action == "ApprovalRejected").ShouldBe(1);
    }

    [Fact]
    public async Task RN_201_nobody_decides_about_their_own_record_and_a_step_out_of_reach_is_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);

        // A person of HR who is also a worker of the tenant, with a step about their own record in their scope.
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        var own = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, person);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, own));
        using var hr = api.CreateClient(await TokenAsync(identity, person));
        var mine = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, own, Guid.CreateVersion7());

        var (status, problem, _) = await DecideAsync(hr, mine, "approve", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.Forbidden, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("ConflictOfInterest");

        // HR of another work site, and a step that does not exist: 404, the same answer (07 §2.3).
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        (await DecideAsync(elsewhere, mine, "reject", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await DecideAsync(hr, Guid.NewGuid(), "approve", new JsonObject(), Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.NotFound);
        Pick(await RowAsync(identity.Database, "SELECT * FROM req.ApprovalStep WHERE Id = @id;", mine), "Status", "DecidedByUserId").ShouldBe(["Pending", null]);
        (await EventsAsync(identity.Database)).ShouldNotContain(static message => message.Type == nameof(ApprovalDecidedV1));
    }

    [Fact]
    public async Task RN_187_a_counterproposal_is_one_the_worker_could_be_proposed_and_a_request_replaced_meanwhile_is_already_resolved()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, _, manager) = await ManagerAsync(identity, api, employee);
        clock.Now = Evening;
        var (first, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, _) = await OpenedAsync(identity.Database, clock, first);
        clock.Now = Decided;

        // The changes of a correction are {"proposed":{…}} with the values its kind changes, different from the request and from the value in force.
        await RefusedAsync(manager, stepId, new JsonArray(), "changes");
        await RefusedAsync(manager, stepId, new JsonObject { ["authorizedArrival"] = "10:30" }, "changes");
        await RefusedAsync(manager, stepId, Proposed(new JsonObject { ["punchType"] = "ClockOut" }), "changes.proposed.punchType");
        await RefusedAsync(manager, stepId, Proposed(new JsonObject { ["occurredAt"] = "2027-01-15 14:50" }), "changes.proposed.occurredAt");
        await RefusedAsync(manager, stepId, Proposed(new JsonObject { ["occurredAt"] = "2027-01-15T14:45:00.000Z" }), "changes.proposed");
        await RefusedAsync(manager, stepId, Proposed(new JsonObject { ["occurredAt"] = "2027-01-15T15:00:00.000Z" }), "changes.proposed.occurredAt");
        await RefusedAsync(manager, stepId, Proposed(new JsonObject { ["occurredAt"] = "2027-01-17T15:00:00.000Z" }), "changes.proposed.occurredAt");

        // One meaning only: a name twice (the defaults of the web would let the last one win over free text) or with another spelling is refused.
        await RefusedAsync(manager, stepId, """{"changes":{"proposed":{"occurredAt":"Texto libre","occurredAt":"2027-01-15T14:50:00.000Z"}}}""", "changes");
        await RefusedAsync(manager, stepId, """{"changes":{"proposed":{"OccurredAt":"2027-01-15T14:50:00.000Z"}}}""", "changes");
        await RefusedAsync(manager, stepId, """{"changes":{"Proposed":{"occurredAt":"2027-01-15T14:50:00.000Z"}}}""", "changes");

        // The worker replaces the request before the decision: its step waits until CancelApprovalV1 arrives, and TimeTracking finds it resolved.
        var (second, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:40:00.000Z"));
        var counter = Proposed(new JsonObject { ["occurredAt"] = "2027-01-15T14:50:00.000Z" });
        // Each body gets its own copy: a node belongs to one parent.
        var (late, problem, _) = await DecideAsync(
            manager, stepId, "approve", new JsonObject { ["changes"] = counter.DeepClone() }, Guid.NewGuid(), ifMatch: null);
        late.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("RequestAlreadyResolved");

        // RN-187: the step of the new request, approved with a counterproposal, keeps it for TimeTracking; without a comment there is no note. The step and
        // the event keep the counterproposal as it was validated, written again in its canonical form, never the text as it was sent (an escaped letter,
        // a null value its kind does not change, spaces).
        var (next, _) = await OpenedAsync(identity.Database, clock, second);
        var (status, view, _) = await DecideAsync(
            manager,
            next,
            "approve",
            """{ "comment": null, "changes": { "proposed": { "punchType": null, "occurredAt": "2027-01-15T14:50:00.000\u005A" } } }""",
            Guid.NewGuid(),
            ifMatch: null);
        status.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        ((string?)view["status"], (bool?)view["withChanges"]).ShouldBe(("Approved", (bool?)true));
        var row = await ApprovalInboxTests.StepAsync(identity.Database, second);
        Pick(row, "Status", "NoteId", "DecisionPayloadJson").ShouldBe(["Approved", null, counter.ToJsonString()]);
        var decided = Read<ApprovalDecidedV1>((await EventsAsync(identity.Database)).Single(static message => message.Type == nameof(ApprovalDecidedV1)));
        (decided.StepId, decided.SubjectId, decided.Decision, decided.DecisionPayloadJson).ShouldBe((next, second, ApprovalDecision.Approved, counter.ToJsonString()));
    }

    internal static string EntityTag(byte[] version) =>
        "\"" + Convert.ToBase64String(version).TrimEnd('=').Replace('+', '-').Replace('/', '_') + "\"";

    // The commands of TimeTracking delivered to the module of approvals: the step of the request opened (part 19h-1), with its id and its etag.
    internal static async Task<(Guid StepId, string Tag)> OpenedAsync(TestDatabase database, FieldEncryptionTests.MutableClock clock, Guid correction)
    {
        await using (var worker = ApprovalInboxTests.Worker(database, clock))
        {
            await ApprovalInboxTests.DeliverAsync(worker, database);
        }

        var row = await ApprovalInboxTests.StepAsync(database, correction);
        row["Status"].ShouldBe("Pending");
        return ((Guid)row["Id"]!, EntityTag((byte[])row["RowVersion"]!));
    }

    // A person hired and named direct manager of the worker from 2026 (D38), with their user and their employee record.
    internal static async Task<(Guid User, Guid Employee, HttpClient Client)> ManagerAsync(IdentityServer identity, ApiServer api, Guid employee)
    {
        var adminUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(adminUser, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, adminUser, "TenantAdmin", "Tenant", null);
        using var admin = api.CreateClient(await TokenAsync(identity, adminUser));
        var boss = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(boss, TestDatabase.TenantA.Value);
        var bossEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, boss);
        var (assigned, assignment) = await ReviewPunchTests.PostAsync(
            admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = bossEmployee.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
        assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        return (boss, bossEmployee, api.CreateClient(await TokenAsync(identity, boss)));
    }

    internal static JsonObject Proposed(JsonObject values) => new() { ["proposed"] = values };

    private static Task RefusedAsync(HttpClient client, Guid step, JsonNode changes, string field) =>
        RefusedAsync(client, step, new JsonObject { ["changes"] = changes }.ToJsonString(), field);

    private static async Task RefusedAsync(HttpClient client, Guid step, string body, string field)
    {
        var (status, problem, _) = await DecideAsync(client, step, "approve", body, Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
    }

    internal static Task<(HttpStatusCode Status, JsonObject Body, string? ETag)> DecideAsync(
        HttpClient client, Guid step, string action, JsonObject body, Guid? key, string? ifMatch) =>
        DecideAsync(client, step, action, body.ToJsonString(), key, ifMatch);

    // The body as text, so a test can send what a JsonObject cannot hold (a name twice, an escaped letter).
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag)> DecideAsync(
        HttpClient client, Guid step, string action, string body, Guid? key, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/approvals/{step}/{action}", UriKind.Relative))
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        if (key is { } idempotency)
        {
            request.Headers.Add("Idempotency-Key", idempotency.ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString());
    }

    private static object?[] Pick(Dictionary<string, object?> row, params string[] columns) => [.. columns.Select(column => row[column])];
}
