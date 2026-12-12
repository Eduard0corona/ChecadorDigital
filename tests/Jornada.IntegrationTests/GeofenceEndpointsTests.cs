using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The geofences of a work site through the API (BLK-F1-010 part 10b-1; RF-ADM-004, 06 ENT-Geofence and ENT-GeofenceVersion, 07 API-Geofences): real tokens
/// of Jornada.Identity, the endpoints of the Organization module in Jornada.Api, the <c>geography</c> and the versions in SQL Server, the recent
/// authentication of the changes, the scope of the author, the isolation by tenant and the audit log with the version before and after (SEC-045).
/// </summary>
public sealed partial class GeofenceEndpointsTests(SqlServerFixture sql)
{
    private const string Geofences = "/api/v1/geofences";

    private const string AddressJson =
        """{"street":"Calle Uno","exteriorNumber":"1","neighborhood":"Centro","postalCode":"64000","municipality":"Monterrey","stateCode":"19"}""";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    // An octagon of about 200 m around a point of Monterrey, as [longitude, latitude] and clockwise: N, NE, E, SE, S, SW, W, NW.
    private static readonly decimal[][] Octagon =
    [
        [-100.3161m, 25.6876m], [-100.3154m, 25.6873m], [-100.3151m, 25.6866m], [-100.3154m, 25.6859m],
        [-100.3161m, 25.6856m], [-100.3168m, 25.6859m], [-100.3171m, 25.6866m], [-100.3168m, 25.6873m],
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_004_CA1_human_resources_draw_a_circle_and_a_polygon_of_8_vertices_on_a_work_site_and_see_them_on_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var (auditor, _) = await PersonAsync(identity, api, Roles.Auditor);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        using (hr)
        using (auditor)
        {
            var building = await SendAsync(hr, HttpMethod.Post, Of(site), Circle("Edificio", -100.3161m, 25.6866m, 150));
            building.Status.ShouldBe(HttpStatusCode.Created, building.Body.ToJsonString());
            var buildingId = (string)building.Body["id"]!;
            building.Location.ShouldBe($"{Geofences}/{buildingId}");
            building.Etag.ShouldBe((string?)building.Body["etag"]);
            ((string?)building.Body["workSiteId"]).ShouldBe(site.ToString());
            ((string?)building.Body["name"]).ShouldBe("Edificio");
            ((string?)building.Body["status"]).ShouldBe("Active");
            var circle = building.Body["currentVersion"]!.AsObject();
            ((string?)circle["shape"]).ShouldBe("Circle");
            circle["center"]!.ToJsonString().ShouldBe("""{"type":"Point","coordinates":[-100.3161,25.6866]}""");
            ((int)circle["radiusM"]!).ShouldBe(150);
            circle["polygon"].ShouldBeNull();
            ((string?)circle["validFrom"]).ShouldNotBeNull().ShouldMatch(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$");
            circle["validTo"].ShouldBeNull();

            // CA1: 8 vertices, drawn clockwise and closed as GeoJSON writes them; answered closed and counter-clockwise (RFC 7946 §3.1.6).
            var parking = await SendAsync(hr, HttpMethod.Post, Of(site), Polygon("Estacionamiento", Octagon));
            parking.Status.ShouldBe(HttpStatusCode.Created, parking.Body.ToJsonString());
            var polygon = parking.Body["currentVersion"]!.AsObject();
            ((string?)polygon["shape"]).ShouldBe("Polygon");
            polygon["center"].ShouldBeNull();
            polygon["radiusM"].ShouldBeNull();
            polygon["polygon"]!.ToJsonString().ShouldBe(
                """{"type":"Polygon","coordinates":[[[-100.3168,25.6873],[-100.3171,25.6866],[-100.3168,25.6859],[-100.3161,25.6856],[-100.3154,25.6859],"""
                + """[-100.3151,25.6866],[-100.3154,25.6873],[-100.3161,25.6876],[-100.3168,25.6873]]]}""");

            // The geography of the version is the shape itself, in WGS84, and the spatial index answers which zone holds a point (06: consultas
            // administrativas). A ring the wrong way round would hold the rest of the planet instead.
            await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
            await using (var read = connection.CreateCommand())
            {
                read.CommandText = """
                    SELECT g.Name, v.Area.STGeometryType(), v.Area.STSrid, v.Area.STNumPoints(), v.Area.STArea(), v.GeoJson
                    FROM org.GeofenceVersion AS v JOIN org.Geofence AS g ON g.Id = v.GeofenceId
                    WHERE g.WorkSiteId = @site ORDER BY g.Name;
                    """;
                read.Parameters.AddWithValue("@site", site);
                await using var reader = await read.ExecuteReaderAsync(Token);
                (await reader.ReadAsync(Token)).ShouldBeTrue();
                (reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3)).ShouldBe(("Edificio", "Point", 4326, 1));
                reader.GetString(5).ShouldBe("""{"type":"Feature","geometry":{"type":"Point","coordinates":[-100.3161,25.6866]},"properties":{"shape":"Circle","radiusM":150}}""");
                (await reader.ReadAsync(Token)).ShouldBeTrue();
                (reader.GetString(0), reader.GetString(1), reader.GetInt32(2), reader.GetInt32(3)).ShouldBe(("Estacionamiento", "Polygon", 4326, 9));
                reader.GetDouble(4).ShouldBeInRange(20_000, 60_000, "about 200 m across, in square metres");
            }

            await using (var connection = await identity.Database.OpenAsync(TestDatabase.TenantA))
            await using (var within = connection.CreateCommand())
            {
                within.CommandText = """
                    DECLARE @point geography = geography::Point(25.6870, -100.3165, 4326);
                    SELECT g.Name FROM org.GeofenceVersion AS v JOIN org.Geofence AS g ON g.Id = v.GeofenceId
                    WHERE v.Area.STIntersects(@point) = 1 AND v.ValidToUtc IS NULL AND g.WorkSiteId = @site;
                    SELECT COUNT(*) FROM sys.spatial_indexes WHERE name = 'SIX_GeofenceVersion_Area' AND object_id = OBJECT_ID('org.GeofenceVersion');
                    """;
                within.Parameters.AddWithValue("@site", site);
                await using var reader = await within.ExecuteReaderAsync(Token);
                (await reader.ReadAsync(Token)).ShouldBeTrue();
                reader.GetString(0).ShouldBe("Estacionamiento");
                (await reader.ReadAsync(Token)).ShouldBeFalse("the circle is its center, which the point is not");
                (await reader.NextResultAsync(Token)).ShouldBeTrue();
                (await reader.ReadAsync(Token)).ShouldBeTrue();
                reader.GetInt32(0).ShouldBe(1);
            }

            // The work site shows both by name, each with its version in force; the auditor reads them too (Geofence.View) and changes nothing.
            var first = await SendAsync(auditor, HttpMethod.Get, $"{Of(site)}?limit=1");
            first.Status.ShouldBe(HttpStatusCode.OK, first.Body.ToJsonString());
            ((string?)first.Body["items"]!.AsArray().ShouldHaveSingleItem()!["name"]).ShouldBe("Edificio");
            var next = await SendAsync(auditor, HttpMethod.Get, $"{Of(site)}?limit=1&cursor={Uri.EscapeDataString((string)first.Body["nextCursor"]!)}");
            var second = next.Body["items"]!.AsArray().ShouldHaveSingleItem()!;
            ((string?)second["name"]).ShouldBe("Estacionamiento");
            second["currentVersion"]!["polygon"]!["coordinates"]![0]!.AsArray().Count.ShouldBe(9);
            next.Body["nextCursor"].ShouldBeNull();
            (await SendAsync(auditor, HttpMethod.Post, Of(site), Circle("Bodega", -100.3161m, 25.6866m, 80))).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(auditor, HttpMethod.Put, $"{Geofences}/{buildingId}", Circle("Edificio", -100.3161m, 25.6866m, 200), building.Etag)).Status
                .ShouldBe(HttpStatusCode.Forbidden);

            // A cursor of another work site is refused, as the filters of the list.
            var other = await WorkSiteAsync(identity, TenantA, "Active");
            var foreignCursor = await SendAsync(auditor, HttpMethod.Get, $"{Of(other)}?cursor={Uri.EscapeDataString((string)first.Body["nextCursor"]!)}");
            foreignCursor.Status.ShouldBe(HttpStatusCode.BadRequest, foreignCursor.Body.ToJsonString());
            var filter = await SendAsync(auditor, HttpMethod.Get, $"{Of(site)}?status=Closed&limit=0");
            filter.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["limit", "status"]);
        }
    }

    [Fact]
    public async Task RF_ADM_004_CA2_a_new_radius_is_a_new_version_and_the_one_before_is_kept_with_its_period()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, hrId) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        using (hr)
        {
            var created = await SendAsync(hr, HttpMethod.Post, Of(site), Circle("Edificio", -100.3161m, 25.6866m, 150));
            created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
            var id = (string)created.Body["id"]!;
            var path = $"{Geofences}/{id}";
            var firstVersion = (string)created.Body["currentVersion"]!["id"]!;

            // On the version read only: none (428) or a stale one (412) changes nothing.
            (await SendAsync(hr, HttpMethod.Put, path, Circle("Edificio", -100.3161m, 25.6866m, 200))).Status.ShouldBe((HttpStatusCode)428);
            (await SendAsync(hr, HttpMethod.Put, path, Circle("Edificio", -100.3161m, 25.6866m, 200), "\"AAAAAAAAAAA\"")).Status
                .ShouldBe(HttpStatusCode.PreconditionFailed);

            var wider = await SendAsync(hr, HttpMethod.Put, path, Circle("Edificio", -100.3161m, 25.6866m, 200), created.Etag);
            wider.Status.ShouldBe(HttpStatusCode.OK, wider.Body.ToJsonString());
            wider.Etag.ShouldNotBe(created.Etag);
            var current = wider.Body["currentVersion"]!.AsObject();
            ((string?)current["id"]).ShouldNotBe(firstVersion);
            ((int)current["radiusM"]!).ShouldBe(200);

            // The history, the newest first: the version before ends exactly where the new one starts, so a punch evaluated with it keeps it (CA2).
            var versions = await SendAsync(hr, HttpMethod.Get, $"{path}/versions");
            versions.Status.ShouldBe(HttpStatusCode.OK, versions.Body.ToJsonString());
            var items = versions.Body["items"]!.AsArray();
            items.Select(static item => (string?)item!["id"]).ShouldBe([(string?)current["id"], firstVersion]);
            ((int)items[1]!["radiusM"]!).ShouldBe(150);
            ((string?)items[1]!["validTo"]).ShouldBe((string?)current["validFrom"]);
            items[0]!["validTo"].ShouldBeNull();

            // The same name and shape again is the change already made: the same answer, no version, whatever tag (RFC 9110 §13.1.1). The trailing zeros
            // of a degree do not make another shape.
            var again = await SendAsync(hr, HttpMethod.Put, path, Circle("Edificio", -100.316100m, 25.686600m, 200), created.Etag);
            again.Status.ShouldBe(HttpStatusCode.OK, again.Body.ToJsonString());
            again.Etag.ShouldBe(wider.Etag);

            // A new name alone is no new version.
            var renamed = await SendAsync(hr, HttpMethod.Put, path, Circle("Edificio A", -100.3161m, 25.6866m, 200), wider.Etag);
            renamed.Status.ShouldBe(HttpStatusCode.OK, renamed.Body.ToJsonString());
            ((string?)renamed.Body["name"]).ShouldBe("Edificio A");
            ((string?)renamed.Body["currentVersion"]!["id"]).ShouldBe((string?)current["id"]);

            // From a circle to a polygon is another version too; the history pages by its cursor.
            var drawn = await SendAsync(hr, HttpMethod.Put, path, Polygon("Edificio A", Octagon), renamed.Etag);
            drawn.Status.ShouldBe(HttpStatusCode.OK, drawn.Body.ToJsonString());
            var page = await SendAsync(hr, HttpMethod.Get, $"{path}/versions?limit=2");
            page.Body["items"]!.AsArray().Select(static item => (string?)item!["shape"]).ShouldBe(["Polygon", "Circle"]);
            var rest = await SendAsync(hr, HttpMethod.Get, $"{path}/versions?limit=2&cursor={Uri.EscapeDataString((string)page.Body["nextCursor"]!)}");
            rest.Body["items"]!.AsArray().Select(static item => (string?)item!["id"]).ShouldBe([firstVersion]);
            rest.Body["nextCursor"].ShouldBeNull();

            // The content of a version is never edited, whatever writes it: only its end is written, once.
            await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
            await using var edit = connection.CreateCommand();
            edit.CommandText = "UPDATE org.GeofenceVersion SET RadiusM = 500 WHERE Id = @id;";
            edit.Parameters.AddWithValue("@id", Guid.Parse(firstVersion));
            await Should.ThrowAsync<SqlException>(() => edit.ExecuteNonQueryAsync(Token));
        }
    }

    [Fact]
    public async Task SEC_045_each_change_of_a_geofence_is_in_the_audit_log_with_who_when_the_version_before_and_after_and_its_chained_hash()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, hrId) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        var clock = api.Factory.Services.GetRequiredService<IClock>();
        using (hr)
        {
            // The audit log stores milliseconds: the instant before the first change, at the start of its millisecond.
            var before = Instant.FromUnixTimeMilliseconds(clock.GetCurrentInstant().ToUnixTimeMilliseconds());
            var created = await SendAsync(hr, HttpMethod.Post, Of(site), Circle("Edificio", -100.3161m, 25.6866m, 150));
            created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
            var id = (string)created.Body["id"]!;
            var path = $"{Geofences}/{id}";
            var wider = await SendAsync(hr, HttpMethod.Put, path, Circle("Edificio", -100.3161m, 25.6866m, 200), created.Etag);
            wider.Status.ShouldBe(HttpStatusCode.OK, wider.Body.ToJsonString());
            var current = wider.Body["currentVersion"]!.AsObject();
            var renamed = await SendAsync(hr, HttpMethod.Put, path, Circle("Edificio A", -100.3161m, 25.6866m, 200), wider.Etag);
            renamed.Status.ShouldBe(HttpStatusCode.OK, renamed.Body.ToJsonString());
            (await SendAsync(hr, HttpMethod.Put, path, Polygon("Edificio A", Octagon), renamed.Etag)).Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(hr, HttpMethod.Put, path, Polygon("Edificio A", Octagon), renamed.Etag)).Status.ShouldBe(HttpStatusCode.OK, "the same change again");
            var after = clock.GetCurrentInstant();

            // Who, when, and the version before and after; the rename has no version, and the change sent again records nothing.
            var rows = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(row => row.EntityId == id).ToList();
            rows.Select(static row => (row.Action, row.ActorRole)).ShouldBe(
            [
                ("GeofenceCreated", "HrGeneralist"),
                ("GeofenceChanged", "HrGeneralist"),
                ("GeofenceChanged", "HrGeneralist"),
                ("GeofenceChanged", "HrGeneralist"),
            ]);
            rows.ShouldAllBe(row => row.ActorUserId == hrId && row.EntityType == "Geofence");
            var create = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            create.Select(static change => (string)change!["field"]!).ShouldBe(["workSiteId", "name", "status", "version"]);
            create[3]!["before"].ShouldBeNull();
            ((int)create[3]!["after"]!["radiusM"]!).ShouldBe(150);
            create[3]!["after"]!["center"]!.ToJsonString().ShouldBe("""["25.6866","-100.3161"]""");
            var radius = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
            ((string?)radius["field"]).ShouldBe("version");
            ((int)radius["before"]!["radiusM"]!).ShouldBe(150);
            radius["before"]!["validTo"].ShouldBeNull("the version as it was in force");
            ((int)radius["after"]!["radiusM"]!).ShouldBe(200);
            ((string?)radius["after"]!["id"]).ShouldBe((string?)current["id"]);
            var rename = JsonNode.Parse(rows[2].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
            ((string?)rename["field"]).ShouldBe("name");
            ((string?)rename["before"]).ShouldBe("Edificio");
            ((string?)rename["after"]).ShouldBe("Edificio A");
            var shape = JsonNode.Parse(rows[3].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
            ((string?)shape["after"]!["shape"]).ShouldBe("Polygon");
            shape["after"]!["vertices"]!.AsArray().Count.ShouldBe(8);

            // When: each entry by the clock of the API, between the first change and the last one, in the order of the changes; the change of radius at
            // the instant its new version starts.
            var occurred = rows.Select(static row => Instant.FromDateTimeUtc(DateTime.SpecifyKind(row.OccurredAtUtc, DateTimeKind.Utc))).ToList();
            occurred.ShouldAllBe(instant => instant >= before && instant <= after, $"{before} to {after}: {string.Join(", ", occurred)}");
            occurred.ShouldBeInOrder(SortDirection.Ascending);
            var validFrom = NodaTime.Text.InstantPattern.ExtendedIso.Parse((string)current["validFrom"]!).Value;
            Math.Abs((occurred[1] - validFrom).TotalSeconds).ShouldBeLessThan(5, $"{occurred[1]} against {validFrom}");

            // Each entry follows the one before it from the genesis, and the last one is the head of the tenant (jornada-audit/v1).
            var all = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            var verification = AuditChainVerifier.Verify(TenantA, all.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    [Fact]
    public async Task RF_ADM_004_a_geofence_is_deactivated_never_deleted_its_versions_are_kept_and_its_name_is_free_again()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        using (admin)
        {
            var created = await SendAsync(admin, HttpMethod.Post, Of(site), Polygon("Patio", Octagon));
            created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
            var id = (string)created.Body["id"]!;
            var path = $"{Geofences}/{id}";

            (await SendAsync(admin, HttpMethod.Post, $"{path}/deactivate")).Status.ShouldBe((HttpStatusCode)428);
            var off = await SendAsync(admin, HttpMethod.Post, $"{path}/deactivate", ifMatch: created.Etag);
            off.Status.ShouldBe(HttpStatusCode.OK, off.Body.ToJsonString());
            ((string?)off.Body["status"]).ShouldBe("Inactive");
            off.Body["currentVersion"].ShouldBeNull();
            off.Etag.ShouldNotBe(created.Etag);
            var twice = await SendAsync(admin, HttpMethod.Post, $"{path}/deactivate", ifMatch: created.Etag);
            twice.Status.ShouldBe(HttpStatusCode.OK, "already applied (RFC 9110 §13.1.1)");
            twice.Etag.ShouldBe(off.Etag);

            // Its version stays, closed; it takes no new one (a zone that comes back is a new geofence, which may take the name again).
            var versions = await SendAsync(admin, HttpMethod.Get, $"{path}/versions");
            ((string?)versions.Body["items"]!.AsArray().ShouldHaveSingleItem()!["validTo"]).ShouldNotBeNull();
            var refused = await SendAsync(admin, HttpMethod.Put, path, Polygon("Patio", Octagon[..5]), off.Etag);
            refused.Status.ShouldBe(HttpStatusCode.Conflict, refused.Body.ToJsonString());
            ((string?)refused.Body["code"]).ShouldBe("ReferenceInactive");
            (await SendAsync(admin, HttpMethod.Post, Of(site), Polygon("Patio", Octagon))).Status.ShouldBe(HttpStatusCode.Created);
            (await SendAsync(admin, HttpMethod.Get, $"{Of(site)}?status=Inactive")).Body["items"]!.AsArray().Select(static item => (string?)item!["id"])
                .ShouldBe([id]);

            var row = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
                .Single(entry => entry.EntityId == id && entry.Action == "GeofenceDeactivated");
            var changes = JsonNode.Parse(row.ChangesJson!)!.AsArray();
            changes.Select(static change => (string)change!["field"]!).ShouldBe(["status", "version"]);
            changes[1]!["before"]!["validTo"].ShouldBeNull();
            ((string?)changes[1]!["after"]!["validTo"]).ShouldNotBeNull();
        }
    }

    [Fact]
    public async Task RF_ADM_004_a_geofence_is_refused_with_the_reason_of_each_field_its_name_and_its_work_site()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        var inactive = await WorkSiteAsync(identity, TenantA, "Inactive");
        var foreign = await WorkSiteAsync(identity, TestDatabase.TenantB.Value, "Active");
        using (hr)
        {
            // A radius under 50 m and a blank name; a polygon that crosses itself; latitude and longitude swapped.
            var small = await SendAsync(hr, HttpMethod.Post, Of(site), Circle(" ", -100.3161m, 25.6866m, 30));
            small.Status.ShouldBe(HttpStatusCode.BadRequest, small.Body.ToJsonString());
            ((string?)small.Body["code"]).ShouldBe("ValidationFailed");
            small.Body["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["name", "radiusM"]);
            var bowTie = await SendAsync(hr, HttpMethod.Post, Of(site), Polygon("Moño", [Octagon[0], Octagon[2], Octagon[6], Octagon[4]]));
            bowTie.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["polygon"]);
            var swapped = await SendAsync(hr, HttpMethod.Post, Of(site), Circle("Al revés", 25.6866m, -100.3161m, 150));
            swapped.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["center"]);
            swapped.Body.ToJsonString().ShouldNotContain("25.6866", Case.Sensitive, "a message never repeats a degree");

            // One active name per work site; the same name on another work site is another zone.
            (await SendAsync(hr, HttpMethod.Post, Of(site), Circle("Edificio", -100.3161m, 25.6866m, 150))).Status.ShouldBe(HttpStatusCode.Created);
            var duplicate = await SendAsync(hr, HttpMethod.Post, Of(site), Circle("Edificio", -100.3150m, 25.6860m, 100));
            duplicate.Status.ShouldBe(HttpStatusCode.Conflict, duplicate.Body.ToJsonString());
            ((string?)duplicate.Body["code"]).ShouldBe("DuplicateGeofenceName");
            var otherSite = await WorkSiteAsync(identity, TenantA, "Active");
            (await SendAsync(hr, HttpMethod.Post, Of(otherSite), Circle("Edificio", -100.3161m, 25.6866m, 150))).Status.ShouldBe(HttpStatusCode.Created);

            // A work site that is not of the organization is not found, whatever tenant it is of, nor are its geofences; an inactive one takes none.
            (await SendAsync(hr, HttpMethod.Post, Of(foreign), Circle("Ajeno", -100.3161m, 25.6866m, 150))).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(hr, HttpMethod.Post, Of(Guid.CreateVersion7()), Circle("Ninguno", -100.3161m, 25.6866m, 150))).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(hr, HttpMethod.Get, Of(foreign))).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(hr, HttpMethod.Get, $"{Geofences}/{Guid.CreateVersion7()}/versions")).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(hr, HttpMethod.Put, $"{Geofences}/{Guid.CreateVersion7()}", Circle("Nada", -100.3161m, 25.6866m, 150), "\"AAAAAAAAAAA\"")).Status
                .ShouldBe(HttpStatusCode.NotFound);
            var closed = await SendAsync(hr, HttpMethod.Post, Of(inactive), Circle("Cerrado", -100.3161m, 25.6866m, 150));
            closed.Status.ShouldBe(HttpStatusCode.Conflict, closed.Body.ToJsonString());
            ((string?)closed.Body["code"]).ShouldBe("ReferenceInactive");

            // The table keeps each version one shape, whatever writes it.
            await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
            var geofence = Guid.CreateVersion7();
            await using (var insert = connection.CreateCommand())
            {
                insert.CommandText = "INSERT INTO org.Geofence (Id, TenantId, WorkSiteId, Name) VALUES (@id, @tenant, @site, N'Fila');";
                insert.Parameters.AddWithValue("@id", geofence);
                insert.Parameters.AddWithValue("@tenant", TenantA);
                insert.Parameters.AddWithValue("@site", site);
                await insert.ExecuteNonQueryAsync(Token);
            }

            foreach (var (values, constraint) in new[]
            {
                ("'Circle', NULL, NULL, 150, '{}', NULL", "CK_GeofenceVersion_Circle"),
                ("'Polygon', 25.6866, -100.3161, NULL, '{}', NULL", "CK_GeofenceVersion_Circle"),
                ("'Circle', 25.6866, -100.3161, 29, '{}', NULL", "CK_GeofenceVersion_RadiusM"),
                ("'Circle', 25.6866, -100.3161, 150, 'no', NULL", "CK_GeofenceVersion_GeoJson"),
                ("'Circle', 25.6866, -100.3161, 150, '{}', '2026-11-30'", "CK_GeofenceVersion_Validity"),
                ("'Circle', 95, -100.3161, 150, '{}', NULL", "CK_GeofenceVersion_Center"),
            })
            {
                await using var insert = connection.CreateCommand();
                insert.CommandText = $"""
                    INSERT INTO org.GeofenceVersion (Id, TenantId, GeofenceId, Shape, CenterLatitude, CenterLongitude, RadiusM, GeoJson, ValidToUtc, Area, ValidFromUtc)
                    VALUES (NEWID(), @tenant, @geofence, {values}, geography::Point(25.6866, -100.3161, 4326), '2026-12-01');
                    """;
                insert.Parameters.AddWithValue("@tenant", TenantA);
                insert.Parameters.AddWithValue("@geofence", geofence);
                (await Should.ThrowAsync<SqlException>(() => insert.ExecuteNonQueryAsync(Token))).Message.ShouldContain(constraint, Case.Sensitive, values);
            }

            // And one open version per geofence: the one a punch is evaluated with (RF-ADM-004 CA2), which the writes read with SingleAsync.
            for (var open = 1; open <= 2; open++)
            {
                await using var insert = connection.CreateCommand();
                insert.CommandText = """
                    INSERT INTO org.GeofenceVersion (Id, TenantId, GeofenceId, Shape, CenterLatitude, CenterLongitude, RadiusM, GeoJson, ValidToUtc, Area, ValidFromUtc)
                    VALUES (NEWID(), @tenant, @geofence, 'Circle', 25.6866, -100.3161, 150, '{}', NULL, geography::Point(25.6866, -100.3161, 4326), '2026-12-01');
                    """;
                insert.Parameters.AddWithValue("@tenant", TenantA);
                insert.Parameters.AddWithValue("@geofence", geofence);
                if (open == 1)
                {
                    (await insert.ExecuteNonQueryAsync(Token)).ShouldBe(1);
                }
                else
                {
                    (await Should.ThrowAsync<SqlException>(() => insert.ExecuteNonQueryAsync(Token))).Message
                        .ShouldContain("UQ_GeofenceVersion_TenantId_GeofenceId_Open", Case.Sensitive, "a second open version of the same geofence");
                }
            }
        }
    }

    [Fact]
    public async Task SEC_028_human_resources_of_one_work_site_draw_its_geofences_and_not_those_of_another()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var own = await WorkSiteAsync(identity, TenantA, "Active");
        var other = await WorkSiteAsync(identity, TenantA, "Active");
        var (hr, _) = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", own);
        using (admin)
        using (hr)
        {
            var theirs = await SendAsync(admin, HttpMethod.Post, Of(other), Circle("Edificio", -100.3161m, 25.6866m, 150));
            theirs.Status.ShouldBe(HttpStatusCode.Created, theirs.Body.ToJsonString());
            var theirPath = $"{Geofences}/{(string)theirs.Body["id"]!}";

            (await SendAsync(hr, HttpMethod.Post, Of(own), Circle("Edificio", -100.3161m, 25.6866m, 150))).Status.ShouldBe(HttpStatusCode.Created);
            var refused = await SendAsync(hr, HttpMethod.Post, Of(other), Circle("Patio", -100.3161m, 25.6866m, 150));
            refused.Status.ShouldBe(HttpStatusCode.Forbidden, refused.Body.ToJsonString());
            (await SendAsync(hr, HttpMethod.Put, theirPath, Circle("Edificio", -100.3161m, 25.6866m, 300), theirs.Etag)).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(hr, HttpMethod.Post, $"{theirPath}/deactivate", ifMatch: theirs.Etag)).Status.ShouldBe(HttpStatusCode.Forbidden);
            (await SendAsync(admin, HttpMethod.Get, $"{theirPath}/versions")).Body["items"]!.AsArray().Count.ShouldBe(1, "nothing changed");
        }
    }

    [Fact]
    public async Task SEC_003_the_geofences_of_another_tenant_are_neither_listed_changed_deactivated_nor_shown_with_their_versions()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var foreignSite = await WorkSiteAsync(identity, TestDatabase.TenantB.Value, "Active");
        var (foreign, etag) = await GeofenceAsync(identity, TestDatabase.TenantB.Value, foreignSite);
        using (admin)
        {
            (await SendAsync(admin, HttpMethod.Get, Of(foreignSite))).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(admin, HttpMethod.Get, $"{Geofences}/{foreign}/versions")).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(admin, HttpMethod.Put, $"{Geofences}/{foreign}", Circle("Mío", -100.3161m, 25.6866m, 300), etag)).Status.ShouldBe(HttpStatusCode.NotFound);
            (await SendAsync(admin, HttpMethod.Post, $"{Geofences}/{foreign}/deactivate", ifMatch: etag)).Status.ShouldBe(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task SEC_024_changing_a_geofence_needs_an_authentication_of_the_last_ten_minutes_and_reading_them_does_not()
    {
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, now);
        var site = await WorkSiteAsync(identity, TenantA, "Active");
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, Roles.HrGeneralist.Code);
        var token = await TokenAsync(identity, user);
        using var fresh = api.CreateClient(token);
        var created = await SendAsync(fresh, HttpMethod.Post, Of(site), Circle("Edificio", -100.3161m, 25.6866m, 150));
        created.Status.ShouldBe(HttpStatusCode.Created, created.Body.ToJsonString());
        var path = $"{Geofences}/{(string)created.Body["id"]!}";

        await using var later = await StartAtAsync(identity, now + Duration.FromMinutes(11));
        using var stale = later.CreateClient(token);
        foreach (var refused in new[]
        {
            await SendAsync(stale, HttpMethod.Post, Of(site), Circle("Patio", -100.3161m, 25.6866m, 150)),
            await SendAsync(stale, HttpMethod.Put, path, Circle("Edificio", -100.3161m, 25.6866m, 300), created.Etag),
            await SendAsync(stale, HttpMethod.Post, $"{path}/deactivate", ifMatch: created.Etag),
        })
        {
            refused.Status.ShouldBe(HttpStatusCode.Unauthorized, refused.Body.ToJsonString());
            ((string?)refused.Body["code"]).ShouldBe("ReauthenticationRequired");
        }

        (await SendAsync(stale, HttpMethod.Get, Of(site))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(stale, HttpMethod.Get, $"{path}/versions")).Status.ShouldBe(HttpStatusCode.OK);
    }

    private static string Of(Guid workSite) => $"/api/v1/work-sites/{workSite}/geofences";

    private static JsonObject Circle(string name, decimal longitude, decimal latitude, int radiusM) => new()
    {
        ["name"] = name,
        ["shape"] = "Circle",
        ["center"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(longitude, latitude) },
        ["radiusM"] = radiusM,
    };

    /// <summary>A polygon of the positions, closed as GeoJSON writes it.</summary>
    private static JsonObject Polygon(string name, decimal[][] positions) => new()
    {
        ["name"] = name,
        ["shape"] = "Polygon",
        ["polygon"] = new JsonObject
        {
            ["type"] = "Polygon",
            ["coordinates"] = new JsonArray(new JsonArray([.. positions.Append(positions[0]).Select(static position => (JsonNode?)new JsonArray(position[0], position[1]))])),
        },
    };

    /// <summary>A work site of a tenant, written as its owner (through RLS), in Monterrey's zone unless it is given another.</summary>
    private static async Task<Guid> WorkSiteAsync(IdentityServer identity, Guid tenant, string status, string timeZone = "America/Monterrey")
    {
        var id = Guid.CreateVersion7();
        await using var connection = await identity.Database.OpenAsync(SharedKernel.TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@id, @tenant, @code, N'Planta', 'Office', @address, @zone, @status);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@zone", timeZone);
        command.Parameters.AddWithValue("@code", "GF-" + id.ToString("N")[..12].ToUpperInvariant());
        command.Parameters.AddWithValue("@address", AddressJson);
        command.Parameters.AddWithValue("@status", status);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>An active geofence with a circle in force on a work site of a tenant, with its ETag.</summary>
    private static async Task<(Guid Id, string Etag)> GeofenceAsync(IdentityServer identity, Guid tenant, Guid site)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await identity.Database.OpenAsync(SharedKernel.TenantId.From(tenant));
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @version TABLE (RowVersion binary(8));
            INSERT INTO org.Geofence (Id, TenantId, WorkSiteId, Name) OUTPUT inserted.RowVersion INTO @version VALUES (@id, @tenant, @site, N'Ajena');
            INSERT INTO org.GeofenceVersion (Id, TenantId, GeofenceId, Shape, CenterLatitude, CenterLongitude, RadiusM, Area, GeoJson, ValidFromUtc)
            VALUES (NEWID(), @tenant, @id, 'Circle', 25.6866, -100.3161, 150, geography::Point(25.6866, -100.3161, 4326), '{}', '2026-12-01');
            SELECT RowVersion FROM @version;
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@site", site);
        var version = (byte[])(await command.ExecuteScalarAsync(Token))!;
        return (id, Infrastructure.Http.EntityTags.Format(version));
    }

    private static Task<ApiServer> StartAtAsync(IdentityServer identity, Instant now) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(now))));

    private static async Task<string> TokenAsync(IdentityServer identity, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return tokens.AccessToken!;
    }

    private static async Task<(HttpClient Client, Guid Person)> PersonAsync(
        IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        return (api.CreateClient(await TokenAsync(identity, user)), user);
    }

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c>) and returns its status, body, <c>Location</c> and <c>ETag</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Location, string? Etag)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.ToString(), response.Headers.ETag?.ToString());
    }

    /// <summary>A clock stopped at one instant, for the age of the authentication.</summary>
    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }
}
