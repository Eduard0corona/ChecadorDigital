using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The warning of a rule of verification that asks for the location in the zone (BLK-F1-010 part 10b-3; RF-ADM-003 CA2, 09 UX-096): saving the rule, or
/// assigning it to a level, answers with the work sites it reaches without an active geofence, and saves anyway.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string VerificationRules = "/api/v1/verification-rules";
}

public sealed partial class StructureEndpointsGeofenceWarningsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_003_CA2_saving_or_assigning_a_rule_that_asks_for_the_zone_warns_about_each_work_site_it_reaches_without_an_active_geofence()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (norte, _) = await WorkSiteAsync(admin, "MTY-01", alfa);
        var (sur, _) = await WorkSiteAsync(admin, "MID-01", alfa);
        await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        await WorkerIdAsync(hr, Worker("E-002", alfa, norte, kioskOnly: true));
        var (fenced, fence, fenceTag) = await SendAsync(hr, HttpMethod.Post, $"{WorkSites}/{norte}/geofences", Building());
        fenced.ShouldBe(HttpStatusCode.Created, fence.ToJsonString());

        // A new rule warns about nothing: no level names it yet.
        var (created, zone, zoneTag) = await SendAsync(admin, HttpMethod.Post, VerificationRules, ZoneRule("Zona del centro"));
        created.ShouldBe(HttpStatusCode.Created, zone.ToJsonString());
        zone["warnings"].ShouldBeOfType<JsonArray>().ShouldBeEmpty();
        var zoneId = (string)zone["id"]!;

        // Named by the whole organization: E-001 works at CDMX-01, without a geofence; MTY-01 has one. Saved anyway.
        var ruleKey = $"{Policies}/Verification/rule_id";
        var (saved, organization, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-10-01", zoneId));
        saved.ShouldBe(HttpStatusCode.OK, organization.ToJsonString());
        Warned(organization).ShouldBe([centro]);
        var warning = organization["warnings"]![0]!;
        ((string?)warning["code"], (string?)warning["workSiteName"]).ShouldBe(("WorkSiteWithoutGeofence", "Centro CDMX-01"));
        ((string)warning["message"]!).ShouldContain("«Centro CDMX-01»");

        // CDMX-01 names a rule that asks for no zone: no warning, and from then on the rule of the organization does not reach E-001 (RN-220).
        var plant = await VerificationRuleIdAsync(admin);
        var (siteSaved, ownRule, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("WorkSite", centro, "2026-10-01", plant));
        siteSaved.ShouldBe(HttpStatusCode.OK, ownRule.ToJsonString());
        ownRule["warnings"].ShouldBeOfType<JsonArray>().ShouldBeEmpty();

        // MID-01 names the rule of the zone before anyone works there: its own level warns.
        var (emptySaved, empty, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("WorkSite", sur, "2026-10-01", zoneId));
        emptySaved.ShouldBe(HttpStatusCode.OK, empty.ToJsonString());
        Warned(empty).ShouldBe([sur]);

        // Saving the rule: where it applies today without a geofence. MID-01; not CDMX-01, whose own rule wins, nor MTY-01, which has one.
        var (changed, edited, editedTag) = await SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{zoneId}", ZoneRule("Zona"), zoneTag);
        changed.ShouldBe(HttpStatusCode.OK, edited.ToJsonString());
        Warned(edited).ShouldBe([sur]);

        // Once the geofence of MTY-01 is deactivated, MTY-01 too, by the name of the work site.
        var (deactivated, off, _) = await SendAsync(hr, HttpMethod.Post, $"/api/v1/geofences/{(string)fence["id"]!}/deactivate", ifMatch: fenceTag);
        deactivated.ShouldBe(HttpStatusCode.OK, off.ToJsonString());
        var (again, repeated, _) = await SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{zoneId}", ZoneRule("Zona"), editedTag);
        again.ShouldBe(HttpStatusCode.OK, repeated.ToJsonString());
        Warned(repeated).ShouldBe([sur, norte], "by name: Centro MID-01, then Centro MTY-01");

        // A rule that asks for no zone never warns, wherever it applies.
        var (_, plantRead, plantTag) = await SendAsync(admin, HttpMethod.Get, $"{VerificationRules}/{plant}");
        var (plantSaved, plantEdited, _) = await SendAsync(
            admin, HttpMethod.Put, $"{VerificationRules}/{plant}", new JsonObject { ["name"] = "Planta", ["expression"] = plantRead["expression"]!.DeepClone() }, plantTag);
        plantSaved.ShouldBe(HttpStatusCode.OK, plantEdited.ToJsonString());
        plantEdited["warnings"].ShouldBeOfType<JsonArray>().ShouldBeEmpty();

        // The reads carry no warnings: only the answer of a save.
        var (_, read, _) = await SendAsync(admin, HttpMethod.Get, $"{VerificationRules}/{zoneId}");
        read.ContainsKey("warnings").ShouldBeFalse();
        var (_, values, _) = await SendAsync(admin, HttpMethod.Get, $"{Policies}?policy=Verification");
        values["items"]!.AsArray().Count.ShouldBe(3);
        values["items"]!.AsArray().ShouldAllBe(static item => !item!.AsObject().ContainsKey("warnings"));
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The work sites of the warnings of an answer, in their order.</summary>
    private protected static List<string> Warned(JsonObject answer) =>
        [.. answer["warnings"].ShouldBeOfType<JsonArray>().Select(static warning => (string)warning!["workSiteId"]!)];

    /// <summary>On site, from the app, only inside the zone; remote and in the field, nothing.</summary>
    private protected static JsonObject ZoneRule(string name) => new()
    {
        ["name"] = name,
        ["expression"] = JsonNode.Parse("""
            {"byWorkMode":{
              "OnSite":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["Geofence"]}]}},
              "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
              "Field":{"allowedChannels":["App"],"default":{"allOf":[]}}}}
            """),
    };

    /// <summary>A circle of 150 m.</summary>
    private protected static JsonObject Building() => new()
    {
        ["name"] = "Edificio",
        ["shape"] = "Circle",
        ["center"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(-100.3161m, 25.6866m) },
        ["radiusM"] = 150,
    };
}
