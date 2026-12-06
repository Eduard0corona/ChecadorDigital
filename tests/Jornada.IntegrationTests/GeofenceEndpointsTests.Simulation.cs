using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// "Simular marcaje en este punto" (BLK-F1-010 part 10b-2; RF-ADM-004, RN-142, 07 <c>POST /geofences/evaluate</c>) and the query the punch will use
/// (<see cref="IOrganizationQueries.EvaluateGeofencesAsync"/>): the versions in SQL Server in force at the instant, the thresholds of the work site and of
/// the organization, and the same answer for both.
/// </summary>
public sealed partial class GeofenceEndpointsTests
{
    private const string Simulate = "/api/v1/geofences/evaluate";

    private const string Policies = "/api/v1/policies";

    private static readonly InstantPattern Rfc3339 = InstantPattern.CreateWithInvariantCulture("uuuu'-'MM'-'dd'T'HH':'mm':'ss'.'fff'Z'");

    // The center of the circles, and a point 0.004° east of it: about 401.5 m on the ellipsoid, so 251.5 m outside a circle of 150 m (250 at 10 m)
    // and 48.5 m inside one of 450 m (inside counts as 0, D34).
    private const decimal CenterLatitude = 25.6866m;
    private const decimal CenterLongitude = -100.3161m;
    private const decimal EastLongitude = -100.3121m;

    [Fact]
    public async Task RF_ADM_004_simulating_a_punch_says_inside_or_outside_by_how_much_with_the_version_in_force_at_the_instant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        using (hr)
        {
            // Without a geofence there is nothing to compare with: Indeterminate, without a version (what a rule that asks for one would get).
            var none = await SimulateAsync(hr, site, CenterLatitude, CenterLongitude, 10);
            Expect(none, GeofenceResults.Indeterminate, null, null);
            (none["geofenceId"], none["geofenceName"]).ShouldBe((null, null));
            ((int)none["maxAccuracyM"]!, (int)none["marginM"]!).ShouldBe((100, 0), "the defaults of 03 §12.3");
            ((string?)none["at"]).ShouldNotBeNull().ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$");

            var building = await SendAsync(hr, HttpMethod.Post, Of(site), Circle("Edificio", CenterLongitude, CenterLatitude, 150));
            building.Status.ShouldBe(HttpStatusCode.Created, building.Body.ToJsonString());
            var buildingId = (string)building.Body["id"]!;
            var first = building.Body["currentVersion"]!.AsObject();
            var firstId = (string)first["id"]!;
            var firstFrom = (string)first["validFrom"]!;

            // At its center, inside (0, D34); 0.004° east, 250 m outside (RF-VER-002 CA2: "Fuera, a 250 m del borde").
            var center = await SimulateAsync(hr, site, CenterLatitude, CenterLongitude, 10);
            Expect(center, GeofenceResults.Inside, firstId, 0);
            ((string?)center["geofenceId"], (string?)center["geofenceName"]).ShouldBe((buildingId, "Edificio"));
            Expect(await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 10), GeofenceResults.Outside, firstId, 250);

