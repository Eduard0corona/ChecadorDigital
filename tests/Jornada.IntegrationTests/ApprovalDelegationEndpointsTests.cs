using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The delegations of approvals through the API (BLK-F2-004 part 4c-1; 07 API-Approvals <c>/approval-delegations</c>, RN-202): a manager delegates their own
/// approvals and HR those of a manager of its scope, never twice for the same kind and day; the list shows each person what they give, receive or reach;
/// the end is conditional (<c>If-Match</c>); each command writes its entry of the audit log with ids and codes, and the delegation reaches the package of
/// access of its two persons (33i-1e-3). Real tokens, roles of <c>org.RoleAssignment</c> and RLS in SQL Server.
/// </summary>
public sealed class ApprovalDelegationEndpointsTests(SqlServerFixture sql)
{
    private const string Path = "/api/v1/approval-delegations";

    // 09:00 of 15 January 2027 in Mexico City, the zone of the work sites of the persons: "today" for the dates of a delegation.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_202_a_manager_delegates_their_approvals_once_per_kind_and_day_and_ends_the_delegation_before_its_last_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (worker, _) = await WorkerAsync(identity, api);
        var (bossUser, boss, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var (_, peer) = await HiredAsync(identity);
        var draft = Draft(peer, "2027-01-15", "2027-01-31", ["Vacation", "LateArrivalPermission", "Vacation"], reassign: true);

        (await SendAsync(manager, HttpMethod.Post, Path, draft, key: null, ifMatch: null)).Status.ShouldBe(HttpStatusCode.PreconditionRequired, "07 §1.4: a creation needs its key");

        var key = Guid.NewGuid();
        var created = await SendAsync(manager, HttpMethod.Post, Path, draft, key, ifMatch: null);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var id = Guid.Parse((string)created.Body["id"]!);
        created.Location.ShouldBe($"{Path}/{id}");
        created.ETag.ShouldBe((string?)created.Body["etag"]);
        ((Guid)created.Body["delegator"]!["id"]!, (string?)created.Body["delegator"]!["displayName"], (Guid)created.Body["delegate"]!["id"]!).ShouldBe((boss, "Persona De Prueba", peer));
        ((string?)created.Body["startDate"], (string?)created.Body["endDate"], (string?)created.Body["status"], (bool)created.Body["reassignPending"]!)
            .ShouldBe(("2027-01-15", "2027-01-31", "Active", true));
        created.Body["subjectKinds"]!.AsArray().Select(static kind => (string?)kind).ShouldBe(["LateArrivalPermission", "Vacation"], "once each, in ordinal order");

        // The same key gives the same delegation again (07 §1.4), and the row is the one of 06: never a default one (SUPUESTO 31), the kinds canonical.
        var again = await SendAsync(manager, HttpMethod.Post, Path, draft, key, ifMatch: null);
        (again.Status, (string?)again.Body["id"]).ShouldBe((HttpStatusCode.Created, id.ToString()));
        var row = await RowAsync(identity.Database, "SELECT * FROM req.ApprovalDelegation WHERE Id = @id;", id);
        ((bool)row["IsDefault"]!, (bool)row["ReassignPending"]!, (string?)row["SubjectKindsJson"], (Guid?)row["CreatedByUserId"], row["UpdatedAtUtc"] is null)
            .ShouldBe((false, true, "[\"LateArrivalPermission\",\"Vacation\"]", bossUser, true));

        // No second delegate for a kind and a day (06: no overlap per delegator and kind); another kind on the same days is another delegation.
        var overlap = await SendAsync(manager, HttpMethod.Post, Path, Draft(peer, "2027-01-31", "2027-02-05", ["Vacation"]), Guid.NewGuid(), ifMatch: null);
        (overlap.Status, (string?)overlap.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "ApprovalDelegationOverlap"), overlap.Body.ToJsonString());
        var overtime = await SendAsync(manager, HttpMethod.Post, Path, Draft(peer, "2027-01-20", "2027-02-05", ["Overtime"]), Guid.NewGuid(), ifMatch: null);
        overtime.Status.ShouldBe(HttpStatusCode.Created, overtime.Body.ToJsonString());

