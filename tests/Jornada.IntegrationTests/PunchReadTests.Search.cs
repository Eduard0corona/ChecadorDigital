using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The search of punches (BLK-F1-006 part 6f-3; 07 §4 <c>GET /punches</c>, RF-MAR-012 CA1: "RH puede buscar el marcaje por ese folio"): by folio, worker,
/// work site, status in force and business dates in the zone of reference of each punch, newest first, by pages, inside the scope of the caller.
/// </summary>
public sealed partial class PunchReadTests
{
    // Tuesday 22 July 2031: a day no other suite records punches on, so a search by dates sees only the punches of this one.
    private static readonly Instant July23At0530 = Instant.FromUtc(2031, 7, 23, 5, 30);

    [Fact]
    public async Task RF_MAR_012_HR_finds_a_punch_by_its_folio_and_filters_by_worker_work_site_status_and_business_dates_in_the_zone_of_each_punch()
    {
        var clock = new FieldEncryptionTests.MutableClock(July23At0530);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var (mexico, mexicoClient) = await WorkerInAsync(identity, api, "America/Mexico_City");
        var (tijuana, tijuanaClient) = await WorkerInAsync(identity, api, "America/Tijuana");

        // 23:30 of the 22nd in Mexico City (UTC−6) and, an hour later in UTC, 23:30 of the 22nd in Tijuana (UTC−7 in summer); at that same instant,
        // 00:30 of the 23rd in Mexico City, a second entry: out of sequence, "en revisión".
        var late = await RecordAsync(mexicoClient, clock, July23At0530);
        var west = await RecordAsync(tijuanaClient, clock, July23At0530 + Duration.FromHours(1));
        var next = await RecordAsync(mexicoClient, clock, July23At0530 + Duration.FromHours(1));
        ((string?)next["status"]).ShouldBe("UnderReview");

        using var admin = await PersonAsync(identity, api, "TenantAdmin", "Tenant");

        // The business date of each punch is the one of its zone of reference (07 §1.8): both 23:30 are of the 22nd, the 00:30 is of the 23rd.
        await ShouldFindAsync(admin, "from=2031-07-22&to=2031-07-22", west, late);
        await ShouldFindAsync(admin, "from=2031-07-23", next);
        await ShouldFindAsync(admin, "to=2031-07-22&from=2031-07-21", west, late);

        // The folio as HR writes it from the receipt: in lower case, without hyphens.
        var folio = ((string)late["folio"]!).Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        await ShouldFindAsync(admin, $"folio={folio}", late);

        // A worker, a work site, the statuses in force.
        await ShouldFindAsync(admin, $"employeeId={mexico}", next, late);
        await ShouldFindAsync(admin, $"workSiteId={(string)west["workSite"]!["id"]!}", west);
        await ShouldFindAsync(admin, $"employeeId={mexico}&status=UnderReview", next);
        await ShouldFindAsync(admin, $"employeeId={mexico}&status=Valid&status=Invalidated", late);
        await ShouldFindAsync(admin, $"employeeId={tijuana}&status=UnderReview");

        // Pages of one: the cursor carries on the same search, and refuses another one (07 §1.5).
        var (firstStatus, first) = await GetAsync(admin, $"/api/v1/punches?employeeId={mexico}&limit=1");
        firstStatus.ShouldBe(HttpStatusCode.OK, first.ToJsonString());
        JsonNode.DeepEquals(first["items"], new JsonArray(next.DeepClone())).ShouldBeTrue(first.ToJsonString());
        var cursor = Uri.EscapeDataString((string)first["nextCursor"]!);
        var (_, second) = await GetAsync(admin, $"/api/v1/punches?employeeId={mexico}&limit=1&cursor={cursor}");
        JsonNode.DeepEquals(second, new JsonObject { ["items"] = new JsonArray(late.DeepClone()), ["nextCursor"] = null }).ShouldBeTrue(second.ToJsonString());
        var (otherSearch, problem) = await GetAsync(admin, $"/api/v1/punches?employeeId={tijuana}&limit=1&cursor={cursor}");
        otherSearch.ShouldBe(HttpStatusCode.BadRequest);
        ((string?)problem["code"]).ShouldBe("ValidationFailed");
    }

