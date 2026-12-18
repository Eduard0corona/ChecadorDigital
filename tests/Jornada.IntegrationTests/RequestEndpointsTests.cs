using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reads of API-Requests through the API (BLK-F2-004 part 4e-2a; 07 <c>GET /me/requests · GET /requests · GET /requests/{requestId}</c>): each person
/// lists the requests of the workers their scope for <c>Request.View</c> reaches, the latest effect first, with the filters of 07 and a cursor; the detail
/// shows the timeline to whoever reaches the worker and does not exist for anyone else, nor for another tenant. Real tokens, roles of
/// <c>org.RoleAssignment</c> and RLS in SQL Server; the requests and their events are rows written by SQL under their <c>CHECK</c> (nothing writes them yet).
/// </summary>
public sealed class RequestEndpointsTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_028_each_person_lists_the_requests_of_their_scope_the_latest_effect_first_with_the_filters_and_the_cursor_of_07()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (workerUser, worker, workerClient) = await PersonAsync(identity, api, "Ana");
        var (_, other, otherClient) = await PersonAsync(identity, api, "Beto");
        var (_, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, worker));
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        using var nobody = api.CreateClient(await TokenAsync(identity, await MemberAsync(identity, "Sin rol")));

        var vacation = await RequestAsync(identity.Database, TestDatabase.TenantA, worker, workerUser, "Vacation", "Pending", "2027-03-01", "2027-03-05");
        var leave = await RequestAsync(identity.Database, TestDatabase.TenantA, worker, workerUser, "Leave", "Approved", "2027-02-10", "2027-02-12");
        var late = await RequestAsync(identity.Database, TestDatabase.TenantA, worker, workerUser, "LateArrivalPermission", "Cancelled", "2027-03-10", "2027-03-10");
        var others = await RequestAsync(identity.Database, TestDatabase.TenantA, other, workerUser, "Vacation", "Pending", "2027-03-03", "2027-03-04");
        var elsewhere = await RequestAsync(identity.Database, TestDatabase.TenantB, worker, workerUser, "Vacation", "Pending", "2027-03-02", "2027-03-02");

        // The worker: their own, the latest effect first, in both lists (S); another worker is outside their scope (404, as one that does not exist).
        var (status, page) = await PunchReadTests.GetAsync(workerClient, "/api/v1/me/requests");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        Ids(page).ShouldBe([late, vacation, leave]);
        var item = page["items"]![1]!.AsObject();
        ((string?)item["type"], (Guid)item["employee"]!["id"]!, (string?)item["employee"]!["displayName"], (string?)item["origin"], (string?)item["status"])
            .ShouldBe(("Vacation", worker, "Persona De Prueba", "Employee", "Pending"));
        ((string?)item["effectiveFrom"], (string?)item["effectiveTo"], (int)item["currentLevel"]!, item["resolvedAt"] is null).ShouldBe(("2027-03-01", "2027-03-05", 1, true));
        ((string?)item["etag"]).ShouldStartWith("\"");
        item.ContainsKey("reasonCode").ShouldBeFalse("the reason is in the detail only");
        Ids((await PunchReadTests.GetAsync(workerClient, "/api/v1/requests")).Body).ShouldBe([late, vacation, leave]);
        (await PunchReadTests.GetAsync(workerClient, $"/api/v1/requests?employeeId={other}")).Status.ShouldBe(HttpStatusCode.NotFound);
        Ids((await PunchReadTests.GetAsync(otherClient, "/api/v1/me/requests")).Body).ShouldBe([others]);

        // The manager reaches their team, and HR its work site: the worker's requests, never the other worker's.
        Ids((await PunchReadTests.GetAsync(manager, "/api/v1/requests")).Body).ShouldBe([late, vacation, leave]);
        Ids((await PunchReadTests.GetAsync(manager, $"/api/v1/requests?employeeId={worker}")).Body).ShouldBe([late, vacation, leave]);
        (await PunchReadTests.GetAsync(manager, $"/api/v1/requests?employeeId={other}")).Status.ShouldBe(HttpStatusCode.NotFound);
        Ids((await PunchReadTests.GetAsync(manager, "/api/v1/me/requests")).Body).ShouldBeEmpty("the manager has none of their own");
        Ids((await PunchReadTests.GetAsync(hr, "/api/v1/requests")).Body).ShouldBe([late, vacation, leave]);
        (await PunchReadTests.GetAsync(hr, $"/api/v1/requests?employeeId={other}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await PunchReadTests.GetAsync(nobody, "/api/v1/requests")).Status.ShouldBe(HttpStatusCode.Forbidden, "no Request.View");

        // The administrator: the whole tenant, never tenant B (RLS and the filter of the tenant), and a worker that does not exist is 404.
        Ids((await PunchReadTests.GetAsync(admin, "/api/v1/requests")).Body).ShouldBe([late, others, vacation, leave]);
        Ids((await PunchReadTests.GetAsync(admin, "/api/v1/requests?type=Vacation")).Body).ShouldBe([others, vacation]);
        Ids((await PunchReadTests.GetAsync(admin, "/api/v1/requests?status=Approved&status=Cancelled")).Body).ShouldBe([late, leave]);
        Ids((await PunchReadTests.GetAsync(admin, "/api/v1/requests?from=2027-03-05&to=2027-03-09")).Body).ShouldBe([vacation], "SUPUESTO 74: its days of effect meet the range");
        Ids((await PunchReadTests.GetAsync(admin, "/api/v1/requests?from=2027-03-04&to=2027-03-04")).Body).ShouldBe([others, vacation]);
        Ids((await PunchReadTests.GetAsync(admin, "/api/v1/requests?to=2027-02-28")).Body).ShouldBe([leave]);
        Ids((await PunchReadTests.GetAsync(admin, $"/api/v1/requests?employeeId={worker}&type=Leave&type=Vacation&status=Pending")).Body).ShouldBe([vacation]);
        (await PunchReadTests.GetAsync(admin, $"/api/v1/requests?employeeId={Guid.NewGuid()}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // Pages of one with the cursor, which goes with its filters: changing them, or taking it to the other list, is 400 (07 §1.5).
        List<Guid> walked = [];
        string? cursor = null;
        do
        {
            var path = "/api/v1/requests?type=Vacation&type=Leave&type=LateArrivalPermission&limit=1" + (cursor is null ? string.Empty : $"&cursor={cursor}");
            var (paged, body) = await PunchReadTests.GetAsync(admin, path);
            paged.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
            walked.AddRange(Ids(body));
            cursor = (string?)body["nextCursor"];
        }
        while (cursor is not null && walked.Count < 10);
        walked.ShouldBe([late, others, vacation, leave]);
        var (_, first) = await PunchReadTests.GetAsync(admin, "/api/v1/requests?limit=2");
        var next = (string)first["nextCursor"]!;
        Ids((await PunchReadTests.GetAsync(admin, $"/api/v1/requests?limit=2&cursor={next}")).Body).ShouldBe([vacation, leave]);
        await RefusedAsync(admin, $"/api/v1/requests?limit=2&status=Pending&cursor={next}", "cursor");
        await RefusedAsync(workerClient, $"/api/v1/me/requests?limit=2&cursor={next}", "cursor");
        await RefusedAsync(admin, "/api/v1/requests?type=vacation", "type");
        await RefusedAsync(admin, $"/api/v1/requests?employeeId={Guid.Empty}", "employeeId");
        await RefusedAsync(admin, "/api/v1/requests?status=Open", "status");
        await RefusedAsync(admin, "/api/v1/requests?from=2027-03-02&to=2027-03-01", "to");
        await RefusedAsync(admin, "/api/v1/requests?from=0000-01-01", "from");
        await RefusedAsync(workerClient, "/api/v1/me/requests?limit=201", "limit");

        // The request of tenant B does not exist for tenant A, not even by its id.
        (await PunchReadTests.GetAsync(admin, $"/api/v1/requests/{elsewhere}")).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SEC_003_the_detail_shows_the_timeline_by_names_to_whoever_reaches_the_worker_and_does_not_exist_for_anyone_else()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (workerUser, worker, workerClient) = await PersonAsync(identity, api, "Ana");
        var (_, _, otherClient) = await PersonAsync(identity, api, "Beto");
        var (bossUser, boss, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var hrUser = await MemberAsync(identity, "Rosa de RH");
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, hrUser, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, worker));
        using var hr = api.CreateClient(await TokenAsync(identity, hrUser));
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        var delegateUser = await MemberAsync(identity, "Luis");

        // HR submitted it for the worker; the manager approved level 1, and Luis, by delegation of the manager, level 2.
        var id = await RequestAsync(identity.Database, TestDatabase.TenantA, worker, hrUser, "Vacation", "Approved", "2027-03-01", "2027-03-05", origin: "Hr", reason: "Family");
        await EventAsync(identity.Database, id, "Submitted", null, "Pending", level: null, hrUser, onBehalfOf: workerUser, delegatedFrom: null, "2027-02-20T15:00:00.000");
        await EventAsync(identity.Database, id, "LevelApproved", "Pending", "Pending", level: 1, bossUser, onBehalfOf: null, delegatedFrom: null, "2027-02-20T16:00:00.000");
        await EventAsync(identity.Database, id, "Approved", "Pending", "Approved", level: 2, delegateUser, onBehalfOf: null, delegatedFrom: boss, "2027-02-21T17:02:00.000");

        var (status, detail, etag) = await DetailAsync(workerClient, id);
        status.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        ((Guid)detail["id"]!, (string?)detail["type"], (string?)detail["origin"], (string?)detail["requestedBy"], (string?)detail["status"])
            .ShouldBe((id, "Vacation", "Hr", "Rosa de RH", "Approved"));
        detail.ContainsKey("reasonCode").ShouldBeFalse("SUPUESTO 76: the reason arrives with the subtype that defines its catalog and who sees it");
        ((Guid)detail["employee"]!["id"]!, (string?)detail["employee"]!["displayName"]).ShouldBe((worker, "Persona De Prueba"));
        etag.ShouldBe((string?)detail["etag"], "07 §1.6: the ETag of the resource");
        var timeline = detail["timeline"]!.AsArray().Select(static step => step!.AsObject()).ToList();
        timeline.Select(static step => (string?)step["eventType"]).ShouldBe(["Submitted", "LevelApproved", "Approved"], "the oldest first");
        ((string?)timeline[0]["fromStatus"], (string?)timeline[0]["toStatus"], (string?)timeline[0]["actor"], (string?)timeline[0]["onBehalfOf"], timeline[0]["level"] is null)
            .ShouldBe((null, "Pending", "Rosa de RH", "Ana", true));
        ((int)timeline[1]["level"]!, (string?)timeline[1]["actor"], timeline[1]["delegatedFrom"] is null).ShouldBe((1, "Persona de prueba", true));
        ((int)timeline[2]["level"]!, (string?)timeline[2]["actor"], (string?)timeline[2]["recordedAt"], (string?)timeline[2]["actorKind"])
            .ShouldBe((2, "Luis", "2027-02-21T17:02:00.000Z", "User"));
        ((Guid)timeline[2]["delegatedFrom"]!["id"]!, (string?)timeline[2]["delegatedFrom"]!["displayName"]).ShouldBe((boss, "Persona De Prueba"));
        timeline[2].ContainsKey("payloadJson").ShouldBeFalse();

        // Whoever reaches the worker with Request.View sees it; anyone else, and an id that does not exist, get the same 404 (07 §2.3).
        (await DetailAsync(manager, id)).Status.ShouldBe(HttpStatusCode.OK);
        (await DetailAsync(hr, id)).Status.ShouldBe(HttpStatusCode.OK);
        (await DetailAsync(otherClient, id)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await DetailAsync(elsewhere, id)).Status.ShouldBe(HttpStatusCode.NotFound);
        var missing = await DetailAsync(workerClient, Guid.NewGuid());
        (missing.Status, (string?)missing.Body["code"]).ShouldBe((HttpStatusCode.NotFound, "NotFound"));

        // A request without events (nothing wrote them yet) has an empty timeline.
        var bare = await RequestAsync(identity.Database, TestDatabase.TenantA, worker, workerUser, "HourlyLeave", "Pending", "2027-04-01", "2027-04-01");
        (await DetailAsync(workerClient, bare)).Body["timeline"]!.AsArray().ShouldBeEmpty();
    }

    // A member of tenant A with the given name and without any role.
    private static async Task<Guid> MemberAsync(IdentityServer identity, string name)
    {
        var user = await identity.CreateUserAsync(displayName: name);
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        return user;
    }

    // A worker of tenant A with the given name: hired in a work site of their own, with the role Employee over their own records.
    private static async Task<(Guid User, Guid Employee, HttpClient Client)> PersonAsync(IdentityServer identity, ApiServer api, string name)
    {
        var user = await MemberAsync(identity, name);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user);
        return (user, employee, api.CreateClient(await TokenAsync(identity, user)));
    }

    /// <summary>A request of a worker, as 06 ENT-Request and its <c>CHECK</c> take it (resolved when its status is), in the given tenant.</summary>
    internal static async Task<Guid> RequestAsync(
        TestDatabase database,
        TenantId tenant,
        Guid employee,
        Guid requester,
        string type,
        string status,
        string from,
        string to,
        string origin = "Employee",
        string? reason = null)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.Request (Id, TenantId, RequestType, EmployeeId, RequesterUserId, Origin, Status, EffectiveFrom, EffectiveTo, SubmittedAtUtc,
                ResolvedAtUtc, ExpiresAtUtc, CurrentLevel, RouteSnapshotJson, ReasonCode)
            VALUES (@id, @tenant, @type, @employee, @requester, @origin, @status, @from, @to, '2027-02-20T15:00:00',
                CASE WHEN @status = 'Pending' THEN NULL ELSE '2027-02-21T17:02:00' END, NULL, CASE WHEN @status = 'Pending' THEN 1 ELSE 0 END, N'[]', @reason);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@type", type);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@requester", requester);
        command.Parameters.AddWithValue("@origin", origin);
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@from", from);
        command.Parameters.AddWithValue("@to", to);
        command.Parameters.AddWithValue("@reason", (object?)reason ?? DBNull.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return id;
    }

    /// <summary>An event of a request of tenant A, by a person, as 06 ENT-RequestEvent and its <c>CHECK</c> take it.</summary>
    private static async Task EventAsync(
        TestDatabase database, Guid request, string type, string? from, string to, int? level, Guid actor, Guid? onBehalfOf, Guid? delegatedFrom, string recordedAt)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.RequestEvent (Id, TenantId, RequestId, EventType, FromStatus, ToStatus, Level, DelegatedFromEmployeeId, RecordedAtUtc, ActorUserId,
                ActorKind, OnBehalfOfUserId)
            VALUES (@id, @tenant, @request, @type, @from, @to, @level, @delegatedFrom, @recordedAt, @actor, 'User', @onBehalfOf);
            """;
        command.Parameters.AddWithValue("@id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@request", request);
        command.Parameters.AddWithValue("@type", type);
        command.Parameters.AddWithValue("@from", (object?)from ?? DBNull.Value);
        command.Parameters.AddWithValue("@to", to);
        command.Parameters.AddWithValue("@level", (object?)level ?? DBNull.Value);
        command.Parameters.AddWithValue("@delegatedFrom", (object?)delegatedFrom ?? DBNull.Value);
        command.Parameters.AddWithValue("@recordedAt", recordedAt);
        command.Parameters.AddWithValue("@actor", actor);
        command.Parameters.AddWithValue("@onBehalfOf", (object?)onBehalfOf ?? DBNull.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static List<Guid> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["id"]!))];

    private static async Task RefusedAsync(HttpClient client, string path, string field)
    {
        var (status, problem) = await PunchReadTests.GetAsync(client, path);
        status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag)> DetailAsync(HttpClient client, Guid request)
    {
        using var response = await client.GetAsync(new Uri($"/api/v1/requests/{request}", UriKind.Relative), Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString());
    }
}