        // The shape of the body, and the first day today or later in the zone of the work site of the manager (SUPUESTO 30).
        await RefusedAsync(manager, Draft(peer, "2027-01-14", "2027-01-20", ["Leave"]), "startDate");
        await RefusedAsync(manager, Draft(boss, "2027-02-01", "2027-02-02", ["Leave"]), "delegateEmployeeId");
        await RefusedAsync(manager, Draft(peer, "2027-02-02", "2027-02-01", ["Leave"]), "endDate");
        await RefusedAsync(manager, Draft(peer, "2027-02-01", "2027-02-02", ["leave"]), "subjectKinds");
        var withDefault = Draft(peer, "2027-02-01", "2027-02-02", ["Leave"]);
        withDefault["isDefault"] = true;
        (await SendAsync(manager, HttpMethod.Post, Path, withDefault, Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.BadRequest, "SUPUESTO 31: no default delegation");

        // The list of the manager: the latest first day first.
        var (listed, page) = await PunchReadTests.GetAsync(manager, Path);
        listed.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        Ids(page).ShouldBe([Guid.Parse((string)overtime.Body["id"]!), id]);

        // The end: with its key (07: K) and conditional (428 without If-Match, 412 with another version), once (409), and the row keeps its dates.
        (await SendAsync(manager, HttpMethod.Post, $"{Path}/{id}/end", null, key: null, ifMatch: created.ETag)).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        var unconditional = await SendAsync(manager, HttpMethod.Post, $"{Path}/{id}/end", null, Guid.NewGuid(), ifMatch: null);
        (unconditional.Status, (string?)unconditional.Body["code"]).ShouldBe((HttpStatusCode.PreconditionRequired, "PreconditionRequired"));
        var stale = await SendAsync(manager, HttpMethod.Post, $"{Path}/{id}/end", null, Guid.NewGuid(), ifMatch: (string?)overtime.Body["etag"]);
        (stale.Status, (string?)stale.Body["code"]).ShouldBe((HttpStatusCode.PreconditionFailed, "ConcurrencyConflict"));
        var ended = await SendAsync(manager, HttpMethod.Post, $"{Path}/{id}/end", null, Guid.NewGuid(), ifMatch: created.ETag);
        ended.Status.ShouldBe(HttpStatusCode.OK, ended.Body.ToJsonString());
        ((string?)ended.Body["status"], (string?)ended.Body["endDate"]).ShouldBe(("Ended", "2027-01-31"));
        ended.ETag.ShouldNotBe(created.ETag);
        var twice = await SendAsync(manager, HttpMethod.Post, $"{Path}/{id}/end", null, Guid.NewGuid(), ifMatch: ended.ETag);
        (twice.Status, (string?)twice.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        row = await RowAsync(identity.Database, "SELECT * FROM req.ApprovalDelegation WHERE Id = @id;", id);
        ((string?)row["Status"], (Guid?)row["UpdatedByUserId"], row["UpdatedAtUtc"] is DateTime).ShouldBe(("Ended", bossUser, true));

        // An ended delegation no longer collides.
        (await SendAsync(manager, HttpMethod.Post, Path, Draft(peer, "2027-01-31", "2027-02-05", ["Vacation"]), Guid.NewGuid(), ifMatch: null)).Status
            .ShouldBe(HttpStatusCode.Created);

        // The audit log: one entry per command, with ids, dates and codes only (SUPUESTO 34).
        var audit = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static entry => entry.EntityType == "ApprovalDelegation").ToList();
        audit.Select(static entry => entry.Action).ShouldBe(["ApprovalDelegationCreated", "ApprovalDelegationCreated", "ApprovalDelegationEnded", "ApprovalDelegationCreated"]);
        audit.ShouldAllBe(entry => entry.ActorUserId == bossUser);
        var first = audit[0];
        first.EntityId.ShouldBe(id.ToString());
        var scope = JsonNode.Parse(first.ScopeJson!)!.AsObject();
        ((string?)scope["delegatorEmployeeId"], (string?)scope["delegateEmployeeId"], scope.Count).ShouldBe((boss.ToString(), peer.ToString(), 2));
        first.ChangesJson!.ShouldContain("\"LateArrivalPermission\"");
        audit.ShouldAllBe(static entry => !(entry.ScopeJson + entry.ChangesJson).Contains("Persona", StringComparison.Ordinal), "never a name");
    }