    [Fact]
    public async Task The_search_keeps_the_punches_of_the_scope_and_a_worker_or_a_work_site_the_caller_cannot_see_is_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (inside, insideClient) = await WorkerInAsync(identity, api, "America/Mexico_City");
        var (outside, outsideClient) = await WorkerInAsync(identity, api, "America/Mexico_City");
        var now = SystemClock.Instance.GetCurrentInstant();
        var (status, body) = await PostAsync(insideClient, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(now)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var punch = body["punch"]!.AsObject();
        (await PostAsync(outsideClient, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(now)))).Status.ShouldBe(HttpStatusCode.Created);
        var site = Guid.Parse((string)punch["workSite"]!["id"]!);
        var otherSite = (Guid)(await RowAsync(identity.Database, "SELECT WorkSiteId FROM org.EmployeeAssignment WHERE EmployeeId = @id;", outside))["WorkSiteId"]!;

        // HR of the work site of the first worker: only the punches of the workers adscribed to it (05 §4.6).
        using var hr = await PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        var (seen, page) = await GetAsync(hr, "/api/v1/punches");
        seen.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        page["items"]!.AsArray().Select(static item => (string)item!["workSite"]!["id"]!).ShouldAllBe(id => id == site.ToString());
        page["items"]!.AsArray().Select(static item => (string)item!["punchId"]!).ShouldContain((string)punch["punchId"]!);
        await ShouldFindAsync(hr, $"employeeId={inside}", punch);

        // A worker outside the scope, one that does not exist and a work site that does not exist: 404 (07 §2.3). A work site of the tenant outside the
        // scope is a filter that keeps nothing.
        foreach (var filter in new[] { $"employeeId={outside}", $"employeeId={Guid.CreateVersion7()}", $"workSiteId={Guid.CreateVersion7()}" })
        {
            var (notFound, problem) = await GetAsync(hr, $"/api/v1/punches?{filter}");
            notFound.ShouldBe(HttpStatusCode.NotFound, filter);
            ((string?)problem["code"]).ShouldBe("NotFound");
        }

        await ShouldFindAsync(hr, $"workSiteId={otherSite}");

        // A folio that is not one: 400. The worker does not hold Punch.View: 403.
        var (invalid, invalidProblem) = await GetAsync(hr, "/api/v1/punches?folio=J-123");
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        ((string?)invalidProblem["code"]).ShouldBe("ValidationFailed");
        (await GetAsync(insideClient, "/api/v1/punches")).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    /// <summary>A worker of tenant A hired at a new work site of <paramref name="zone"/>, remote (the default rule lets the web through).</summary>
    private static async Task<(Guid Employee, HttpClient Client)> WorkerInAsync(IdentityServer identity, ApiServer api, string zone)
    {
        var worker = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(worker, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, worker, "Employee", "Self");
        var employee = await ApiServer.HireAsync(identity.Database, TenantA, worker, zone: zone);
        return (employee, api.CreateClient(await TokenAsync(identity, worker)));
    }

    /// <summary>A web entry at <paramref name="at"/>, with the browser on time; its summary.</summary>
    private static async Task<JsonObject> RecordAsync(HttpClient client, FieldEncryptionTests.MutableClock clock, Instant at)
    {
        clock.Now = at;
        var (status, body) = await PostAsync(client, Envelope(Guid.CreateVersion7(), "ClockIn", WallClock(at)));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body["punch"]!.AsObject();
    }

    /// <summary>The search answers exactly these summaries, in this order, in one page.</summary>
    private static async Task ShouldFindAsync(HttpClient client, string filters, params JsonObject[] expected)
    {
        var (status, page) = await GetAsync(client, $"/api/v1/punches?{filters}");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        JsonNode.DeepEquals(page, new JsonObject { ["items"] = new JsonArray([.. expected.Select(static item => item.DeepClone())]), ["nextCursor"] = null })
            .ShouldBeTrue($"{filters}: {page.ToJsonString()}");
    }
}
