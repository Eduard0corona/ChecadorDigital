using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>The tree of departments and the teams through the API (BLK-F1-002 part 2b; RF-ADM-005, 06 ENT-Department, ENT-Team, 05 §4.6).</summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Departments = "/api/v1/departments";

    private protected const string Teams = "/api/v1/teams";
}

public sealed partial class StructureEndpointsTreeTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task A_department_moves_with_its_subtree_and_its_closure_follows_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var direction = await DepartmentAsync(admin, "DIR", "Dirección comercial");
        var sales = await DepartmentAsync(admin, "VEN", "Ventas", direction.Id);
        var north = await DepartmentAsync(admin, "VEN-NTE", "Ventas Norte", sales.Id);
        var marketing = await DepartmentAsync(admin, "MKT", "Mercadotecnia");

        var (taken, takenBody, _) = await SendAsync(admin, HttpMethod.Post, Departments, Department("VEN", "Otra"));
        taken.ShouldBe(HttpStatusCode.Conflict);
        ((string?)takenBody["code"]).ShouldBe("DuplicateDepartmentCode");
        (await SendAsync(admin, HttpMethod.Post, Departments, Department("NADA", "Huérfana", Guid.CreateVersion7().ToString()))).Status
            .ShouldBe(HttpStatusCode.NotFound, "a parent that does not exist (or is of another tenant) is not found");
        (await SendAsync(admin, HttpMethod.Post, Departments, Department("ventas", "Minúsculas"))).Status.ShouldBe(HttpStatusCode.BadRequest);

        var (_, list, _) = await SendAsync(admin, HttpMethod.Get, Departments);
        list["items"]!.AsArray().Select(static item => ((string)item!["code"]!, (string?)item["parentId"]))
            .ShouldBe([("DIR", null), ("MKT", null), ("VEN", direction.Id), ("VEN-NTE", sales.Id)], "by name, each with its parent");
        (await ClosureAsync(identity.Database, north.Id)).ShouldBe([(north.Id, 0), (sales.Id, 1), (direction.Id, 2)]);

        // Sales moves under marketing with its subtree: the closure of its descendants follows it.
        (await SendAsync(admin, HttpMethod.Post, $"{Departments}/{sales.Id}/move", Move(marketing.Id))).Status
            .ShouldBe(HttpStatusCode.PreconditionRequired, "a move changes the department: it names the version it read");
        var (moved, movedBody, movedEtag) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{sales.Id}/move", Move(marketing.Id), sales.Etag);
        moved.ShouldBe(HttpStatusCode.OK, movedBody.ToJsonString());
        ((string?)movedBody["parentId"]).ShouldBe(marketing.Id);
        movedEtag.ShouldNotBe(sales.Etag);
        (await ClosureAsync(identity.Database, north.Id)).ShouldBe([(north.Id, 0), (sales.Id, 1), (marketing.Id, 2)]);
        (await ClosureAsync(identity.Database, sales.Id)).ShouldBe([(sales.Id, 0), (marketing.Id, 1)]);
        (await SendAsync(admin, HttpMethod.Post, $"{Departments}/{sales.Id}/move", Move(direction.Id), sales.Etag)).Status
            .ShouldBe(HttpStatusCode.PreconditionFailed, "the version the client read is gone");
        var (again, _, againEtag) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{sales.Id}/move", Move(marketing.Id), movedEtag);
        again.ShouldBe(HttpStatusCode.OK);
        againEtag.ShouldBe(movedEtag, "moving it where it already is changes nothing");

        // Never under itself or under one of its descendants.
        var (cycle, cycleBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{marketing.Id}/move", Move(north.Id), marketing.Etag);
        cycle.ShouldBe(HttpStatusCode.BadRequest, cycleBody.ToJsonString());
        cycleBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["parentId"]);
        (await SendAsync(admin, HttpMethod.Post, $"{Departments}/{marketing.Id}/move", Move(marketing.Id), marketing.Etag)).Status.ShouldBe(HttpStatusCode.BadRequest);

        // To the root, and the subtree with it.
        var (root, rootBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{sales.Id}/move", new JsonObject { ["parentId"] = null }, movedEtag);
        root.ShouldBe(HttpStatusCode.OK, rootBody.ToJsonString());
        rootBody["parentId"].ShouldBeNull();
        (await ClosureAsync(identity.Database, north.Id)).ShouldBe([(north.Id, 0), (sales.Id, 1)]);

        // A rename keeps its place.
        var (renamed, renamedBody, _) = await SendAsync(admin, HttpMethod.Put, $"{Departments}/{north.Id}", new JsonObject { ["code"] = "VEN-N", ["name"] = "Norte" }, north.Etag);
        renamed.ShouldBe(HttpStatusCode.OK, renamedBody.ToJsonString());
        ((string?)renamedBody["parentId"]).ShouldBe(sales.Id);
        ((string?)renamedBody["code"]).ShouldBe("VEN-N");

        // Between two branches of one tree: the rows from the ancestors they share stay, with the depth of the new place.
        var digital = await DepartmentAsync(admin, "DIG", "Digital", direction.Id);
        var web = await DepartmentAsync(admin, "DIG-WEB", "Web", digital.Id);
        var east = await DepartmentAsync(admin, "ORI", "Oriente", direction.Id);
        var eastOne = await DepartmentAsync(admin, "ORI-1", "Oriente uno", east.Id);
        (await ClosureAsync(identity.Database, eastOne.Id)).ShouldBe([(eastOne.Id, 0), (east.Id, 1), (direction.Id, 2)]);
        var (branch, branchBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{east.Id}/move", Move(web.Id), east.Etag);
        branch.ShouldBe(HttpStatusCode.OK, branchBody.ToJsonString());
        (await ClosureAsync(identity.Database, east.Id)).ShouldBe([(east.Id, 0), (web.Id, 1), (digital.Id, 2), (direction.Id, 3)]);
        (await ClosureAsync(identity.Database, eastOne.Id)).ShouldBe([(eastOne.Id, 0), (east.Id, 1), (web.Id, 2), (digital.Id, 3), (direction.Id, 4)]);
    }

    [Fact]
    public async Task The_tree_has_ten_levels_under_a_root_and_nothing_new_hangs_from_an_inactive_department()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var chain = new List<(string Id, string Etag)> { await DepartmentAsync(admin, "L00", "Nivel 0") };
        for (var level = 1; level <= 10; level++)
        {
            chain.Add(await DepartmentAsync(admin, $"L{level:00}", $"Nivel {level}", chain[^1].Id));
        }

        var (deep, deepBody, _) = await SendAsync(admin, HttpMethod.Post, Departments, Department("L11", "Nivel 11", chain[^1].Id));
        deep.ShouldBe(HttpStatusCode.BadRequest, deepBody.ToJsonString());
        deepBody["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["parentId"]);

        // A subtree of two levels under level 9 would reach level 11.
        var other = await DepartmentAsync(admin, "OTRA", "Otra raíz");
        await DepartmentAsync(admin, "OTRA-1", "Debajo de otra", other.Id);
        (await SendAsync(admin, HttpMethod.Post, $"{Departments}/{other.Id}/move", Move(chain[9].Id), other.Etag)).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Post, $"{Departments}/{other.Id}/move", Move(chain[8].Id), other.Etag)).Status.ShouldBe(HttpStatusCode.OK, "level 9 and 10");

        // A department with active children stays active; once they are inactive, it goes too, and nothing new hangs from it.
        var (busy, busyBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{chain[9].Id}/deactivate", ifMatch: chain[9].Etag);
        busy.ShouldBe(HttpStatusCode.Conflict, busyBody.ToJsonString());
        ((string?)busyBody["code"]).ShouldBe("DepartmentHasActiveChildren");
        var (leaf, leafBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{chain[10].Id}/deactivate", ifMatch: chain[10].Etag);
        leaf.ShouldBe(HttpStatusCode.OK, leafBody.ToJsonString());
        ((string?)leafBody["status"]).ShouldBe("Inactive");
        var (upper, upperBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{chain[9].Id}/deactivate", ifMatch: chain[9].Etag);
        upper.ShouldBe(HttpStatusCode.OK, "its only child is inactive now: " + upperBody.ToJsonString());
        ((string?)upperBody["status"]).ShouldBe("Inactive");
        (await SendAsync(admin, HttpMethod.Post, $"{Departments}/{chain[10].Id}/deactivate", ifMatch: "\"AAAAAAAAAAA\"")).Status
            .ShouldBe(HttpStatusCode.OK, "deactivating an inactive one is the same answer, whatever version (RFC 9110 §13.1.1)");
        var (_, parentNow, parentEtag) = await SendAsync(admin, HttpMethod.Get, $"{Departments}/{chain[10].Id}");
        ((string?)parentNow["status"]).ShouldBe("Inactive");

        var (under, underBody, _) = await SendAsync(admin, HttpMethod.Post, Departments, Department("NUEVA", "Nueva", chain[10].Id));
        under.ShouldBe(HttpStatusCode.Conflict);
        ((string?)underBody["code"]).ShouldBe("ReferenceInactive");
        var spare = await DepartmentAsync(admin, "SUELTA", "Suelta");
        var (moveUnder, moveUnderBody, _) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{spare.Id}/move", Move(chain[10].Id), spare.Etag);
        moveUnder.ShouldBe(HttpStatusCode.Conflict, moveUnderBody.ToJsonString());
        ((string?)moveUnderBody["code"]).ShouldBe("ReferenceInactive");
        (await SendAsync(admin, HttpMethod.Delete, $"{Departments}/{chain[10].Id}", ifMatch: parentEtag)).Status
            .ShouldBe(HttpStatusCode.MethodNotAllowed, "a department is deactivated, never deleted");
    }

    [Fact]
    public async Task Two_moves_at_once_never_close_a_cycle()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var a = await DepartmentAsync(admin, "A", "A");
        var b = await DepartmentAsync(admin, "B", "B");

        // A under B and B under A, at the same time: the lock of the tree runs them one after the other, and the second one sees the first.
        var results = await Task.WhenAll(
            SendAsync(admin, HttpMethod.Post, $"{Departments}/{a.Id}/move", Move(b.Id), a.Etag),
            SendAsync(admin, HttpMethod.Post, $"{Departments}/{b.Id}/move", Move(a.Id), b.Etag));
        results.Select(static result => result.Status).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.BadRequest]);
        var (_, list, _) = await SendAsync(admin, HttpMethod.Get, Departments);
        list["items"]!.AsArray().Count(static item => item!["parentId"] is null).ShouldBe(1, "one of them is still a root: no cycle");
    }

    [Fact]
    public async Task A_change_of_the_tree_that_waits_too_long_for_another_one_is_told_to_try_again()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);

        // Another change holds the lock of the tree of the tenant past the wait of the API.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = await holder.BeginTransactionAsync(Token);
        await using (var take = holder.CreateCommand())
        {
            take.Transaction = (Microsoft.Data.SqlClient.SqlTransaction)transaction;
            take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
            take.Parameters.AddWithValue("@resource", $"org.DepartmentTree/{TestDatabase.TenantA.Value:N}");
            ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        }

        var (busy, busyBody, _) = await SendAsync(admin, HttpMethod.Post, Departments, Department("ESPERA", "Espera"));
        busy.ShouldBe(HttpStatusCode.Conflict, busyBody.ToJsonString());
        ((string?)busyBody["code"]).ShouldBe("DepartmentTreeBusy");
        await transaction.RollbackAsync(Token);

        (await SendAsync(admin, HttpMethod.Post, Departments, Department("ESPERA", "Espera"))).Status
            .ShouldBe(HttpStatusCode.Created, "the same command, once the other change ends");
    }

    [Fact]
    public async Task Human_resources_change_the_departments_and_teams_of_their_scope_only_and_read_all_of_them()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var direction = await DepartmentAsync(admin, "DIR", "Dirección");
        var sales = await DepartmentAsync(admin, "VEN", "Ventas", direction.Id);
        var marketing = await DepartmentAsync(admin, "MKT", "Mercadotecnia");
        var (_, team, teamEtag) = await SendAsync(admin, HttpMethod.Post, Teams, new JsonObject { ["name"] = "Cierre de mes" });
        var (_, otherTeam, otherTeamEtag) = await SendAsync(admin, HttpMethod.Post, Teams, new JsonObject { ["name"] = "Inventarios" });
        var teamId = (string)team["id"]!;
        var otherTeamId = (string)otherTeam["id"]!;

        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist, "Department", Guid.Parse(direction.Id));
        (await SendAsync(hr, HttpMethod.Get, Departments)).Body["items"]!.AsArray().Count.ShouldBe(3, "the structure is read for the whole tenant");
        var (child, childBody, _) = await SendAsync(hr, HttpMethod.Post, Departments, Department("VEN-SUR", "Ventas Sur", sales.Id));
        child.ShouldBe(HttpStatusCode.Created, "under a descendant of their area: " + childBody.ToJsonString());
        (await SendAsync(hr, HttpMethod.Put, $"{Departments}/{sales.Id}", new JsonObject { ["code"] = "VEN", ["name"] = "Ventas nacionales" }, sales.Etag)).Status
            .ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Post, Departments, Department("RAIZ", "Raíz"))).Status.ShouldBe(HttpStatusCode.Forbidden, "a root is of the whole tenant");
        (await SendAsync(hr, HttpMethod.Put, $"{Departments}/{marketing.Id}", new JsonObject { ["code"] = "MKT", ["name"] = "Otra" }, marketing.Etag)).Status
            .ShouldBe(HttpStatusCode.Forbidden, "another area");
        var southId = (string)childBody["id"]!;
        var southEtag = (string)childBody["etag"]!;
        var (outside, outsideBody, _) = await SendAsync(hr, HttpMethod.Post, $"{Departments}/{southId}/move", Move(marketing.Id), southEtag);
        outside.ShouldBe(HttpStatusCode.Forbidden, "out of their area: " + outsideBody.ToJsonString());
        (await SendAsync(hr, HttpMethod.Post, $"{Departments}/{marketing.Id}/move", Move(sales.Id), marketing.Etag)).Status
            .ShouldBe(HttpStatusCode.Forbidden, "the department that moves is out of their area, even into it");
        (await SendAsync(hr, HttpMethod.Post, $"{Departments}/{southId}/move", new JsonObject { ["parentId"] = null }, southEtag)).Status
            .ShouldBe(HttpStatusCode.Forbidden, "the root is of the whole tenant");
        var (inside, insideBody, insideEtag) = await SendAsync(hr, HttpMethod.Post, $"{Departments}/{southId}/move", Move(direction.Id), southEtag);
        inside.ShouldBe(HttpStatusCode.OK, "within their area: " + insideBody.ToJsonString());
        ((string?)insideBody["parentId"]).ShouldBe(direction.Id);
        (await SendAsync(hr, HttpMethod.Post, $"{Departments}/{marketing.Id}/deactivate", ifMatch: marketing.Etag)).Status
            .ShouldBe(HttpStatusCode.Forbidden, "another area");
        var (deactivated, deactivatedBody, _) = await SendAsync(hr, HttpMethod.Post, $"{Departments}/{southId}/deactivate", ifMatch: insideEtag);
        deactivated.ShouldBe(HttpStatusCode.OK, deactivatedBody.ToJsonString());
        (await SendAsync(hr, HttpMethod.Post, Teams, new JsonObject { ["name"] = "Propio" })).Status.ShouldBe(HttpStatusCode.Forbidden, "a team crosses the tree");
        (await SendAsync(hr, HttpMethod.Put, $"{Teams}/{teamId}", new JsonObject { ["name"] = "Otro nombre" }, teamEtag)).Status.ShouldBe(HttpStatusCode.Forbidden);

        using var leader = await PersonAsync(identity, api, Roles.HrGeneralist, "Team", Guid.Parse(teamId));
        var (renamed, renamedBody, renamedEtag) = await SendAsync(leader, HttpMethod.Put, $"{Teams}/{teamId}", new JsonObject { ["name"] = "Cierre mensual" }, teamEtag);
        renamed.ShouldBe(HttpStatusCode.OK, renamedBody.ToJsonString());
        renamedEtag.ShouldNotBe(teamEtag);
        (await SendAsync(leader, HttpMethod.Put, $"{Teams}/{teamId}", new JsonObject { ["name"] = "Cierre" }, teamEtag)).Status.ShouldBe(HttpStatusCode.PreconditionFailed);
        (await SendAsync(leader, HttpMethod.Put, $"{Teams}/{teamId}", new JsonObject { ["name"] = "Cierre" })).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await SendAsync(leader, HttpMethod.Put, $"{Teams}/{otherTeamId}", new JsonObject { ["name"] = "Otro" }, otherTeamEtag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(leader, HttpMethod.Post, Departments, Department("EQ", "Del equipo", direction.Id))).Status.ShouldBe(HttpStatusCode.Forbidden);

        var (_, teams, _) = await SendAsync(hr, HttpMethod.Get, $"{Teams}?limit=1");
        teams["items"]!.AsArray().Select(static item => (string?)item!["name"]).ShouldBe(["Cierre mensual"]);
        var (_, nextTeams, _) = await SendAsync(hr, HttpMethod.Get, $"{Teams}?limit=1&cursor={Uri.EscapeDataString((string)teams["nextCursor"]!)}");
        nextTeams["items"]!.AsArray().Select(static item => (string?)item!["name"]).ShouldBe(["Inventarios"]);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        (await SendAsync(auditor, HttpMethod.Get, $"{Teams}/{teamId}")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(auditor, HttpMethod.Post, Teams, new JsonObject { ["name"] = "No" })).Status.ShouldBe(HttpStatusCode.Forbidden);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Department(string code, string name, string? parentId = null) => new() { ["code"] = code, ["name"] = name, ["parentId"] = parentId };

    private protected static JsonObject Move(string parentId) => new() { ["parentId"] = parentId };

    /// <summary>Creates a department and returns its id and version.</summary>
    private protected static async Task<(string Id, string Etag)> DepartmentAsync(HttpClient client, string code, string name, string? parentId = null)
    {
        var (status, body, etag) = await SendAsync(client, HttpMethod.Post, Departments, Department(code, name, parentId));
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return ((string)body["id"]!, etag!);
    }

    /// <summary>The ancestors of a department in <c>org.DepartmentClosure</c>, nearest first, with their depth.</summary>
    private protected static async Task<List<(string Ancestor, int Depth)>> ClosureAsync(TestDatabase database, string departmentId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT AncestorId, Depth FROM org.DepartmentClosure WHERE DescendantId = @id ORDER BY Depth;";
        command.Parameters.AddWithValue("@id", Guid.Parse(departmentId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, int)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0).ToString(), reader.GetInt16(1)));
        }

        return rows;
    }
}
