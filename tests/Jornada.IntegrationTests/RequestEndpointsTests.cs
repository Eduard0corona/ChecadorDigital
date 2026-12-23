using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// API-Requests through the API. The reads (BLK-F2-004 part 4e-2a; 07 <c>GET /me/requests · GET /requests · GET /requests/{requestId}</c>): each person
/// lists the requests of the workers their scope for <c>Request.View</c> reaches, the latest effect first, with the filters of 07 and a cursor; the detail
/// shows the timeline to whoever reaches the worker and does not exist for anyone else, nor for another tenant. The cancellation and the revocation (part
/// 4e-2b; <c>POST /requests/{requestId}/cancel</c> and <c>/revoke</c>): conditional (<c>If-Match</c>) and idempotent, within the scope of their permission,
/// as the machine of 03 §10 admits, with their event, their projection and their entry of the audit log. Real tokens, roles of <c>org.RoleAssignment</c> and
/// RLS in SQL Server; the requests are rows written by SQL under their <c>CHECK</c> (no subtype submits them yet).
/// </summary>
public sealed class RequestEndpointsTests(SqlServerFixture sql)
{
    // 09:00 of 1 March 2027 in Mexico City, the zone of the work sites of the persons: "today" for the start of a permission.
    private static readonly Instant Nine = Instant.FromUtc(2027, 3, 1, 15, 0);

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
        Ids((await PunchReadTests.GetAsync(admin, "/api/v1/requests?from=2027-03-10&to=2027-03-10")).Body).ShouldBe([late], "SUPUESTO 74: to is inclusive, and the request that starts that day is in");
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
        var (_, tail) = await PunchReadTests.GetAsync(admin, $"/api/v1/requests?limit=2&cursor={next}");
        Ids(tail).ShouldBe([vacation, leave]);
        tail["nextCursor"].ShouldBeNull("07 §1.5: the last page closes the list, without one more empty page");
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

    [Fact]
    public async Task The_cursor_walks_the_requests_of_one_same_first_day_in_the_order_SQL_Server_gives_their_ids_without_losing_or_repeating_any()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (workerUser, worker, _) = await PersonAsync(identity, api, "Ana");
        var (_, other, _) = await PersonAsync(identity, api, "Beto");
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        // Four requests of one same first day, of two workers, between one that starts later and one that starts earlier: only the id breaks the tie
        // (the keyset of ListRequests). Their first field grows while their last six bytes shrink, so .NET sorts them one way and SQL Server, which
        // compares a uniqueidentifier by its last bytes first, the other.
        var middle = Guid.NewGuid().ToString("N")[8..20];
        Guid Tied(int n) => Guid.ParseExact($"{n:x8}{middle}{5 - n:x12}", "N");
        var later = await RequestAsync(identity.Database, TestDatabase.TenantA, worker, workerUser, "Vacation", "Pending", "2027-03-10", "2027-03-10");
        Guid[] tied =
        [
            await RequestAsync(identity.Database, TestDatabase.TenantA, worker, workerUser, "Vacation", "Pending", "2027-03-05", "2027-03-05", id: Tied(3)),
            await RequestAsync(identity.Database, TestDatabase.TenantA, other, workerUser, "Leave", "Approved", "2027-03-05", "2027-03-06", id: Tied(1)),
            await RequestAsync(identity.Database, TestDatabase.TenantA, worker, workerUser, "LateArrivalPermission", "Cancelled", "2027-03-05", "2027-03-05", id: Tied(4)),
            await RequestAsync(identity.Database, TestDatabase.TenantA, other, workerUser, "Vacation", "Pending", "2027-03-05", "2027-03-07", id: Tied(2)),
        ];
        var earlier = await RequestAsync(identity.Database, TestDatabase.TenantA, other, workerUser, "Vacation", "Pending", "2027-03-01", "2027-03-02");

        // The order of SQL Server itself over those rows (the database is this test's own): the tie in the opposite order of .NET.
        var expected = await SqlOrderAsync(identity.Database);
        expected.ShouldBe([later, Tied(1), Tied(2), Tied(3), Tied(4), earlier]);
        tied.OrderDescending().ToList().ShouldBe([Tied(4), Tied(3), Tied(2), Tied(1)], "the order of .NET is the opposite one");

