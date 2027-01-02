using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The groups of policies through the API (BLK-F1-005 part 5c; RF-ADM-012, RN-220, 07 <c>/policy-groups</c>): the administrator writes a group with its
/// priority and its members, human resources read it, a worker is in several groups at once and never twice in the same one, the impact counts the
/// members in force on a day, and a termination ends the groups.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string PolicyGroups = "/api/v1/policy-groups";
}

public sealed partial class StructureEndpointsPolicyGroupsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_012_an_administrator_writes_a_group_with_its_priority_and_human_resources_read_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);

        var (created, group, etag) = await SendAsync(admin, HttpMethod.Post, PolicyGroups, Group("Tiendas", 10));
        created.ShouldBe(HttpStatusCode.Created, group.ToJsonString());
        var id = (string)group["id"]!;
        etag.ShouldBe((string?)group["etag"]);
        ((string?)group["name"]).ShouldBe("Tiendas");
        ((int)group["priority"]!).ShouldBe(10);
        ((string?)group["membershipMode"]).ShouldBe("Manual", "Manual when absent");
        ((string?)group["status"]).ShouldBe("Active");

        // Human resources read the group (Policy.View) and do not write it (Policy.Configure is the administrator's).
        var (read, readGroup, readEtag) = await SendAsync(hr, HttpMethod.Get, $"{PolicyGroups}/{id}");
        read.ShouldBe(HttpStatusCode.OK);
        readGroup.ToJsonString().ShouldBe(group.ToJsonString());
        readEtag.ShouldBe(etag);
        (await SendAsync(hr, HttpMethod.Post, PolicyGroups, Group("Vendedores", 20))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Put, $"{PolicyGroups}/{id}", Group("Tiendas", 30), etag)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The shape: a name, a priority from 0 to 1000, and the manual membership (the one by rule does not exist yet).
        var (invalid, problem, _) = await SendAsync(admin, HttpMethod.Post, PolicyGroups, new JsonObject { ["name"] = " ", ["membershipMode"] = "Rule" });
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["name", "priority", "membershipMode"], ignoreOrder: true);
        foreach (var priority in new[] { -1, 1001 })
        {
            var (outOfRange, refusal, _) = await SendAsync(admin, HttpMethod.Post, PolicyGroups, Group("Vendedores", priority));
            outOfRange.ShouldBe(HttpStatusCode.BadRequest);
            refusal["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["priority"]);
        }

        (await SendAsync(admin, HttpMethod.Post, PolicyGroups, Group("Vendedores", 0))).Status.ShouldBe(HttpStatusCode.Created, "0 is a priority");

        // A change on the version read keeps the id; the same group changes nothing and keeps the ETag; the ETag of before is stale (412).
        var (changed, priorityGroup, changedEtag) = await SendAsync(admin, HttpMethod.Put, $"{PolicyGroups}/{id}", Group("Tiendas", 1000), etag);
        changed.ShouldBe(HttpStatusCode.OK, priorityGroup.ToJsonString());
        ((string?)priorityGroup["id"]).ShouldBe(id);
        ((int)priorityGroup["priority"]!).ShouldBe(1000);
        changedEtag.ShouldNotBe(etag);
        var (same, _, sameEtag) = await SendAsync(admin, HttpMethod.Put, $"{PolicyGroups}/{id}", Group("Tiendas", 1000), changedEtag);
        same.ShouldBe(HttpStatusCode.OK);
        sameEtag.ShouldBe(changedEtag);
        var (stale, staleProblem, _) = await SendAsync(admin, HttpMethod.Put, $"{PolicyGroups}/{id}", Group("Tiendas", 5), etag);
        stale.ShouldBe(HttpStatusCode.PreconditionFailed, staleProblem.ToJsonString());
        (await SendAsync(admin, HttpMethod.Put, $"{PolicyGroups}/{id}", Group("Tiendas", 5))).Status.ShouldBe((HttpStatusCode)428);

        // The name is unique in the tenant without regard to case, also when a group is renamed.
        var (taken, conflict, _) = await SendAsync(admin, HttpMethod.Post, PolicyGroups, Group("tiendas", 1));
        taken.ShouldBe(HttpStatusCode.Conflict);
        ((string?)conflict["code"]).ShouldBe("DuplicatePolicyGroupName");
        (await SendAsync(admin, HttpMethod.Put, $"{PolicyGroups}/{id}", Group("VENDEDORES", 1000), changedEtag)).Body["code"]!.GetValue<string>()
            .ShouldBe("DuplicatePolicyGroupName");

        // The list: by name, by pages; what does not exist is 404.
        var (_, first, _) = await SendAsync(hr, HttpMethod.Get, $"{PolicyGroups}?limit=1");
        first["items"]!.AsArray().Select(static item => (string)item!["name"]!).ShouldBe(["Tiendas"]);
        var (_, second, _) = await SendAsync(hr, HttpMethod.Get, $"{PolicyGroups}?limit=1&cursor={Uri.EscapeDataString((string)first["nextCursor"]!)}");
        second["items"]!.AsArray().Select(static item => (string)item!["name"]!).ShouldBe(["Vendedores"]);
        second["nextCursor"].ShouldBeNull();
        (await SendAsync(hr, HttpMethod.Get, $"{PolicyGroups}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);

        // Each change is in the audit log as the group's; the PUT that changed nothing and the refused ones record nothing.
        var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        rows.Select(static row => (row.Action, row.EntityType, row.ActorRole)).ShouldBe(
        [
            ("PolicyGroupCreated", "PolicyGroup", "TenantAdmin"),
            ("PolicyGroupCreated", "PolicyGroup", "TenantAdmin"),
            ("PolicyGroupUpdated", "PolicyGroup", "TenantAdmin"),
        ]);
        rows[0].EntityId.ShouldBe(id);
        JsonNode.Parse(rows[0].ChangesJson!)!.AsArray().Select(static change => (string)change!["field"]!).ShouldBe(["name", "priority", "membershipMode", "status"]);
        var update = JsonNode.Parse(rows[2].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)update["field"]).ShouldBe("priority");
        ((int)update["before"]!).ShouldBe(10);
        ((int)update["after"]!).ShouldBe(1000);
    }

    [Fact]
    public async Task RF_ADM_012_a_worker_is_in_several_groups_at_once_and_never_twice_in_the_same_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var tiendas = await PolicyGroupIdAsync(admin, "Tiendas", 10);
        var vendedores = await PolicyGroupIdAsync(admin, "Vendedores", 20);
        var members = $"{PolicyGroups}/{tiendas}/members";

        // The shape: a worker and a first day; a member works on the days of the membership, never before the hire (5-jan).
        var (invalid, problem, _) = await SendAsync(admin, HttpMethod.Post, members, new JsonObject { ["validFrom"] = "01/10/2026" });
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["employeeId", "validFrom"], ignoreOrder: true);
        (await SendAsync(admin, HttpMethod.Post, members, Member(ana, "2026-01-04"))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");

        // The administrator adds the members (Policy.Configure); human resources do not.
        (await SendAsync(hr, HttpMethod.Post, members, Member(ana, "2026-10-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        var (added, member, _) = await SendAsync(admin, HttpMethod.Post, members, Member(ana, "2026-10-01"));
        added.ShouldBe(HttpStatusCode.Created, member.ToJsonString());
        ((string?)member["employeeId"]).ShouldBe(ana);
        ((string?)member["displayName"]).ShouldBe("Ana Zamora");
        ((string?)member["validFrom"]).ShouldBe("2026-10-01");
        member["validTo"].ShouldBeNull();
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{vendedores}/members", Member(ana, "2026-10-01"))).Status
            .ShouldBe(HttpStatusCode.Created, "a worker is in several groups at once (RN-220 orders them by priority)");

        // Never twice in the same group: not while the membership lasts, and not over its history.
        (await SendAsync(admin, HttpMethod.Post, members, Member(ana, "2026-10-15"))).Body["code"]!.GetValue<string>().ShouldBe("InvalidStateTransition");
        var leave = $"{members}/{ana}/end";
        (await SendAsync(hr, HttpMethod.Post, leave, End("2026-11-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(admin, HttpMethod.Post, leave, End("2026-10-01"))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");
        var (ended, closed, _) = await SendAsync(admin, HttpMethod.Post, leave, End("2026-11-01"));
        ended.ShouldBe(HttpStatusCode.OK, closed.ToJsonString());
        ((string?)closed["validTo"]).ShouldBe("2026-11-01");
        (await SendAsync(admin, HttpMethod.Post, leave, End("2026-11-02"))).Body["code"]!.GetValue<string>().ShouldBe("InvalidStateTransition");
        (await SendAsync(admin, HttpMethod.Post, members, Member(ana, "2026-10-20"))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");
        (await SendAsync(admin, HttpMethod.Post, members, Member(ana, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created, "back the day the last one ended");
        (await SendAsync(admin, HttpMethod.Post, members, Member(bruno, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await GroupMembershipsAsync(identity.Database, ana)).ShouldBe(
            [(tiendas, "2026-10-01", "2026-11-01"), (vendedores, "2026-10-01", null), (tiendas, "2026-11-01", null)], ignoreOrder: true);

        // The list shows workers: human resources read it with Organization.Manage over their scope, by name and then the history of each one; the auditor
        // does not, as the members of a team.
        var (_, first, _) = await SendAsync(hr, HttpMethod.Get, $"{members}?limit=2");
        Periods(first).ShouldBe([(bruno, "2026-09-01", null), (ana, "2026-10-01", "2026-11-01")]);
        var cursor = Uri.EscapeDataString((string)first["nextCursor"]!);
        var (_, second, _) = await SendAsync(hr, HttpMethod.Get, $"{members}?limit=2&cursor={cursor}");
        Periods(second).ShouldBe([(ana, "2026-11-01", null)]);
        (await SendAsync(hr, HttpMethod.Get, $"{PolicyGroups}/{vendedores}/members?cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        (await SendAsync(auditor, HttpMethod.Get, members)).Status.ShouldBe(HttpStatusCode.Forbidden);
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members", Member(bruno, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        using var scoped = await PersonAsync(identity, api, Roles.HrGeneralist, "Team", Guid.Parse(cierre));
        var (_, inScope, _) = await SendAsync(scoped, HttpMethod.Get, members);
        Periods(inScope).ShouldBe([(bruno, "2026-09-01", null)], "only the workers in the scope of the caller appear");

        // What does not exist is 404.
        (await SendAsync(hr, HttpMethod.Get, $"{PolicyGroups}/{Guid.CreateVersion7()}/members")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{Guid.CreateVersion7()}/members", Member(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, members, Member(Guid.CreateVersion7().ToString(), "2026-10-01"))).Status.ShouldBe(HttpStatusCode.NotFound);

        // Each change is an entry of the worker, with the membership as one field: the group and its first day.
        var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        var added1 = rows.First(row => row.Action == "PolicyGroupMemberAdded");
        (added1.EntityType, added1.EntityId).ShouldBe(("Employee", ana));
        var change = JsonNode.Parse(added1.ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)change["field"]).ShouldBe($"policyGroup.{Guid.Parse(tiendas):N}.20261001");
        change["after"]!.ToJsonString().ShouldBe($$"""{"policyGroupId":"{{tiendas}}","source":"Manual","validFrom":"2026-10-01"}""");
        rows.Count(static row => row.Action == "PolicyGroupMemberEnded").ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_012_CA1_the_impact_of_a_change_counts_the_members_in_force_on_its_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, centro, kioskOnly: true));
        var dora = await WorkerIdAsync(hr, Worker("E-004", alfa, centro, kioskOnly: true));
        var tiendas = await PolicyGroupIdAsync(admin, "Tiendas", 10);
        var vendedores = await PolicyGroupIdAsync(admin, "Vendedores", 20);
        var members = $"{PolicyGroups}/{tiendas}/members";
        foreach (var (worker, from) in new[] { (ana, "2026-10-01"), (bruno, "2026-11-01"), (carla, "2026-10-01"), (dora, "2026-09-01") })
        {
            (await SendAsync(admin, HttpMethod.Post, members, Member(worker, from))).Status.ShouldBe(HttpStatusCode.Created);
        }

        (await SendAsync(admin, HttpMethod.Post, $"{members}/{dora}/end", End("2026-10-10"))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{vendedores}/members", Member(bruno, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{carla}/terminate", Termination("2026-10-20"))).Status.ShouldBe(HttpStatusCode.OK);

        // The members in force that day with a relation in force that day: the last day worked counts, the first day out of a membership does not.
        foreach (var (day, expected) in new[] { ("2026-09-15", 1), ("2026-10-10", 2), ("2026-10-20", 2), ("2026-10-21", 1), ("2026-11-05", 2) })
        {
            var (status, impact, _) = await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{tiendas}/impact", new JsonObject { ["date"] = day });
            status.ShouldBe(HttpStatusCode.OK, impact.ToJsonString());
            ((string?)impact["policyGroupId"]).ShouldBe(tiendas);
            ((string?)impact["date"]).ShouldBe(day);
            ((int)impact["employees"]!).ShouldBe(expected, day);
        }

        // It is the administrator's, before saving a change; a day that is not one is 400 and a group that does not exist, 404.
        (await SendAsync(hr, HttpMethod.Post, $"{PolicyGroups}/{tiendas}/impact", new JsonObject { ["date"] = "2026-11-05" })).Status
            .ShouldBe(HttpStatusCode.Forbidden);
        var (invalid, problem, _) = await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{tiendas}/impact", new JsonObject { ["date"] = "5-nov" });
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["date"]);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{Guid.CreateVersion7()}/impact", new JsonObject { ["date"] = "2026-11-05" })).Status
            .ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RF_ADM_015_a_termination_ends_the_groups_of_the_worker_and_a_rehire_does_not_bring_them_back()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var tiendas = await PolicyGroupIdAsync(admin, "Tiendas", 10);
        var vendedores = await PolicyGroupIdAsync(admin, "Vendedores", 20);
        var nocturno = await PolicyGroupIdAsync(admin, "Nocturno", 30);
        var temporada = await PolicyGroupIdAsync(admin, "Temporada", 40);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{tiendas}/members", Member(ana, "2026-10-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{temporada}/members", Member(ana, "2026-10-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{temporada}/members/{ana}/end", End("2026-12-01"))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{vendedores}/members", Member(ana, "2026-11-16"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{nocturno}/members", Member(ana, "2026-02-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{nocturno}/members/{ana}/end", End("2026-03-01"))).Status.ShouldBe(HttpStatusCode.OK);

        // The one in force ends the day after the last day, and so does the one that had an end after it; the one that would start after it never applied,
        // so it goes away; the one that ended before stays.
        var (terminated, _, _) = await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/terminate", Termination("2026-11-15"));
        terminated.ShouldBe(HttpStatusCode.OK);
        (await GroupMembershipsAsync(identity.Database, ana)).ShouldBe(
            [(nocturno, "2026-02-01", "2026-03-01"), (tiendas, "2026-10-01", "2026-11-16"), (temporada, "2026-10-01", "2026-11-16")], ignoreOrder: true);
        var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        var termination = JsonNode.Parse(rows.Last(static row => row.Action == "EmployeeTerminated").ChangesJson!)!.AsArray()
            .Select(static change => (string)change!["field"]!).Where(static field => field.StartsWith("policyGroup.", StringComparison.Ordinal)).ToList();
        termination.ShouldBe(
            [$"policyGroup.{Guid.Parse(tiendas):N}.20261001", $"policyGroup.{Guid.Parse(temporada):N}.20261001", $"policyGroup.{Guid.Parse(vendedores):N}.20261116"],
            ignoreOrder: true);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{vendedores}/members", Member(ana, "2026-11-01"))).Body["code"]!.GetValue<string>()
            .ShouldBe("InvalidStateTransition");

        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/rehire", Rehire(alfa, centro, "E-101", "2027-01-10"))).Status.ShouldBe(HttpStatusCode.OK);
        (await GroupMembershipsAsync(identity.Database, ana)).Count.ShouldBe(3, "a rehire brings no group back");
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{tiendas}/members", Member(ana, "2026-12-01"))).Body["code"]!.GetValue<string>()
            .ShouldBe("EffectiveDateConflict", "a day between the termination and the rehire is no day of a member");
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{tiendas}/members", Member(ana, "2027-01-10"))).Status.ShouldBe(HttpStatusCode.Created);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Group(string name, int priority) => new() { ["name"] = name, ["priority"] = priority };

    private protected static async Task<string> PolicyGroupIdAsync(HttpClient admin, string name, int priority)
    {
        var (status, group, _) = await SendAsync(admin, HttpMethod.Post, PolicyGroups, Group(name, priority));
        status.ShouldBe(HttpStatusCode.Created, group.ToJsonString());
        return (string)group["id"]!;
    }

    /// <summary>The memberships of a worker in groups of policies as the database holds them: group, first day and first day out.</summary>
    private protected static async Task<List<(string Group, string From, string? To)>> GroupMembershipsAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PolicyGroupId, ValidFrom, ValidTo FROM org.PolicyGroupMembership WHERE EmployeeId = @id ORDER BY ValidFrom, PolicyGroupId;";
        command.Parameters.AddWithValue("@id", Guid.Parse(employeeId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, string, string?)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0).ToString(), Day(reader.GetDateTime(1)), reader.IsDBNull(2) ? null : Day(reader.GetDateTime(2))));
        }

        return rows;

        static string Day(DateTime value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }
}
