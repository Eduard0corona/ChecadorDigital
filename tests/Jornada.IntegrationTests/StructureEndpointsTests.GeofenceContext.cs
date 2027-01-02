using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The location in <c>GET /me/punch-context</c> (BLK-F1-010 part 10e; 07 "geocercas vigentes (GeoJSON + versión)", 05 §6.3, RF-VER-002 CA3, PRV-016): when
/// the rule of the day asks for <c>Geofence</c>, the versions of the geofences of the work site in force now, with the GeoJSON of <c>/geofences</c> and the
/// thresholds of RN-142 of the worker; only the thresholds when it asks only for <c>FreeLocation</c>; nothing when no method reads the location.
/// </summary>
public sealed partial class StructureEndpointsGeofenceContextTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_VER_002_CA3_the_punch_context_gives_the_geofences_in_force_of_the_work_site_only_when_the_day_reads_the_location()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, oficina, kioskOnly: true));

        // On site the browser punches inside a geofence; remote it reads no location (PRV-016); in the field the app records it freely.
        var draft = new JsonObject
        {
            ["name"] = "Ubicación por modalidad",
            ["expression"] = new JsonObject
            {
                ["byWorkMode"] = new JsonObject
                {
                    ["OnSite"] = JsonNode.Parse("""{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["Geofence"]}]}}"""),
                    ["Remote"] = JsonNode.Parse("""{"allowedChannels":["Web"],"default":{"allOf":[]}}"""),
                    ["Field"] = JsonNode.Parse("""{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}"""),
                },
            },
        };
        var (created, rule, _) = await SendAsync(admin, HttpMethod.Post, "/api/v1/verification-rules", draft);
        created.ShouldBe(HttpStatusCode.Created, rule.ToJsonString());
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", (string)rule["id"]!));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        // The office has a building (a circle whose radius changed, so its first version is no longer in force), a parking lot (a polygon) and a
        // warehouse that was deactivated.
        var sites = $"/api/v1/work-sites/{oficina}/geofences";
        var building = await GeofenceOfAsync(hr, sites, ZoneCircle("Edificio", -107.394012m, 24.809065m, 150));
        var (changed, wider, _) = await SendAsync(hr, HttpMethod.Put, $"/api/v1/geofences/{building.Id}", ZoneCircle("Edificio", -107.394012m, 24.809065m, 200), building.Etag);
        changed.ShouldBe(HttpStatusCode.OK, wider.ToJsonString());
        var parking = await GeofenceOfAsync(hr, sites, ZonePolygon(
            "Estacionamiento", [[-107.396m, 24.807m], [-107.394m, 24.807m], [-107.394m, 24.808m], [-107.396m, 24.808m]]));
        var warehouse = await GeofenceOfAsync(hr, sites, ZoneCircle("Bodega", -107.39m, 24.81m, 80));
        var (off, deactivated, _) = await SendAsync(hr, HttpMethod.Post, $"/api/v1/geofences/{warehouse.Id}/deactivate", ifMatch: warehouse.Etag);
        off.ShouldBe(HttpStatusCode.OK, deactivated.ToJsonString());
        // Another work site of the same employer has an active geofence whose name sorts between the two of the office: it is never Ana's (MINOR of #217).
        var (almacen, _) = await WorkSiteAsync(admin, "CDMX-02", alfa);
        var elsewhere = await GeofenceOfAsync(hr, $"/api/v1/work-sites/{almacen}/geofences", ZoneCircle("Entrada", -107.392m, 24.811m, 120));
        var (listed, page, _) = await SendAsync(hr, HttpMethod.Get, $"{sites}?status=Active");
        listed.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        var current = page["items"]!.AsArray().ToDictionary(static item => (string)item!["id"]!, static item => item!["currentVersion"]!.AsObject());

        // Ana works on site: the thresholds of 03 §12.3 and the geofences in force by name, each with the version and the GeoJSON of /geofences.
        using (var anaClient = await ClientAsync(identity, api, await WorkerPersonAsync(identity, ana, workMode: null)))
        {
            var location = await LocationOfAsync(anaClient);
            location.ShouldNotBeNull();
            ((int)location["maxAccuracyM"]!, (int)location["marginM"]!).ShouldBe((100, 0), location.ToJsonString());
            var geofences = location["geofences"]!.AsArray().Select(static geofence => geofence!.AsObject()).ToList();
            geofences.Select(static geofence => (string?)geofence["name"]).ShouldBe(
                ["Edificio", "Estacionamiento"], "the deactivated warehouse is not in force, and the entrance belongs to another work site");
            geofences.Select(static geofence => (string?)geofence["geofenceId"]).ShouldNotContain(elsewhere.Id, "only the work site of the assignment in force (RF-VER-002 CA3)");
            foreach (var (geofence, id) in geofences.Zip([building.Id, parking.Id]))
            {
                var version = current[id];
                ((string?)geofence["geofenceId"], (string?)geofence["versionId"]).ShouldBe((id, (string?)version["id"]), geofence.ToJsonString());
                ((string?)geofence["shape"], (string?)geofence["validFrom"], (string?)geofence["validTo"])
                    .ShouldBe(((string?)version["shape"], (string?)version["validFrom"], null), geofence.ToJsonString());
                foreach (var field in new[] { "center", "radiusM", "polygon" })
                {
                    JsonNode.DeepEquals(geofence[field], version[field]).ShouldBeTrue($"{field}: {geofence.ToJsonString()} against {version.ToJsonString()}");
                }
            }

            ((string?)geofences[0]["versionId"]).ShouldBe((string?)wider["currentVersion"]!["id"], "the version of 200 m, the one a punch now is evaluated with");
            ((int?)geofences[0]["radiusM"]).ShouldBe(200);
            geofences[1]["polygon"]!["coordinates"]!.AsArray().Single()!.AsArray().Count.ShouldBe(5, "one ring, closed");
        }

        // Bruno works remotely, where no method reads the location: there is none to read (PRV-016).
        using (var brunoClient = await ClientAsync(identity, api, await WorkerPersonAsync(identity, bruno, workMode: "Remote")))
        {
            (await LocationOfAsync(brunoClient)).ShouldBeNull();
        }

        // Carla works in the field, where the location is recorded without a geofence: the thresholds, and no geofence to download.
        using (var carlaClient = await ClientAsync(identity, api, await WorkerPersonAsync(identity, carla, workMode: "Field")))
        {
            var location = await LocationOfAsync(carlaClient);
            location.ShouldNotBeNull().ToJsonString().ShouldBe("""{"maxAccuracyM":100,"marginM":0,"geofences":[]}""");
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static async Task<JsonObject?> LocationOfAsync(HttpClient client)
    {
        var (status, context, _) = await SendAsync(client, HttpMethod.Get, MyPunchContextPath);
        status.ShouldBe(HttpStatusCode.OK, context.ToJsonString());
        ((string?)context["status"]).ShouldBe("Active", context.ToJsonString());
        context.ContainsKey("location").ShouldBeTrue(context.ToJsonString());
        return context["location"]?.AsObject();
    }

    private protected static async Task<(string Id, string Etag)> GeofenceOfAsync(HttpClient hr, string path, JsonObject draft)
    {
        var (status, geofence, etag) = await SendAsync(hr, HttpMethod.Post, path, draft);
        status.ShouldBe(HttpStatusCode.Created, geofence.ToJsonString());
        return ((string)geofence["id"]!, etag.ShouldNotBeNull());
    }

    private protected static JsonObject ZoneCircle(string name, decimal longitude, decimal latitude, int radiusM) => new()
    {
        ["name"] = name,
        ["shape"] = "Circle",
        ["center"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(longitude, latitude) },
        ["radiusM"] = radiusM,
    };

    private protected static JsonObject ZonePolygon(string name, decimal[][] positions) => new()
    {
        ["name"] = name,
        ["shape"] = "Polygon",
        ["polygon"] = new JsonObject
        {
            ["type"] = "Polygon",
            ["coordinates"] = new JsonArray(new JsonArray([.. positions.Append(positions[0]).Select(static position => (JsonNode?)new JsonArray(position[0], position[1]))])),
        },
    };
}