            // A reading coarser than max_accuracy_m cannot say outside; it says inside only when its whole circle fits (RN-142).
            Expect(await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 150), GeofenceResults.Indeterminate, firstId, 250);
            Expect(await SimulateAsync(hr, site, CenterLatitude, CenterLongitude, 120), GeofenceResults.Inside, firstId, 0);

            // RF-ADM-004 CA2: a new radius is a new version; an instant before it is evaluated with the one of its moment.
            var wider = await SendAsync(hr, HttpMethod.Put, $"{Geofences}/{buildingId}", Circle("Edificio", CenterLongitude, CenterLatitude, 450), building.Etag);
            wider.Status.ShouldBe(HttpStatusCode.OK, wider.Body.ToJsonString());
            var second = wider.Body["currentVersion"]!.AsObject();
            var secondId = (string)second["id"]!;
            var secondFrom = (string)second["validFrom"]!;
            Expect(await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 10), GeofenceResults.Inside, secondId, 0);
            Expect(await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 10, firstFrom), GeofenceResults.Outside, firstId, 250);

            // An instant before any version: nothing was in force yet.
            var before = await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 10, "2026-01-15T12:00:00.000Z");
            Expect(before, GeofenceResults.Indeterminate, null, null);
            ((string?)before["at"]).ShouldBe("2026-01-15T12:00:00.000Z");

            // Deactivated now: nothing is in force from now on, and its versions still answer for the instants they covered.
            var deactivated = await SendAsync(hr, HttpMethod.Post, $"{Geofences}/{buildingId}/deactivate", ifMatch: wider.Etag);
            deactivated.Status.ShouldBe(HttpStatusCode.OK, deactivated.Body.ToJsonString());
            Expect(await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 10), GeofenceResults.Indeterminate, null, null);
            Expect(await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 10, secondFrom), GeofenceResults.Inside, secondId, 0);

            // SEC-003: a work site of another tenant with a geofence in force. Its own tenant evaluates it; this one gets Indeterminate without a version
            // by the filters of the tenant and RLS alone, because the query of the punch does not look the work site up.
            var foreignSite = await WorkSiteAsync(identity, TestDatabase.TenantB.Value, "Active");
            var (foreignGeofence, _) = await GeofenceAsync(identity, TestDatabase.TenantB.Value, foreignSite);
            var foreignAt = Rfc3339.Parse(firstFrom).GetValueOrThrow();
            var atTheCenter = new GeofenceReading((double)CenterLatitude, (double)CenterLongitude, 10);
            await using (var ownScope = api.Factory.Services.CreateAsyncScope())
            using (TenantScope.Begin(TestDatabase.TenantB))
            {
                var own = await ownScope.ServiceProvider.GetRequiredService<IOrganizationQueries>()
                    .EvaluateGeofencesAsync(foreignSite, foreignAt, atTheCenter, maxAccuracyM: 100, marginM: 0, Token);
                (own.Result, own.GeofenceId).ShouldBe((GeofenceResults.Inside, foreignGeofence), "the geofence of the other tenant is in force for it");
            }

            await using (var otherScope = api.Factory.Services.CreateAsyncScope())
            using (TenantScope.Begin(TestDatabase.TenantA))
            {
                (await otherScope.ServiceProvider.GetRequiredService<IOrganizationQueries>()
                        .EvaluateGeofencesAsync(foreignSite, foreignAt, atTheCenter, maxAccuracyM: 100, marginM: 0, Token))
                    .ShouldBe(new GeofenceOutcome(GeofenceResults.Indeterminate, null, null, null, null), "a work site of another tenant shows nothing of it");
            }

            // The query of the punch gives the same as the simulation, with the geofence and both roundings of D34.
            var at = Rfc3339.Parse(firstFrom).GetValueOrThrow();
            await using var scope = api.Factory.Services.CreateAsyncScope();
            using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
            var queries = scope.ServiceProvider.GetRequiredService<IOrganizationQueries>();
            var outcome = await queries.EvaluateGeofencesAsync(
                site, at, new GeofenceReading((double)CenterLatitude, (double)EastLongitude, 10), maxAccuracyM: 100, marginM: 0, Token);
            outcome.ShouldBe(new GeofenceOutcome(GeofenceResults.Outside, Guid.Parse(buildingId), Guid.Parse(firstId), 250, 300));
            var inside = await queries.EvaluateGeofencesAsync(
                site, at, new GeofenceReading((double)CenterLatitude, (double)CenterLongitude, 10), maxAccuracyM: 100, marginM: 0, Token);
            inside.ShouldBe(new GeofenceOutcome(GeofenceResults.Inside, Guid.Parse(buildingId), Guid.Parse(firstId), 0, 0));
            (await queries.EvaluateGeofencesAsync(
                    Guid.CreateVersion7(), at, new GeofenceReading((double)CenterLatitude, (double)CenterLongitude, 10), maxAccuracyM: 100, marginM: 0, Token))
                .ShouldBe(new GeofenceOutcome(GeofenceResults.Indeterminate, null, null, null, null), "a work site of no one has no geofence");
        }
    }

    [Fact]
    public async Task RF_ADM_004_a_simulation_uses_the_thresholds_of_the_work_site_else_of_the_organization_on_the_date_of_its_instant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        // In Tijuana's zone (UTC−8 in December), which is neither UTC nor the zone of Mexico City (UTC−6) that other dates of the API use.
        var site = await WorkSiteAsync(identity, TenantA, "Active", "America/Tijuana");
        var other = await WorkSiteAsync(identity, TenantA, "Active");
        using (hr)
        using (admin)
        {
            var versions = new Dictionary<Guid, string>();
            foreach (var where in new[] { site, other })
            {
                var created = await SendAsync(hr, HttpMethod.Post, Of(where), Circle("Edificio", CenterLongitude, CenterLatitude, 150));
                created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
                versions[where] = (string)created.Body["currentVersion"]!["id"]!;
            }

            // From 1-dec: the organization accepts readings up to 200 m, and this work site gives 300 m of benefit of the doubt (RN-142 "M").
            await SaveAsync(admin, "Verification/max_accuracy_m", Value("Tenant", null, "2026-12-01", 200));
            await SaveAsync(admin, "Verification/margin_m", Value("WorkSite", site, "2026-12-01", 300));

            // 251.5 m outside with a reading of 150 m: within the 200 m it counts, and 251.5 ≤ 150 + 300 is inside (the distance is still the one outside).
            var lenient = await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 150);
            Expect(lenient, GeofenceResults.Inside, versions[site], 250);
            ((int)lenient["maxAccuracyM"]!, (int)lenient["marginM"]!).ShouldBe((200, 300));

            // The other work site has the 200 m of the organization and no margin: outside.
            var strict = await SimulateAsync(hr, other, CenterLatitude, EastLongitude, 150);
            Expect(strict, GeofenceResults.Outside, versions[other], 250);
            ((int)strict["maxAccuracyM"]!, (int)strict["marginM"]!).ShouldBe((200, 0));

            // The thresholds are those of the date of the instant in the zone of the work site (America/Tijuana, UTC−8), as the punch (RN-222):
            // 1-dec 07:00 UTC is still 30-nov at 23:00 there, when neither value was in force yet (it is already 1-dec in UTC and in Mexico City,
            // 01:00), and 1-dec 08:00 UTC is 1-dec at midnight.
            var november = await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 150, "2026-12-01T07:00:00.000Z");
            ((int)november["maxAccuracyM"]!, (int)november["marginM"]!).ShouldBe((100, 0));
            var december = await SimulateAsync(hr, site, CenterLatitude, EastLongitude, 150, "2026-12-01T08:00:00.000Z");
            ((int)december["maxAccuracyM"]!, (int)december["marginM"]!).ShouldBe((200, 300));
        }
    }

    [Fact]
    public async Task RF_ADM_004_a_simulation_is_refused_with_the_reason_of_each_field_and_only_who_draws_geofences_simulates()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (auditor, _) = await PersonAsync(identity, api, Roles.Auditor);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        var foreign = await WorkSiteAsync(identity, TestDatabase.TenantB.Value, "Active");
        using (hr)
        using (auditor)
        {
            var empty = await SendAsync(hr, HttpMethod.Post, Simulate, []);
            empty.Status.ShouldBe(HttpStatusCode.BadRequest, empty.Body.ToJsonString());
            empty.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["accuracyM", "lat", "lon", "workSiteId"]);

            var wrong = await SendAsync(hr, HttpMethod.Post, Simulate, Point(site, 91m, -181m, 100_001, "2027-01-15T15:01:55Z"));
            wrong.Status.ShouldBe(HttpStatusCode.BadRequest, wrong.Body.ToJsonString());
            wrong.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["accuracyM", "at", "lat", "lon"]);
            wrong.Body["errors"]!.ToJsonString().ShouldNotContain("181");

            // A work site that does not exist, or of another tenant, is a 404 (07 §1.3, SEC-003).
            foreach (var missing in new[] { Guid.CreateVersion7(), foreign })
            {
                var refused = await SendAsync(hr, HttpMethod.Post, Simulate, Point(missing, CenterLatitude, CenterLongitude, 10));
                refused.Status.ShouldBe(HttpStatusCode.NotFound, refused.Body.ToJsonString());
            }

            // 07: HR, ADM. The auditor reads the geofences but does not simulate.
            (await SendAsync(auditor, HttpMethod.Post, Simulate, Point(site, CenterLatitude, CenterLongitude, 10))).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(auditor, HttpMethod.Get, Of(site))).Status.ShouldBe(HttpStatusCode.OK);
        }
    }

    private static JsonObject Point(Guid site, decimal latitude, decimal longitude, int accuracyM, string? at = null)
    {
        var point = new JsonObject { ["workSiteId"] = site.ToString(), ["lat"] = latitude, ["lon"] = longitude, ["accuracyM"] = accuracyM };
        if (at is not null)
        {
            point["at"] = at;
        }

        return point;
    }

    private static async Task<JsonObject> SimulateAsync(HttpClient client, Guid site, decimal latitude, decimal longitude, int accuracyM, string? at = null)
    {
        var answer = await SendAsync(client, HttpMethod.Post, Simulate, Point(site, latitude, longitude, accuracyM, at));
        answer.Status.ShouldBe(HttpStatusCode.OK, answer.Body.ToJsonString());
        if (at is not null)
        {
            ((string?)answer.Body["at"]).ShouldBe(at);
        }

        return answer.Body;
    }

    private static void Expect(JsonObject answer, string result, string? versionId, int? distanceM)
    {
        ((string?)answer["result"]).ShouldBe(result, answer.ToJsonString());
        ((string?)answer["versionId"]).ShouldBe(versionId, answer.ToJsonString());
        ((int?)answer["distanceM"]).ShouldBe(distanceM, answer.ToJsonString());
    }

    private static JsonObject Value(string scopeType, Guid? scopeId, string validFrom, int value)
    {
        var draft = new JsonObject { ["scopeType"] = scopeType, ["validFrom"] = validFrom, ["value"] = value, ["changeReason"] = "Acuerdo con el comité" };
        if (scopeId is not null)
        {
            draft["scopeId"] = scopeId.Value.ToString();
        }

        return draft;
    }

    private static async Task SaveAsync(HttpClient admin, string key, JsonObject value)
    {
        var (status, body, _, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/{key}", value);
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
    }
}