    [Fact]
    public async Task SEC_028_HR_delegates_for_a_manager_of_its_scope_and_nobody_else_reaches_or_ends_the_delegation()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (worker, workerClient) = await WorkerAsync(identity, api);
        var (_, boss, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var (otherWorker, _) = await WorkerAsync(identity, api);
        var (_, otherBoss, otherManager) = await ApprovalDecisionTests.ManagerAsync(identity, api, otherWorker);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, boss));
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());

        // HR of the work site of the manager, on their behalf, to the other manager.
        var draft = Draft(otherBoss, "2027-01-18", "2027-01-22", ["Vacation"], delegator: boss);
        var created = await SendAsync(hr, HttpMethod.Post, Path, draft, Guid.NewGuid(), ifMatch: null);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var id = Guid.Parse((string)created.Body["id"]!);
        Ids((await PunchReadTests.GetAsync(hr, Path)).Body).ShouldBe([id]);

        // HR of another work site and another manager: the manager is out of their reach (404), they do not list it and they do not end it.
        (await SendAsync(elsewhere, HttpMethod.Post, Path, Draft(otherBoss, "2027-02-01", "2027-02-02", ["Leave"], delegator: boss), Guid.NewGuid(), null)).Status
            .ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(otherManager, HttpMethod.Post, Path, Draft(otherBoss, "2027-02-01", "2027-02-02", ["Leave"], delegator: boss), Guid.NewGuid(), null)).Status
            .ShouldBe(HttpStatusCode.NotFound);
        Ids((await PunchReadTests.GetAsync(elsewhere, Path)).Body).ShouldBeEmpty();
        (await SendAsync(elsewhere, HttpMethod.Post, $"{Path}/{id}/end", null, Guid.NewGuid(), created.ETag)).Status.ShouldBe(HttpStatusCode.NotFound);

        // The delegate sees what they receive, but does not end it: only the manager or HR of the scope does (404, the same answer).
        Ids((await PunchReadTests.GetAsync(otherManager, Path)).Body).ShouldBe([id]);
        (await SendAsync(otherManager, HttpMethod.Post, $"{Path}/{id}/end", null, Guid.NewGuid(), created.ETag)).Status.ShouldBe(HttpStatusCode.NotFound);

        // A worker without the permission: 403, whatever the body (the UI is never the barrier).
        (await SendAsync(workerClient, HttpMethod.Post, Path, Draft(otherBoss, "2027-02-01", "2027-02-02", ["Leave"]), Guid.NewGuid(), null)).Status
            .ShouldBe(HttpStatusCode.Forbidden);
        (await PunchReadTests.GetAsync(workerClient, Path)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // A person that does not exist is 404; one without a labour relation in force (hired next year), 409.
        (await SendAsync(hr, HttpMethod.Post, Path, Draft(Guid.NewGuid(), "2027-02-01", "2027-02-02", ["Leave"], delegator: boss), Guid.NewGuid(), null)).Status
            .ShouldBe(HttpStatusCode.NotFound);
        var (_, future) = await HiredAsync(identity, hired: "2028-01-01");
        var notYet = await SendAsync(hr, HttpMethod.Post, Path, Draft(future, "2027-02-01", "2027-02-02", ["Leave"], delegator: boss), Guid.NewGuid(), null);
        (notYet.Status, (string?)notYet.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));

        // HR ends it.
        (await SendAsync(hr, HttpMethod.Post, $"{Path}/{id}/end", null, Guid.NewGuid(), created.ETag)).Status.ShouldBe(HttpStatusCode.OK);
        (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static entry => entry.EntityType == "ApprovalDelegation").ShouldBe(2);
    }

    [Fact]
    public async Task SEC_003_the_administrator_of_tenant_A_neither_lists_nor_ends_nor_names_anything_of_tenant_B()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var admin = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(admin, TestDatabase.TenantA.Value);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, admin, "TenantAdmin", "Tenant", null);
        using var client = api.CreateClient(await TokenAsync(identity, admin));
        var (_, a1) = await HiredAsync(identity);
        var (_, a2) = await HiredAsync(identity);

        // Two persons and a delegation of tenant B.
        var b1 = await HiredAsync(identity, TestDatabase.TenantB);
        var b2 = await HiredAsync(identity, TestDatabase.TenantB);
        var inB = Guid.CreateVersion7();
        await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantB))
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO req.ApprovalDelegation (Id, TenantId, DelegatorEmployeeId, DelegateEmployeeId, StartDate, EndDate, SubjectKindsJson, ReassignPending, IsDefault, Status)
                VALUES (@id, @tenant, @delegator, @delegate, '2027-01-20', '2027-01-25', N'["Vacation"]', 0, 0, 'Active');
                """;
            command.Parameters.AddWithValue("@id", inB);
            command.Parameters.AddWithValue("@tenant", TestDatabase.TenantB.Value);
            command.Parameters.AddWithValue("@delegator", b1.Employee);
            command.Parameters.AddWithValue("@delegate", b2.Employee);
            await command.ExecuteNonQueryAsync(Token);
        }

        var created = await SendAsync(client, HttpMethod.Post, Path, Draft(a2, "2027-01-20", "2027-01-25", ["Vacation"], delegator: a1), Guid.NewGuid(), null);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        Ids((await PunchReadTests.GetAsync(client, Path)).Body).ShouldBe([Guid.Parse((string)created.Body["id"]!)], "the whole tenant A, nothing of B");
        (await SendAsync(client, HttpMethod.Post, $"{Path}/{inB}/end", null, Guid.NewGuid(), created.ETag)).Status.ShouldBe(HttpStatusCode.NotFound);
        foreach (var (delegator, @delegate) in new[] { (b1.Employee, a2), (a1, b2.Employee), (b1.Employee, b2.Employee) })
        {
            (await SendAsync(client, HttpMethod.Post, Path, Draft(@delegate, "2027-03-01", "2027-03-02", ["Leave"], delegator: delegator), Guid.NewGuid(), null)).Status
                .ShouldBe(HttpStatusCode.NotFound);
        }

        await using var inTenantB = await identity.Database.OpenAsync(TestDatabase.TenantB);
        await using var count = inTenantB.CreateCommand();
        count.CommandText = "SELECT CONCAT(COUNT(*), N'/', MAX(CASE WHEN Id = @id THEN Status END)) FROM req.ApprovalDelegation;";
        count.Parameters.AddWithValue("@id", inB);
        (await count.ExecuteScalarAsync(Token)).ShouldBe("1/Active", "the delegation of tenant B is as it was, and the only one there");
    }

    [Fact]
    public async Task RN_202_two_overlapping_delegations_sent_at_once_give_one_delegation_and_one_conflict()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (worker, _) = await WorkerAsync(identity, api);
        var (_, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var (_, peer) = await HiredAsync(identity);
        var (_, other) = await HiredAsync(identity);

        var answers = await Task.WhenAll(
            SendAsync(manager, HttpMethod.Post, Path, Draft(peer, "2027-02-01", "2027-02-10", ["Vacation"]), Guid.NewGuid(), null),
            SendAsync(manager, HttpMethod.Post, Path, Draft(other, "2027-02-05", "2027-02-15", ["Vacation", "Leave"]), Guid.NewGuid(), null));

        answers.Select(static answer => answer.Status).ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], ignoreOrder: true);
        Ids((await PunchReadTests.GetAsync(manager, Path)).Body).Count.ShouldBe(1);
    }

    [Fact]
    public async Task D56_the_access_package_of_the_manager_and_of_the_delegate_carries_the_delegation_created_through_the_API()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (worker, _) = await WorkerAsync(identity, api);
        var (bossUser, boss, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var (_, peer) = await HiredAsync(identity);
        var created = await SendAsync(manager, HttpMethod.Post, Path, Draft(peer, "2027-01-18", "2027-01-22", ["Vacation"]), Guid.NewGuid(), null);
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var id = (string)created.Body["id"]!;

        var gave = await DeliveredAsync(api, boss);
        var received = await DeliveredAsync(api, peer);

        gave.Select(static record => record.Id).ShouldBe([id]);
        ((string?)gave[0].Fields["role"].Written, (string?)gave[0].Fields["counterpartEmployeeId"].Written, (string?)gave[0].Fields["createdByUserId"].Written)
            .ShouldBe(("Delegator", peer.ToString(), bossUser.ToString()));
        received.Select(static record => record.Id).ShouldBe([id]);
        ((string?)received[0].Fields["role"].Written, (string?)received[0].Fields["counterpartEmployeeId"].Written, (bool?)received[0].Fields["createdByWithheld"].Written)
            .ShouldBe(("Delegate", boss.ToString(), true), "who created it is the manager, withheld from the delegate");
    }

    // What the handler of req.ApprovalDelegation of 33i-1e-3 delivers to the package of access of the person, inside the API host, under tenant A.
    private static async Task<List<PersonalDataRecord>> DeliveredAsync(ApiServer api, Guid employee)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetServices<IPersonalDataHandler>()
            .Single(static handler => handler.Category == DataCategory.Requests && handler.Store.Name == "req.ApprovalDelegation");
        var holds = new LegalHoldFilter(scope.ServiceProvider.GetRequiredService<ILegalHoldQueries>(), TestDatabase.TenantA, DataCategory.Requests, NullLogger.Instance);
        var delivery = new Delivery();
        var context = new PersonalDataContext(TestDatabase.TenantA, Guid.CreateVersion7(), PersonalDataSubject.Of(EmployeeId.From(employee)), false, holds);
        var result = await scope.ServiceProvider.GetRequiredService<Jornada.Application.IUnitOfWork>()
            .ExecuteInTransactionAsync<PersonalDataResult>(async _ => await handler.DeliverAsync(context, delivery, Token), Token);
        result.Value.Applies.ShouldBeTrue();
        return delivery.Records;
    }

    [Fact]
    public async Task RN_202_the_first_day_is_today_or_later_in_the_zone_of_the_work_site_of_the_manager_and_not_in_utc()
    {
        // 21:00 of 15 January 2027 in Mexico City, already the 16th in UTC: the 15th is still today for the manager, and the 14th is past.
        var clock = new FieldEncryptionTests.MutableClock(Instant.FromUtc(2027, 1, 16, 3, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (worker, _) = await WorkerAsync(identity, api);
        var (_, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var (_, peer) = await HiredAsync(identity);

        var tonight = await SendAsync(manager, HttpMethod.Post, Path, Draft(peer, "2027-01-15", "2027-01-15", ["Vacation"]), Guid.NewGuid(), ifMatch: null);
        tonight.Status.ShouldBe(HttpStatusCode.Created, tonight.Body.ToJsonString());
        await RefusedAsync(manager, Draft(peer, "2027-01-14", "2027-01-20", ["Leave"]), "startDate");

        // 23:30 of 14 January in Mexico City, already the 15th in UTC: the 14th is still today.
        clock.Now = Instant.FromUtc(2027, 1, 15, 5, 30);
        var beforeMidnight = await SendAsync(manager, HttpMethod.Post, Path, Draft(peer, "2027-01-14", "2027-01-14", ["Leave"]), Guid.NewGuid(), ifMatch: null);
        beforeMidnight.Status.ShouldBe(HttpStatusCode.Created, beforeMidnight.Body.ToJsonString());
        await RefusedAsync(manager, Draft(peer, "2027-01-13", "2027-01-20", ["Overtime"]), "startDate");
    }

    private static Task<ApiServer> StartAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(Nine))));

    // A person hired in a tenant (a labour relation and an adscription in Mexico City from 2000, or from the given day), without any role.
    private static async Task<(Guid User, Guid Employee)> HiredAsync(IdentityServer identity, TenantId? tenant = null, string? hired = null)
    {
        var where = (tenant ?? TestDatabase.TenantA).Value;
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, where);
        return (user, await ApiServer.HireAsync(identity.Database, where, user, hired));
    }

    private static JsonObject Draft(Guid @delegate, string start, string end, string[] kinds, Guid? delegator = null, bool reassign = false)
    {
        var draft = new JsonObject
        {
            ["delegateEmployeeId"] = @delegate.ToString(),
            ["startDate"] = start,
            ["endDate"] = end,
            ["subjectKinds"] = new JsonArray([.. kinds.Select(static kind => JsonValue.Create(kind))]),
            ["reassignPending"] = reassign,
        };
        if (delegator is { } manager)
        {
            draft["delegatorEmployeeId"] = manager.ToString();
        }

        return draft;
    }

    private static List<Guid> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!))];

    private static async Task RefusedAsync(HttpClient client, JsonObject draft, string field)
    {
        var (status, problem, _, _) = await SendAsync(client, HttpMethod.Post, Path, draft, Guid.NewGuid(), ifMatch: null);
        status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Location)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body, Guid? key, string? ifMatch)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        }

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
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString(), response.Headers.Location?.OriginalString);
    }

    private sealed class Delivery : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Records { get; } = [];

        public void Write(PersonalDataRecord record) => Records.Add(record);
    }
}
