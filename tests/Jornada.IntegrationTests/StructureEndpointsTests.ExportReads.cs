using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reads and the cancellation of an export (07 <c>GET /exports</c>, <c>GET /exports/{exportId}</c> and <c>POST /exports/{exportId}/cancel</c>;
/// RF-AUT-005, RF-REP-012, SEC-029, SEC-045; BLK-F1-029 part 29e-2): the requester and the administrator of the tenant read it, nobody else finds it;
/// only the requester cancels it (404 for anybody else) and only while it waits in the queue, with its audit entry.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Exports = "/api/v1/exports";
}

public sealed partial class StructureEndpointsExportReadsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_AUT_005_the_requester_and_the_administrator_read_an_export_and_only_the_requester_cancels_it_while_it_waits()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        var platform = new PlatformPeople();
        await using var api = await platform.StartApiAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var otherHr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (_, platformAdmin) = await platform.PersonAsync(identity, api, Roles.PlatformAdmin);
        var (employer, _) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var today = SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;
        var (from, to) = (Iso(today.PlusDays(-30)), Iso(today));
        var first = await QueuedExportAsync(hr, employer, from, to);
        var second = await QueuedExportAsync(hr, employer, from, to);
        var others = await QueuedExportAsync(otherHr, employer, from, to);

        // The filters are the names of 07, exact; the limit stays within its bounds.
        var (badKind, badKindProblem, _) = await SendAsync(hr, HttpMethod.Get, $"{Exports}?kind=authority&limit=0");
        badKind.ShouldBe(HttpStatusCode.BadRequest, badKindProblem.ToJsonString());
        badKindProblem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["kind", "limit"]);

        // Whoever is not the administrator of the tenant reads only what they asked for, the newest first, page by page.
        var (page, pageBody, _) = await SendAsync(hr, HttpMethod.Get, $"{Exports}?kind=Authority&status=Queued&limit=1");
        page.ShouldBe(HttpStatusCode.OK, pageBody.ToJsonString());
        ExportIds(pageBody).ShouldBe([second]);
        var cursor = Uri.EscapeDataString((string)pageBody["nextCursor"]!);
        var (_, nextBody, _) = await SendAsync(hr, HttpMethod.Get, $"{Exports}?kind=Authority&status=Queued&limit=1&cursor={cursor}");
        ExportIds(nextBody).ShouldBe([first]);
        nextBody["nextCursor"].ShouldBeNull();
        var (stale, staleProblem, _) = await SendAsync(hr, HttpMethod.Get, $"{Exports}?kind=Authority&status=Running&limit=1&cursor={cursor}");
        stale.ShouldBe(HttpStatusCode.BadRequest, "a cursor belongs to the filters that made it");
        staleProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["cursor"]);

        // The administrator of the tenant reads every export of the tenant; a person of the platform is no reader of the tenant.
        var (_, adminBody, _) = await SendAsync(admin, HttpMethod.Get, Exports);
        ExportIds(adminBody).ShouldBe([others, second, first]);
        var (_, platformBody, _) = await SendAsync(platformAdmin, HttpMethod.Get, Exports);
        ExportIds(platformBody).ShouldBeEmpty();

        // The detail: the summary, the scope of the authority and no files while it waits; whoever does not read it does not find it (404).
        var (found, detail, _) = await SendAsync(hr, HttpMethod.Get, $"{Exports}/{first}");
        found.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        var summary = detail["summary"]!.AsObject();
        ((string?)summary["exportId"], (string?)summary["kind"], (string?)summary["status"]).ShouldBe((first, "Authority", "Queued"));
        ((string?)summary["reasonCode"], (string?)summary["from"], (string?)summary["to"]).ShouldBe(("Inspection", from, to));
        ((bool)summary["filesAvailable"]!).ShouldBeFalse();
        var authority = detail["authority"]!.AsObject();
        ((string?)authority["employerId"], (string?)authority["reference"]).ShouldBe((employer, ExportReference));
        detail["files"]!.AsArray().ShouldBeEmpty();
        (await SendAsync(admin, HttpMethod.Get, $"{Exports}/{first}")).Status.ShouldBe(HttpStatusCode.OK);
        await ShouldNotFindAsync(otherHr, HttpMethod.Get, $"{Exports}/{first}");
        await ShouldNotFindAsync(platformAdmin, HttpMethod.Get, $"{Exports}/{first}");
        await ShouldNotFindAsync(hr, HttpMethod.Get, $"{Exports}/{Guid.NewGuid()}");

        // Only the requester finds it to cancel it: the administrator reads it but does not (404, which says so), nor whoever does not read it.
        await ShouldNotFindAsync(admin, HttpMethod.Post, $"{Exports}/{first}/cancel");
        await ShouldNotFindAsync(otherHr, HttpMethod.Post, $"{Exports}/{first}/cancel");
        var (cancelled, cancelledBody, _) = await SendAsync(hr, HttpMethod.Post, $"{Exports}/{first}/cancel");
        cancelled.ShouldBe(HttpStatusCode.OK, cancelledBody.ToJsonString());
        ((string?)cancelledBody["summary"]!["status"]).ShouldBe("Cancelled");

        // Once it no longer waits it is not cancelled again (409), and the lists see its new status.
        var (again, againProblem, _) = await SendAsync(hr, HttpMethod.Post, $"{Exports}/{first}/cancel");
        again.ShouldBe(HttpStatusCode.Conflict, againProblem.ToJsonString());
        ((string?)againProblem["code"]).ShouldBe("InvalidStateTransition");
        var (_, cancelledList, _) = await SendAsync(hr, HttpMethod.Get, $"{Exports}?status=Cancelled");
        ExportIds(cancelledList).ShouldBe([first]);

        // The audit log keeps who cancelled and the change of status; no role, since no permission of the matrix grants cancelling, being the requester does.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Single(entry => entry.EntityType == "ExportJob" && entry.EntityId == first && entry.Action == "ExportCancelled");
        var requester = (Guid)(await ExportRowAsync(identity.Database, Guid.Parse(first)))["RequestedByUserId"]!;
        (entry.ActorKind, entry.ActorUserId, entry.ActorRole).ShouldBe(("User", requester, null));
        var change = JsonNode.Parse(entry.ChangesJson.ShouldNotBeNull())!.AsArray().ShouldHaveSingleItem()!;
        ((string?)change["field"], (string?)change["before"], (string?)change["after"]).ShouldBe(("status", (string?)"Queued", (string?)"Cancelled"));

        // The exports are of tenant A: the administrator of tenant B, who sees every export of their own tenant, finds none of them (SEC-002, SEC-003).
        using var tenantBAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        await ShouldNotFindAsync(tenantBAdmin, HttpMethod.Get, $"{Exports}/{second}");
        await ShouldNotFindAsync(tenantBAdmin, HttpMethod.Post, $"{Exports}/{second}/cancel");
        var (_, tenantBList, _) = await SendAsync(tenantBAdmin, HttpMethod.Get, Exports);
        ExportIds(tenantBList).ShouldBeEmpty();
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Requests an authority export of the whole employer and returns its id.</summary>
    private protected static async Task<string> QueuedExportAsync(HttpClient client, string employer, string from, string to)
    {
        var accepted = await RequestExportAsync(client, ExportDraft(employer, from, to), Guid.NewGuid().ToString());
        accepted.Status.ShouldBe(HttpStatusCode.Accepted, accepted.Body.ToJsonString());
        return (string)accepted.Body["exportId"]!;
    }

    private protected static string?[] ExportIds(JsonObject page) =>
        [.. page["items"]!.AsArray().Select(static item => (string?)item!["exportId"])];

    private protected static async Task ShouldNotFindAsync(HttpClient client, HttpMethod method, string path)
    {
        var (status, problem, _) = await SendAsync(client, method, path);
        status.ShouldBe(HttpStatusCode.NotFound, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe("NotFound");
    }
}
