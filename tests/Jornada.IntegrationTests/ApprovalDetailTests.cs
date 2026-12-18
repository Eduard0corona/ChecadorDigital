using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The detail of a step of approval (BLK-F2-004 part 4f-2; 07 API-Approvals <c>GET /approvals/{stepId}</c>, UX-052): whoever the inbox shows a step to
/// reads it with the same card, context and etag, also once it no longer waits, and then sees who resolved it and when (a decision or a reassignment),
/// never the comment; the worker it is about never reads it (RN-201), and a step out of the scope or of another tenant does not exist (SEC-028, SEC-003).
/// </summary>
public sealed class ApprovalDetailTests(SqlServerFixture sql)
{
    private const string Comment = "Revisé la cámara de la entrada: llegó a las 8:45.";

    // 09:00 in Mexico City, when the worker clocks in; 20:00 of that day, when the correction is asked for; 21:30, when it is decided; noon of the next
    // day, when it is reassigned.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);
    private static readonly Instant Evening = Instant.FromUtc(2027, 1, 16, 2, 0);
    private static readonly Instant Decided = Instant.FromUtc(2027, 1, 16, 3, 30);
    private static readonly Instant Reassigned = Instant.FromUtc(2027, 1, 16, 18, 0);

    private static readonly string[] Fields =
    [
        "stepId", "subjectType", "subjectId", "level", "status", "employee", "summary", "context", "openedAt", "dueAt", "escalated", "delegatedFrom",
        "allowedActions", "batchApprovable", "resolution", "etag",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_200_the_manager_and_HR_of_the_scope_read_the_step_as_the_inbox_shows_it_and_once_decided_who_decided_it_and_when()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, manager) = await ManagerAsync(identity, api, employee, "Roberto Ruiz");
        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        var (_, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site, "Ana Torres");
        var (_, elsewhere) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid(), "Otra Persona");
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, tag) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);
        var opened = await ApprovalInboxTests.StepAsync(identity.Database, correction);

        // The manager reads it with the fields of their inbox for that step, exactly, and its status, when it opened and no resolution; the etag of the
        // inbox is its ETag.
        var item = (await GetAsync(manager, "/api/v1/approvals/inbox")).Body["items"]!.AsArray().ShouldHaveSingleItem()!.AsObject();
        var (status, detail, etag) = await GetAsync(manager, Path(stepId));
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        detail.Select(static field => field.Key).ShouldBe(Fields);
        foreach (var (field, value) in item)
        {
            JsonNode.DeepEquals(detail[field], value).ShouldBeTrue($"{field}: {detail[field]?.ToJsonString()} and {value?.ToJsonString()} in the inbox");
        }

        ((string?)detail["status"], (string?)detail["openedAt"]).ShouldBe(("Pending", Text((DateTime)opened["CreatedAtUtc"]!)));
        detail["resolution"].ShouldBeNull();
        ((string?)detail["employee"]!["displayName"]).ShouldBe("Persona De Prueba", "the name of the record of the worker");
        ((string?)detail["summary"]!["correctionId"]).ShouldBe(correction.ToString());
        (etag, (string?)detail["etag"]).ShouldBe((tag, tag));

        // HR of the site of the worker reads the same; HR of another site, a step that does not exist and the empty UUID are 404, the same answer; the
        // worker, without Approval.Decide, 403.
        var (hrStatus, hrDetail, _) = await GetAsync(hr, Path(stepId));
        hrStatus.ShouldBe(HttpStatusCode.OK, hrDetail.ToJsonString());
        JsonNode.DeepEquals(hrDetail, detail).ShouldBeTrue(hrDetail.ToJsonString());
        await NotFoundAsync(elsewhere, stepId);
        await NotFoundAsync(hr, Guid.CreateVersion7());
        await NotFoundAsync(hr, Guid.Empty);
        (await GetAsync(client, Path(stepId))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // With If-None-Match and its ETag, weak or in a list, 304 without a body and with the same ETag; another tag, 200.
        foreach (var ifNoneMatch in new[] { tag, "W/" + tag, "\"otra\", " + tag })
        {
            var (unchanged, empty, sameTag) = await GetAsync(manager, Path(stepId), ifNoneMatch);
            unchanged.ShouldBe(HttpStatusCode.NotModified, ifNoneMatch);
            empty.ShouldBeEmpty();
            sameTag.ShouldBe(tag);
        }

        (await GetAsync(manager, Path(stepId), "\"AAAAAAAAAAA\"")).Status.ShouldBe(HttpStatusCode.OK);

        // The manager approves it with a comment. HR reads who decided it and when, by the trusted clock, nothing left to do, and a new version; never
        // the comment. The manager reads it as theirs, and their old ETag no longer answers 304.
        clock.Now = Decided;
        (await ApprovalDecisionTests.DecideAsync(manager, stepId, "approve", new JsonObject { ["comment"] = Comment }, Guid.NewGuid(), tag)).Status
            .ShouldBe(HttpStatusCode.OK);
        var decided = ApprovalDecisionTests.EntityTag((byte[])(await ApprovalInboxTests.StepAsync(identity.Database, correction))["RowVersion"]!);
        (status, detail, etag) = await GetAsync(hr, Path(stepId));
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Pick(detail, "status", "allowedActions", "batchApprovable", "etag").ShouldBe(["Approved", "[]", false, decided]);
        etag.ShouldBe(decided);
        decided.ShouldNotBe(tag);
        Same(detail["resolution"]!, new JsonObject { ["at"] = "2027-01-16T03:30:00.000Z", ["by"] = "Roberto Ruiz", ["byYou"] = false, ["withChanges"] = false });
        detail.ToJsonString().ShouldNotContain("cámara");
        JsonNode.DeepEquals(detail["summary"], item["summary"]).ShouldBeTrue("the card is the one the step opened with");
        var (_, mine, _) = await GetAsync(manager, Path(stepId), tag);
        Same(mine["resolution"]!, new JsonObject { ["at"] = "2027-01-16T03:30:00.000Z", ["by"] = "Roberto Ruiz", ["byYou"] = true, ["withChanges"] = false });
    }

    [Fact]
    public async Task RN_205_a_reassigned_step_tells_its_former_manager_and_HR_who_reassigned_it_and_a_cancelled_one_that_nobody_decided_it()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (employee, client) = await WorkerAsync(identity, api);
        var punch = await RiskSignalAdditionTests.PunchAsync(client, Nine);
        var (_, manager) = await ManagerAsync(identity, api, employee, "Roberto Ruiz");
        var (_, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee), "Ana Torres");
        clock.Now = Evening;
        var (correction, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:45:00.000Z"));
        var (stepId, tag) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, correction);

        // HR gives the step of the manager to HR of the scope (part 4d-2): the old one is superseded, decided by nobody.
        clock.Now = Reassigned;
        var body = new JsonObject { ["assignee"] = "HrOfScope", ["reasonCode"] = "ApproverUnavailable" };
        var (reassigned, view, _, _) = await ApprovalReassignTests.ReassignAsync(hr, stepId, body, Guid.NewGuid(), tag);
        reassigned.ShouldBe(HttpStatusCode.OK, view.ToJsonString());
        var newId = Guid.Parse((string)view["stepId"]!);
        var steps = await ApprovalManagerChangeTests.StepsAsync(identity.Database, correction);
        var superseded = Text((DateTime)steps[0]["UpdatedAtUtc"]!);

        // The former manager still reads it, as it waited for them: superseded, nothing to do with it, who reassigned it and when, never why.
        var (status, detail, etag) = await GetAsync(manager, Path(stepId));
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Pick(detail, "status", "allowedActions", "batchApprovable").ShouldBe(["Superseded", "[]", false]);
        Same(detail["resolution"]!, new JsonObject { ["at"] = superseded, ["by"] = "Ana Torres", ["byYou"] = false, ["withChanges"] = false });
        etag.ShouldBe(ApprovalDecisionTests.EntityTag((byte[])steps[0]["RowVersion"]!));
        detail.ToJsonString().ShouldNotContain("ApproverUnavailable");
        var (_, own, _) = await GetAsync(hr, Path(stepId));
        Same(own["resolution"]!, new JsonObject { ["at"] = superseded, ["by"] = "Ana Torres", ["byYou"] = true, ["withChanges"] = false });

        // The new step waits for HR of the scope, who reads it as pending; the manager, whose inbox no longer has it, does not.
        (status, detail, _) = await GetAsync(hr, Path(newId));
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Pick(detail, "status", "allowedActions").ShouldBe(["Pending", """["Approve","ApproveWithChanges","Reject"]"""]);
        detail["resolution"].ShouldBeNull();
        (await ApprovalInboxTests.ItemsAsync(manager)).ShouldBeEmpty();
        await NotFoundAsync(manager, newId);

        // The worker replaces the request: its module cancels the step (CancelApprovalV1), which nobody decided, and opens the step of the new one.
        var (replacement, _) = await CorrectionAcceptanceTests.ProposedAsync(client, CorrectionAcceptanceTests.ChangeTime(employee, punch, "2027-01-15T14:40:00.000Z"));
        var (next, _) = await ApprovalDecisionTests.OpenedAsync(identity.Database, clock, replacement);
        var cancelled = (await ApprovalManagerChangeTests.StepsAsync(identity.Database, correction))[1];
        cancelled["Status"].ShouldBe("Cancelled");
        (status, detail, _) = await GetAsync(hr, Path(newId));
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Pick(detail, "status", "allowedActions").ShouldBe(["Cancelled", "[]"]);
        Same(detail["resolution"]!, new JsonObject { ["at"] = Text((DateTime)cancelled["UpdatedAtUtc"]!), ["by"] = null, ["byYou"] = false, ["withChanges"] = false });
        ((string?)(await GetAsync(manager, Path(next))).Body["status"]).ShouldBe("Pending", "the new request waits for its manager");
    }

    [Fact]
    public async Task SEC_028_the_worker_never_reads_a_step_about_themselves_HR_of_another_site_does_not_and_a_delegate_reads_it_as_their_inbox_shows_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);

        // A person of HR who is also a worker of their site, with a step about their own record: their inbox does not have it, and it does not exist for
        // them (RN-201, A-1: 404, not the 403 of a decision); another person of HR of the site reads it, and HR of another site does not.
        var person = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(person, TestDatabase.TenantA.Value);
        var own = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, person);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, own);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, person, "HrGeneralist", "WorkSite", site);
        using var self = api.CreateClient(await TokenAsync(identity, person));
        var subject = Guid.CreateVersion7();
        var mine = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, own, subject);
        (await ApprovalInboxTests.ItemsAsync(self)).ShouldBeEmpty();
        await NotFoundAsync(self, mine);
        var (_, colleague) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site, "Ana Torres");
        (await GetAsync(colleague, Path(mine))).Status.ShouldBe(HttpStatusCode.OK);
        (await ApprovalInboxTests.ItemsAsync(colleague)).ShouldBe([subject]);
        var (_, elsewhere) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid(), "Otra Persona");
        await NotFoundAsync(elsewhere, mine);

        // A step of a worker given to the delegate of their manager (RN-202): the delegate, a manager of their own team, reads it with whose delegate they
        // are, as their inbox shows it. Whether the manager who delegated reads it is the rule of the inbox as well (SUPUESTO 114).
        var (worker, _) = await WorkerAsync(identity, api);
        var (other, _) = await WorkerAsync(identity, api);
        var (_, boss, bossClient) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var (_, delegateEmployee, delegateClient) = await ApprovalDecisionTests.ManagerAsync(identity, api, other);
        var delegated = Guid.CreateVersion7();
        var step = await DelegatedStepAsync(identity.Database, worker, delegated, delegateEmployee, boss);
        var (status, detail, _) = await GetAsync(delegateClient, Path(step));
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        Pick(detail, "status", "delegatedFrom").ShouldBe(["Pending", boss.ToString()]);
        (await ApprovalInboxTests.ItemsAsync(delegateClient)).ShouldBe([delegated]);
        var bossReads = (await GetAsync(bossClient, Path(step))).Status;
        bossReads.ShouldBe((await ApprovalInboxTests.ItemsAsync(bossClient)).Contains(delegated) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SEC_003_a_step_of_another_tenant_is_not_found_and_an_administrator_of_another_tenant_reads_no_step_of_this_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (employee, _) = await WorkerAsync(identity, api);
        var step = await TestDatabase.AddApprovalStepAsync(identity.Database.ConnectionString, TestDatabase.TenantA, employee, Guid.CreateVersion7());
        var (_, admin) = await PersonAsync(identity, api, "TenantAdmin", "Tenant", scopeId: null, "Ana Torres");
        using var adminB = await AdminOfBAsync(identity, api);
        var (_, hr) = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, employee), "Otra Persona");

        // Control: the administrator of A reads the step of A. The one of B, whose scope is their whole tenant, does not.
        (await GetAsync(admin, Path(step))).Status.ShouldBe(HttpStatusCode.OK);
        await NotFoundAsync(adminB, step);

        // A forged row of tenant B about the same worker: neither the administrator nor HR of A finds it (row-level security and the filter of the context).
        var foreign = await ApprovalManagerChangeTests.ForeignStepAsync(identity.Database, employee);
        await NotFoundAsync(admin, foreign);
        await NotFoundAsync(hr, foreign);
    }

    private static string Path(Guid step) => $"/api/v1/approvals/{step}";

    private static string Text(DateTime utc) => utc.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'", CultureInfo.InvariantCulture);

    private static async Task NotFoundAsync(HttpClient client, Guid step)
    {
        var (status, problem, etag) = await GetAsync(client, Path(step));
        status.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("NotFound");
        etag.ShouldBeNull();
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag)> GetAsync(HttpClient client, string path, string? ifNoneMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString());
    }

    // A person of tenant A with a role and a name of their own, and a client with their token.
    private static async Task<(Guid User, HttpClient Client)> PersonAsync(
        IdentityServer identity, ApiServer api, string role, string scope, Guid? scopeId, string displayName)
    {
        var user = await identity.CreateUserAsync(displayName: displayName);
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, role, scope, scopeId);
        return (user, api.CreateClient(await TokenAsync(identity, user)));
    }

    // A person with a name of their own, hired and named direct manager of the worker from 2026 (D38) by an administrator.
    private static async Task<(Guid Employee, HttpClient Client)> ManagerAsync(IdentityServer identity, ApiServer api, Guid employee, string displayName)
    {
        var (_, admin) = await PersonAsync(identity, api, "TenantAdmin", "Tenant", scopeId: null, "Administración");
        using (admin)
        {
            var boss = await identity.CreateUserAsync(displayName: displayName);
            await identity.AddMembershipAsync(boss, TestDatabase.TenantA.Value);
            var bossEmployee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, boss);
            var (assigned, assignment) = await ReviewPunchTests.PostAsync(
                admin, $"/api/v1/employees/{employee}/manager", new JsonObject { ["managerEmployeeId"] = bossEmployee.ToString(), ["validFrom"] = "2026-01-01" }, Guid.NewGuid());
            assigned.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
            return (bossEmployee, api.CreateClient(await TokenAsync(identity, boss)));
        }
    }

    // An administrator of tenant B, signed in to it.
    private static async Task<HttpClient> AdminOfBAsync(IdentityServer identity, ApiServer api)
    {
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, TestDatabase.TenantB.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantB.Value, admin, "TenantAdmin", "Tenant", null);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(
            browser, IdentityServer.Mobile(), admin, new Dictionary<string, string?> { ["tenant_hint"] = TestDatabase.TenantB.Value.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    // A pending step of a manager, given to their delegate (RN-202): the delegate decides it as its assignee, and the manager is the one who delegated.
    private static async Task<Guid> DelegatedStepAsync(TestDatabase database, Guid employee, Guid subject, Guid delegateEmployee, Guid manager)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalStep (Id, TenantId, SubjectModule, SubjectType, SubjectId, SubjectEmployeeId, RequesterUserId, Level, AssigneeKind,
                AssigneeEmployeeId, DelegatedFromEmployeeId, Status, DueAtUtc, EscalationLevel, SummaryJson)
            VALUES (@id, @tenant, 'TimeTracking', 'PunchCorrection', @subject, @employee, @requester, 1, 'DirectManager', @delegate, @manager, 'Pending',
                '2027-01-18T02:00:00', 0, '{}');
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@subject", subject);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@requester", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@delegate", delegateEmployee);
        command.Parameters.AddWithValue("@manager", manager);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return id;
    }

    private static void Same(JsonNode actual, JsonNode expected) => JsonNode.DeepEquals(actual, expected).ShouldBeTrue(actual.ToJsonString());

    // The fields of a JSON object as plain values: a text, a flag, or the JSON of anything else.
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