        // Pages of one with the cursor until it ends: each request once, in that order.
        List<Guid> walked = [];
        string? cursor = null;
        do
        {
            var (status, page) = await PunchReadTests.GetAsync(admin, "/api/v1/requests?limit=1" + (cursor is null ? string.Empty : $"&cursor={cursor}"));
            status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
            Ids(page).Count.ShouldBe(1, page.ToJsonString());
            walked.AddRange(Ids(page));
            cursor = (string?)page["nextCursor"];
        }
        while (cursor is not null && walked.Count <= expected.Count);

        walked.ShouldBeUnique();
        walked.ShouldBe(expected);
    }

    [Fact]
    public async Task SEC_028_the_worker_and_HR_of_the_scope_cancel_as_the_machine_admits_with_If_Match_and_Idempotency_Key_and_nobody_else_reaches_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (workerUser, worker, workerClient) = await PersonAsync(identity, api, "Ana");
        var (_, _, otherClient) = await PersonAsync(identity, api, "Beto");
        var (_, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var hrUser = await MemberAsync(identity, "Rosa de RH");
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, hrUser, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, worker));
        using var hr = api.CreateClient(await TokenAsync(identity, hrUser));
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        var db = identity.Database;
        var pending = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "Vacation", "Pending", "2027-03-10", "2027-03-12");
        var pendingForHr = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "Leave", "Pending", "2027-03-15", "2027-03-15");
        var tomorrow = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "LateArrivalPermission", "Approved", "2027-03-02", "2027-03-02");
        var today = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "EarlyDeparture", "Approved", "2027-03-01", "2027-03-01");
        var vacation = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "Vacation", "Approved", "2027-04-05", "2027-04-09");
        var rejected = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "HourlyLeave", "Rejected", "2027-03-05", "2027-03-05");
        var elsewhereRequest = await RequestAsync(db, TestDatabase.TenantB, worker, workerUser, "Vacation", "Pending", "2027-03-10", "2027-03-10");
        var tag = (await DetailAsync(workerClient, pending)).ETag!;

        // 07 §1.4 and §1.6: without a key or without If-Match, 428; with another version, 412; nothing changes.
        (await CancelAsync(workerClient, pending, key: null, tag)).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        var unconditional = await CancelAsync(workerClient, pending, Guid.NewGuid(), ifMatch: null);
        (unconditional.Status, (string?)unconditional.Body["code"]).ShouldBe((HttpStatusCode.PreconditionRequired, "PreconditionRequired"));
        var stale = await CancelAsync(workerClient, pending, Guid.NewGuid(), "\"AAAAAAAAAAA\"");
        (stale.Status, (string?)stale.Body["code"]).ShouldBe((HttpStatusCode.PreconditionFailed, "ConcurrencyConflict"));
        (await RowAsync(db, "SELECT * FROM req.Request WHERE Id = @id;", pending))["Status"].ShouldBe("Pending");

        // The worker cancels their pending request: Cancelled, with its event and the new version; the same key repeats the same answer.
        var key = Guid.NewGuid();
        var cancelled = await CancelAsync(workerClient, pending, key, tag);
        cancelled.Status.ShouldBe(HttpStatusCode.OK, cancelled.Body.ToJsonString());
        ((Guid)cancelled.Body["requestId"]!, (string?)cancelled.Body["eventType"], (string?)cancelled.Body["fromStatus"], (string?)cancelled.Body["status"])
            .ShouldBe((pending, "Cancelled", "Pending", "Cancelled"));
        ((string?)cancelled.Body["recordedAt"], cancelled.ETag).ShouldBe(("2027-03-01T15:00:00.000Z", (string?)cancelled.Body["etag"]));
        cancelled.ETag.ShouldNotBe(tag);
        var again = await CancelAsync(workerClient, pending, key, tag);
        (again.Status, again.Replayed, JsonNode.DeepEquals(again.Body, cancelled.Body)).ShouldBe((HttpStatusCode.OK, "true", true));
        var twice = await CancelAsync(workerClient, pending, Guid.NewGuid(), cancelled.ETag);
        (twice.Status, (string?)twice.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "RequestAlreadyResolved"), "the first resolution wins");
        var row = await RowAsync(db, "SELECT * FROM req.Request WHERE Id = @id;", pending);
        ((string?)row["Status"], (DateTime?)row["ResolvedAtUtc"], (Guid?)row["UpdatedByUserId"], (byte)row["CurrentLevel"]!)
            .ShouldBe(("Cancelled", new DateTime(2027, 3, 1, 15, 0, 0), workerUser, (byte)1), "SUPUESTO 68: the level it had stays");
        var recorded = await RowAsync(db, "SELECT * FROM req.RequestEvent WHERE RequestId = @id;", pending);
        ((string?)recorded["EventType"], (string?)recorded["FromStatus"], (string?)recorded["ToStatus"], (string?)recorded["ActorKind"], (Guid?)recorded["ActorUserId"])
            .ShouldBe(("Cancelled", "Pending", "Cancelled", "User", workerUser));
        (recorded["PayloadJson"], recorded["Level"], recorded["OnBehalfOfUserId"], recorded["DelegatedFromEmployeeId"], recorded["NoteId"]).ShouldBe((null, null, null, null, null));
        var timeline = (await DetailAsync(workerClient, pending)).Body["timeline"]!.AsArray();
        ((string?)timeline.Single()!["eventType"], (string?)timeline.Single()!["actor"], timeline.Single()!["reasonCode"] is null).ShouldBe(("Cancelled", "Ana", true));

        // HR of the work site cancels a pending request of the worker; an approved one is the worker's to cancel (403).
        var byHr = await CancelAsync(hr, pendingForHr, Guid.NewGuid(), (await DetailAsync(hr, pendingForHr)).ETag);
        (byHr.Status, (string?)byHr.Body["status"]).ShouldBe((HttpStatusCode.OK, "Cancelled"));
        var hrApproved = await CancelAsync(hr, tomorrow, Guid.NewGuid(), (await DetailAsync(hr, tomorrow)).ETag);
        (hrApproved.Status, (string?)hrApproved.Body["code"]).ShouldBe((HttpStatusCode.Forbidden, "Forbidden"));

        // The worker cancels an approved permission before its day, never on it (RN-182, SUPUESTO 83); an approved vacation waits for its subtype
        // (SUPUESTO 82), and a rejected request was already resolved.
        (await CancelAsync(workerClient, tomorrow, Guid.NewGuid(), (await DetailAsync(workerClient, tomorrow)).ETag)).Body["status"]!.GetValue<string>().ShouldBe("Cancelled");
        var started = await CancelAsync(workerClient, today, Guid.NewGuid(), (await DetailAsync(workerClient, today)).ETag);
        (started.Status, (string?)started.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        var absence = await CancelAsync(workerClient, vacation, Guid.NewGuid(), (await DetailAsync(workerClient, vacation)).ETag);
        (absence.Status, (string?)absence.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        var resolved = await CancelAsync(workerClient, rejected, Guid.NewGuid(), (await DetailAsync(workerClient, rejected)).ETag);
        (resolved.Status, (string?)resolved.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "RequestAlreadyResolved"));
        (await RowAsync(db, "SELECT * FROM req.Request WHERE Id = @id;", vacation))["Status"].ShouldBe("Approved");

        // Without Request.Cancel (the manager, the administrator: SUPUESTO 79), 403; outside the scope, of another tenant or missing, 404.
        var vacationTag = (await DetailAsync(workerClient, vacation)).ETag;
        (await CancelAsync(manager, vacation, Guid.NewGuid(), vacationTag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await CancelAsync(admin, vacation, Guid.NewGuid(), vacationTag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await CancelAsync(otherClient, vacation, Guid.NewGuid(), vacationTag)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await CancelAsync(elsewhere, vacation, Guid.NewGuid(), vacationTag)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await CancelAsync(hr, elsewhereRequest, Guid.NewGuid(), vacationTag)).Status.ShouldBe(HttpStatusCode.NotFound);
        var missing = await CancelAsync(workerClient, Guid.NewGuid(), Guid.NewGuid(), vacationTag);
        (missing.Status, (string?)missing.Body["code"]).ShouldBe((HttpStatusCode.NotFound, "NotFound"));

        // The audit log: one entry per cancellation, with ids and codes only.
        var audit = (await AuditLogRows.ReadEntriesAsync(db, TestDatabase.TenantA)).Where(static entry => entry.EntityType == "Request").ToList();
        audit.Select(static entry => (entry.Action, entry.EntityId)).ShouldBe(
            [("RequestCancelled", pending.ToString()), ("RequestCancelled", pendingForHr.ToString()), ("RequestCancelled", tomorrow.ToString())]);
        audit.Select(static entry => entry.ActorUserId).ShouldBe([workerUser, hrUser, workerUser]);
        var scope = JsonNode.Parse(audit[0].ScopeJson!)!.AsObject();
        ((string?)scope["employeeId"], (string?)scope["requestType"], (string?)scope["eventType"], scope.Count).ShouldBe((worker.ToString(), "Vacation", "Cancelled", 3));
        audit[0].ChangesJson!.ShouldContain("\"Cancelled\"");
        audit.ShouldAllBe(static entry => entry.Reason == null && !(entry.ScopeJson + entry.ChangesJson).Contains("Persona", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SEC_028_HR_revokes_an_approved_permission_of_its_scope_before_its_day_with_a_code_of_the_catalog_but_never_its_own()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAsync(identity);
        var (workerUser, worker, workerClient) = await PersonAsync(identity, api, "Ana");
        var (_, _, manager) = await ApprovalDecisionTests.ManagerAsync(identity, api, worker);
        var site = await ReviewPunchTests.SiteAsync(identity.Database, worker);
        var (hrUser, hrEmployee, _) = await PersonAsync(identity, api, "Rosa de RH");
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, hrUser, "HrGeneralist", "WorkSite", site);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, hrUser, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, hrEmployee));
        using var hr = api.CreateClient(await TokenAsync(identity, hrUser));
        using var elsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", Guid.NewGuid());
        var db = identity.Database;
        var permit = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "HourlyLeave", "Approved", "2027-03-02", "2027-03-02");
        var started = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "LateArrivalPermission", "Approved", "2027-03-01", "2027-03-01");
        var pending = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "LateArrivalPermission", "Pending", "2027-03-03", "2027-03-03");
        var vacation = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "Vacation", "Approved", "2027-04-05", "2027-04-09");
        var own = await RequestAsync(db, TestDatabase.TenantA, hrEmployee, hrUser, "LateArrivalPermission", "Approved", "2027-03-04", "2027-03-04");
        var ownPending = await RequestAsync(db, TestDatabase.TenantA, hrEmployee, hrUser, "Vacation", "Pending", "2027-03-20", "2027-03-20");
        var tag = (await DetailAsync(hr, permit)).ETag;

        // A code of the catalog by its exact name, never free text (SUPUESTO 80); the message never repeats it.
        var free = await RevokeAsync(hr, permit, "Lo necesitamos en la línea 3", Guid.NewGuid(), tag);
        (free.Status, free.Body["errors"]!.AsObject().ContainsKey("reasonCode")).ShouldBe((HttpStatusCode.BadRequest, true), free.Body.ToJsonString());
        free.Body.ToJsonString().ShouldNotContain("línea 3");
        (await RevokeAsync(hr, permit, null, Guid.NewGuid(), tag)).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await RevokeAsync(hr, permit, "OperationalNeed", key: null, tag)).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await RevokeAsync(hr, permit, "OperationalNeed", Guid.NewGuid(), ifMatch: null)).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await RevokeAsync(hr, permit, "OperationalNeed", Guid.NewGuid(), "\"AAAAAAAAAAA\"")).Status.ShouldBe(HttpStatusCode.PreconditionFailed);

        // Without Request.Revoke (the worker, the manager), 403; HR of another work site, 404.
        (await RevokeAsync(workerClient, permit, "OperationalNeed", Guid.NewGuid(), tag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await RevokeAsync(manager, permit, "OperationalNeed", Guid.NewGuid(), tag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await RevokeAsync(elsewhere, permit, "OperationalNeed", Guid.NewGuid(), tag)).Status.ShouldBe(HttpStatusCode.NotFound);

        // HR revokes the permission of tomorrow: Cancelled, by a Revoked event that keeps only the code, shown in the timeline.
        var key = Guid.NewGuid();
        var revoked = await RevokeAsync(hr, permit, "OperationalNeed", key, tag);
        revoked.Status.ShouldBe(HttpStatusCode.OK, revoked.Body.ToJsonString());
        ((string?)revoked.Body["eventType"], (string?)revoked.Body["fromStatus"], (string?)revoked.Body["status"]).ShouldBe(("Revoked", "Approved", "Cancelled"));
        var again = await RevokeAsync(hr, permit, "OperationalNeed", key, tag);
        (again.Status, again.Replayed, JsonNode.DeepEquals(again.Body, revoked.Body)).ShouldBe((HttpStatusCode.OK, "true", true));
        var recorded = await RowAsync(db, "SELECT * FROM req.RequestEvent WHERE RequestId = @id;", permit);
        ((string?)recorded["EventType"], (string?)recorded["PayloadJson"], (Guid?)recorded["ActorUserId"]).ShouldBe(("Revoked", """{"reasonCode":"OperationalNeed"}""", hrUser));
        var row = await RowAsync(db, "SELECT * FROM req.Request WHERE Id = @id;", permit);
        ((string?)row["Status"], (DateTime?)row["ResolvedAtUtc"]).ShouldBe(("Cancelled", new DateTime(2027, 3, 1, 15, 0, 0)), "SUPUESTO 68: the time of the resolution in force");
        var step = (await DetailAsync(workerClient, permit)).Body["timeline"]!.AsArray().Single()!;
        ((string?)step["eventType"], (string?)step["reasonCode"], (string?)step["actor"]).ShouldBe(("Revoked", "OperationalNeed", "Rosa de RH"));
        var twice = await RevokeAsync(hr, permit, "Other", Guid.NewGuid(), revoked.ETag);
        (twice.Status, (string?)twice.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "RequestAlreadyResolved"));

        // RN-182 revokes "antes de la fecha o con recálculo": the permission of today already started, and the recalculation comes with BLK-F2-005 (409).
        var late = await RevokeAsync(hr, started, "OperationalNeed", Guid.NewGuid(), (await DetailAsync(hr, started)).ETag);
        (late.Status, (string?)late.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"), late.Body.ToJsonString());
        (await RowAsync(db, "SELECT * FROM req.Request WHERE Id = @id;", started))["Status"].ShouldBe("Approved");

        // Only an approved permission is revoked: a pending one is cancelled and a vacation has no revocation (409).
        var notYet = await RevokeAsync(hr, pending, "OperationalNeed", Guid.NewGuid(), (await DetailAsync(hr, pending)).ETag);
        (notYet.Status, (string?)notYet.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));
        (await RevokeAsync(hr, vacation, "OperationalNeed", Guid.NewGuid(), (await DetailAsync(hr, vacation)).ETag)).Status.ShouldBe(HttpStatusCode.Conflict);

        // RN-201: HR never revokes its own permission, but withdraws its own pending request as the worker.
        var mine = await RevokeAsync(hr, own, "ApprovedInError", Guid.NewGuid(), (await DetailAsync(hr, own)).ETag);
        (mine.Status, (string?)mine.Body["code"]).ShouldBe((HttpStatusCode.Forbidden, "ConflictOfInterest"));
        (await RowAsync(db, "SELECT * FROM req.Request WHERE Id = @id;", own))["Status"].ShouldBe("Approved");
        (await CancelAsync(hr, ownPending, Guid.NewGuid(), (await DetailAsync(hr, ownPending)).ETag)).Status.ShouldBe(HttpStatusCode.OK);

        // The audit log: the revocation with the code of its reason, the cancellation without one.
        var audit = (await AuditLogRows.ReadEntriesAsync(db, TestDatabase.TenantA)).Where(static entry => entry.EntityType == "Request").ToList();
        audit.Select(static entry => (entry.Action, entry.EntityId, entry.Reason)).ShouldBe(
            [("RequestRevoked", permit.ToString(), "OperationalNeed"), ("RequestCancelled", ownPending.ToString(), null)]);
        audit.ShouldAllBe(entry => entry.ActorUserId == hrUser);
    }

    [Fact]
    public async Task A_permission_starts_on_its_first_day_in_the_zone_of_the_work_site_in_force_or_in_the_reference_zone_without_one_never_in_UTC()
    {
        // 01:00 of 2 March in UTC is still 19:00 of 1 March in Mexico City; 07:00 of 2 March in UTC is 01:00 of 2 March in Mexico City and still 23:00 of
        // 1 March in Tijuana (UTC−8 until its daylight saving time, on 14 March 2027).
        var clock = new FieldEncryptionTests.MutableClock(Instant.FromUtc(2027, 3, 2, 1, 0));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (newcomerUser, newcomer, newcomerClient) = await PersonAsync(identity, api, "Ana", hired: "2027-03-05");
        var (borderUser, border, borderClient) = await PersonAsync(identity, api, "Beto", zone: "America/Tijuana");
        var db = identity.Database;
        var newcomerTomorrow = await RequestAsync(db, TestDatabase.TenantA, newcomer, newcomerUser, "LateArrivalPermission", "Approved", "2027-03-02", "2027-03-02");
        var newcomerToday = await RequestAsync(db, TestDatabase.TenantA, newcomer, newcomerUser, "LateArrivalPermission", "Approved", "2027-03-01", "2027-03-01");
        var borderTomorrow = await RequestAsync(db, TestDatabase.TenantA, border, borderUser, "HourlyLeave", "Approved", "2027-03-02", "2027-03-02");
        var borderToday = await RequestAsync(db, TestDatabase.TenantA, border, borderUser, "HourlyLeave", "Approved", "2027-03-01", "2027-03-01");

        // Without a work site in force (hired on 5 March), the day is that of the reference zone: 1 March, although UTC is already on 2 March.
        var early = await CancelAsync(newcomerClient, newcomerTomorrow, Guid.NewGuid(), (await DetailAsync(newcomerClient, newcomerTomorrow)).ETag);
        early.Status.ShouldBe(HttpStatusCode.OK, early.Body.ToJsonString());
        var started = await CancelAsync(newcomerClient, newcomerToday, Guid.NewGuid(), (await DetailAsync(newcomerClient, newcomerToday)).ETag);
        (started.Status, (string?)started.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));

        // With one, the day is that of its zone: Tijuana is still on 1 March, although Mexico City and UTC are already on 2 March.
        clock.Now = Instant.FromUtc(2027, 3, 2, 7, 0);
        var border1 = await CancelAsync(borderClient, borderTomorrow, Guid.NewGuid(), (await DetailAsync(borderClient, borderTomorrow)).ETag);
        border1.Status.ShouldBe(HttpStatusCode.OK, border1.Body.ToJsonString());
        var border2 = await CancelAsync(borderClient, borderToday, Guid.NewGuid(), (await DetailAsync(borderClient, borderToday)).ETag);
        (border2.Status, (string?)border2.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "InvalidStateTransition"));

        (await StatusesAsync(db, newcomerTomorrow, newcomerToday, borderTomorrow, borderToday)).ShouldBe(["Cancelled", "Approved", "Cancelled", "Approved"]);
    }

    [Fact]
    public async Task A_cancellation_that_another_change_of_the_request_overtakes_after_its_If_Match_answers_412_and_writes_nothing()
    {
        // With row versions for READ COMMITTED, as in Azure SQL Database (05 §11.3): the read of the request does not wait for the uncommitted change.
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await StartAsync(identity);
        var (workerUser, worker, workerClient) = await PersonAsync(identity, api, "Ana");
        var db = identity.Database;
        var pending = await RequestAsync(db, TestDatabase.TenantA, worker, workerUser, "Vacation", "Pending", "2027-03-10", "2027-03-12");
        var tag = (await DetailAsync(workerClient, pending)).ETag!;

        // SUPUESTO 86: another change of the request holds its row, uncommitted; the cancellation reads the version before it (RCSI), passes If-Match and
        // waits to write. The other change commits a new version: the cancellation finds no row of the version it read and answers 412, without its event.
        await using var holder = await db.OpenAsync(TestDatabase.TenantA);
        var transaction = (SqlTransaction)await holder.BeginTransactionAsync(Token);
        await using (transaction)
        {
            await using (var touch = holder.CreateCommand())
            {
                touch.Transaction = transaction;
                touch.CommandText = "UPDATE req.Request SET UpdatedAtUtc = UpdatedAtUtc WHERE Id = @id;";
                touch.Parameters.AddWithValue("@id", pending);
                (await touch.ExecuteNonQueryAsync(Token)).ShouldBe(1);
            }

            var cancelling = CancelAsync(workerClient, pending, Guid.NewGuid(), tag);
            await WaitUntilBlockedAsync(db, holder, cancelling);
            await transaction.CommitAsync(Token);
            var overtaken = await cancelling;
            (overtaken.Status, (string?)overtaken.Body["code"]).ShouldBe((HttpStatusCode.PreconditionFailed, "ConcurrencyConflict"), overtaken.Body.ToJsonString());
        }

        (await StatusesAsync(db, pending)).ShouldBe(["Pending"]);
        (await RowAsync(db, "SELECT COUNT(*) AS Events FROM req.RequestEvent WHERE RequestId = @id;", pending))["Events"].ShouldBe(0);
        (await AuditLogRows.ReadEntriesAsync(db, TestDatabase.TenantA)).ShouldNotContain(static entry => entry.EntityType == "Request");

        // Read again, its new version cancels it.
        var fresh = (await DetailAsync(workerClient, pending)).ETag;
        fresh.ShouldNotBe(tag);
        (await CancelAsync(workerClient, pending, Guid.NewGuid(), fresh)).Status.ShouldBe(HttpStatusCode.OK);
    }

    // The status of each request, in the given order.
    private static async Task<List<string?>> StatusesAsync(TestDatabase database, params Guid[] requests)
    {
        var statuses = new List<string?>();
        foreach (var request in requests)
        {
            statuses.Add((string?)(await RowAsync(database, "SELECT Status FROM req.Request WHERE Id = @id;", request))["Status"]);
        }

        return statuses;
    }

    // Waits until a request of the API waits on a lock that the open transaction of <paramref name="holder"/> keeps (PunchEndpointsTests does the same;
    // ApprovalReassignTests uses it too).
    internal static async Task WaitUntilBlockedAsync(TestDatabase database, SqlConnection holder, Task request)
    {
        await using var observer = await database.OpenAsync();
        await using var command = observer.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @holder;";
        command.Parameters.AddWithValue("@holder", holder.ServerProcessId);
        for (var attempt = 0; attempt < 300; attempt++)
        {
            request.IsCompleted.ShouldBeFalse("the request ended before it reached the row: it did not go through the race");
            if ((int)(await command.ExecuteScalarAsync(Token))! > 0)
            {
                return;
            }

            await Task.Delay(50, Token);
        }

        throw new TimeoutException("No request of the API waited on the uncommitted change.");
    }

    // A member of tenant A with the given name and without any role.
    private static async Task<Guid> MemberAsync(IdentityServer identity, string name)
    {
        var user = await identity.CreateUserAsync(displayName: name);
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        return user;
    }

    // A worker of tenant A with the given name: hired (by default in 2000) in a work site of their own in the given zone, with the role Employee over their
    // own records.
    private static async Task<(Guid User, Guid Employee, HttpClient Client)> PersonAsync(
        IdentityServer identity, ApiServer api, string name, string? hired = null, string zone = "America/Mexico_City")
    {
        var user = await MemberAsync(identity, name);
        await ApiServer.GrantAsync(identity.Database, TestDatabase.TenantA.Value, user, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user, hired, zone);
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
        string? reason = null,
        Guid? id = null)
    {
        var key = id ?? Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.Request (Id, TenantId, RequestType, EmployeeId, RequesterUserId, Origin, Status, EffectiveFrom, EffectiveTo, SubmittedAtUtc,
                ResolvedAtUtc, ExpiresAtUtc, CurrentLevel, RouteSnapshotJson, ReasonCode)
            VALUES (@id, @tenant, @type, @employee, @requester, @origin, @status, @from, @to, '2027-02-20T15:00:00',
                CASE WHEN @status = 'Pending' THEN NULL ELSE '2027-02-21T17:02:00' END, NULL, CASE WHEN @status = 'Pending' THEN 1 ELSE 0 END, N'[]', @reason);
            """;
        command.Parameters.AddWithValue("@id", key);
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
        return key;
    }

    // The requests of tenant A in the order SQL Server gives them: the latest first day of effect first, then the id as it compares a uniqueidentifier.
    private static async Task<List<Guid>> SqlOrderAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM req.Request ORDER BY EffectiveFrom DESC, Id DESC;";
        List<Guid> ids = [];
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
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

    private static Task<ApiServer> StartAsync(IdentityServer identity) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(Nine))));

    private static Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Replayed)> CancelAsync(HttpClient client, Guid request, Guid? key, string? ifMatch) =>
        PostAsync(client, $"/api/v1/requests/{request}/cancel", body: null, key, ifMatch);

    private static Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Replayed)> RevokeAsync(
        HttpClient client, Guid request, string? reasonCode, Guid? key, string? ifMatch) =>
        PostAsync(client, $"/api/v1/requests/{request}/revoke", new JsonObject { ["reasonCode"] = reasonCode }, key, ifMatch);

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Replayed)> PostAsync(
        HttpClient client, string path, JsonObject? body, Guid? key, string? ifMatch)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(path, UriKind.Relative));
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
        return (
            response.StatusCode,
            text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(),
            response.Headers.ETag?.ToString(),
            response.Headers.TryGetValues("Idempotent-Replayed", out var replayed) ? string.Join(',', replayed) : null);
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
