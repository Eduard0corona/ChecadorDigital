using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The municipality of a work site from its coordinates (BLK-F1-010 part 10c-2; RF-ADM-003 "zona IANA sugerida por ubicación"): without a municipality
/// captured, the local reverse geocoding gives the one its point falls in, when it is of the state of the address, and with it the zone.
/// </summary>
public sealed partial class StructureEndpointsMunicipalityTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_003_CA1_the_coordinates_of_a_work_site_without_a_municipality_suggest_the_municipality_and_its_zone()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (_, employer, _) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft("CPR990101AB1", "Moral"));
        string employerId = (string)employer["id"]!;

        // The load of the Marco Geoestadístico (part 10c-3) as it leaves Juárez and Chihuahua, in Chihuahua (here, a box around each city).
        await using (var connection = await identity.Database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, """
                INSERT INTO plat.Municipality (Code, StateCode, Name, StateAbbrev, TimeZone, Boundary) VALUES
                ('08037', '08', N'Juárez', 'Chih.', 'America/Ciudad_Juarez',
                    geography::STGeomFromText('POLYGON((-106.6 31.4, -106.2 31.4, -106.2 31.8, -106.6 31.8, -106.6 31.4))', 4326)),
                ('08019', '08', N'Chihuahua', 'Chih.', 'America/Chihuahua',
                    geography::STGeomFromText('POLYGON((-106.3 28.4, -105.9 28.4, -105.9 28.8, -106.3 28.8, -106.3 28.4))', 4326));
                """);
        }

        // A plant in Ciudad Juárez, with its point and no municipality: the municipality of the point, and its zone, not the one of the rest of Chihuahua.
        var (created, plant, plantTag) = await SendAsync(admin, HttpMethod.Post, WorkSites, Located(WorkSiteDraft("CJS-01", "08", [employerId]), 31.690400m, -106.424500m));
        created.ShouldBe(HttpStatusCode.Created, plant.ToJsonString());
        ((string?)plant["municipalityCode"], (string?)plant["timeZone"]).ShouldBe(("08037", "America/Ciudad_Juarez"));

        // A municipality captured wins over the point; a point of another state, or of no municipality loaded, gives none, and the zone of the state.
        var captured = Located(WorkSiteDraft("CUU-01", "08", [employerId]), 31.690400m, -106.424500m);
        captured["municipalityCode"] = "08019";
        var (_, own, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, captured);
        ((string?)own["municipalityCode"], (string?)own["timeZone"]).ShouldBe(("08019", "America/Chihuahua"));
        var (_, elsewhere, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, Located(WorkSiteDraft("HMO-01", "26", [employerId]), 31.690400m, -106.424500m));
        ((string?)elsewhere["municipalityCode"], (string?)elsewhere["timeZone"]).ShouldBe((null, "America/Hermosillo"));
        var (_, unmapped, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, Located(WorkSiteDraft("DEL-01", "08", [employerId]), 28.190000m, -105.470000m));
        ((string?)unmapped["municipalityCode"], (string?)unmapped["timeZone"]).ShouldBe((null, "America/Chihuahua"));

        // A PUT that moves the point and sends no municipality looks it up again: the plant moves to Chihuahua.
        var moved = Located(WorkSiteDraft("CJS-01", "08", [employerId]), 28.635200m, -106.088900m);
        var (updated, updatedBody, _) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{plant["id"]}", moved, ifMatch: plantTag);
        updated.ShouldBe(HttpStatusCode.OK, updatedBody.ToJsonString());
        ((string?)updatedBody["municipalityCode"], (string?)updatedBody["timeZone"]).ShouldBe(("08019", "America/Chihuahua"));
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The draft with its point.</summary>
    private protected static JsonObject Located(JsonObject draft, decimal latitude, decimal longitude)
    {
        draft["latitude"] = latitude;
        draft["longitude"] = longitude;
        return draft;
    }
}
