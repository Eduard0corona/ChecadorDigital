using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The members and the leader of a team through the API (BLK-F1-002 part 2d-3; RF-ADM-005, D38): a worker is in several teams at once, each membership
/// has its validity and never overlaps another of the same team, the leader is a worker without a termination, and a termination ends the teams.
/// </summary>
public sealed partial class StructureEndpointsTeamMembersTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_005_D38_a_worker_is_in_several_teams_at_once_and_never_twice_in_the_same_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(hr, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(hr, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        var inventarios = await TeamIdAsync(admin, "Inventarios");
        var members = $"{Teams}/{cierre}/members";

        // The shape: a worker and a first day.
        var (invalid, problem, _) = await SendAsync(hr, HttpMethod.Post, members, new JsonObject { ["validFrom"] = "01/10/2026" });
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["employeeId", "validFrom"], ignoreOrder: true);

        // A member works on the days of the membership: never before the hire (5-jan).
        (await SendAsync(hr, HttpMethod.Post, members, Member(ana, "2026-01-04"))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");

        // D38: the same worker in two teams at once.
        var (added, member, _) = await SendAsync(hr, HttpMethod.Post, members, Member(ana, "2026-10-01"));
        added.ShouldBe(HttpStatusCode.Created, member.ToJsonString());
        ((string?)member["employeeId"]).ShouldBe(ana);
        ((string?)member["displayName"]).ShouldBe("Ana Zamora");
        ((string?)member["validFrom"]).ShouldBe("2026-10-01");
        member["validTo"].ShouldBeNull();
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(ana, "2026-10-01"))).Status.ShouldBe(HttpStatusCode.Created);

        // Never twice in the same team: not while the membership lasts, and not over its history.
        var (twice, conflict, _) = await SendAsync(hr, HttpMethod.Post, members, Member(ana, "2026-10-15"));
        twice.ShouldBe(HttpStatusCode.Conflict);
        ((string?)conflict["code"]).ShouldBe("InvalidStateTransition");
        var leave = $"{members}/{ana}/end";
        (await SendAsync(hr, HttpMethod.Post, leave, new JsonObject { ["validTo"] = "1-nov" })).Body["errors"]!.AsObject().Select(static error => error.Key)
            .ShouldBe(["validTo"]);
        (await SendAsync(hr, HttpMethod.Post, leave, End("2026-10-01"))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");
        var (ended, closed, _) = await SendAsync(hr, HttpMethod.Post, leave, End("2026-11-01"));
        ended.ShouldBe(HttpStatusCode.OK, closed.ToJsonString());
        ((string?)closed["validTo"]).ShouldBe("2026-11-01", "the membership is half-open: 1-nov is the first day out of the team");
        (await SendAsync(hr, HttpMethod.Post, leave, End("2026-11-02"))).Body["code"]!.GetValue<string>().ShouldBe("InvalidStateTransition");
        (await SendAsync(hr, HttpMethod.Post, members, Member(ana, "2026-10-20"))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");
        (await SendAsync(hr, HttpMethod.Post, members, Member(ana, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created, "back the day the last one ended");
        (await SendAsync(hr, HttpMethod.Post, members, Member(bruno, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await MembershipsAsync(identity.Database, ana)).ShouldBe(
            [(cierre, "2026-10-01", "2026-11-01"), (inventarios, "2026-10-01", null), (cierre, "2026-11-01", null)], ignoreOrder: true);

        // The list: by the name of the worker, then the history of each one in order, by pages; the cursor of one team is not valid for another.
        var (_, first, _) = await SendAsync(hr, HttpMethod.Get, $"{members}?limit=2");
        Periods(first).ShouldBe([(bruno, "2026-09-01", null), (ana, "2026-10-01", "2026-11-01")]);
        var cursor = Uri.EscapeDataString((string)first["nextCursor"]!);
        var (_, second, _) = await SendAsync(hr, HttpMethod.Get, $"{members}?limit=2&cursor={cursor}");
        Periods(second).ShouldBe([(ana, "2026-11-01", null)]);
        second["nextCursor"].ShouldBeNull();
        (await SendAsync(hr, HttpMethod.Get, $"{Teams}/{inventarios}/members?cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);

        // What does not exist is 404; reading the members needs Organization.Manage, as the workers.
        (await SendAsync(hr, HttpMethod.Get, $"{Teams}/{Guid.CreateVersion7()}/members")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{Guid.CreateVersion7()}/members", Member(carla, "2026-10-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Post, members, Member(Guid.CreateVersion7().ToString(), "2026-10-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Post, $"{members}/{Guid.CreateVersion7()}/end", End("2026-12-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        (await SendAsync(auditor, HttpMethod.Get, members)).Status.ShouldBe(HttpStatusCode.Forbidden);

        // A scope of a team reaches neither another team nor a worker out of its scope: adding someone never widens it.
        using var scoped = await PersonAsync(identity, api, Roles.HrGeneralist, "Team", Guid.Parse(cierre));
        (await SendAsync(scoped, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(bruno, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(scoped, HttpMethod.Post, members, Member(carla, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await MembershipsAsync(identity.Database, carla)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_ADM_005_the_leader_of_a_team_is_a_worker_without_a_termination()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));

        var (created, team, etag) = await SendAsync(admin, HttpMethod.Post, Teams, LedTeam("Cierre de mes", ana));
        created.ShouldBe(HttpStatusCode.Created, team.ToJsonString());
        ((string?)team["leaderEmployeeId"]).ShouldBe(ana);
        var id = (string)team["id"]!;
        (await MembershipsAsync(identity.Database, ana)).ShouldBeEmpty("leading a team does not make its leader a member of it");
        (await SendAsync(admin, HttpMethod.Post, Teams, LedTeam("Sin responsable", Guid.CreateVersion7().ToString()))).Status.ShouldBe(HttpStatusCode.NotFound);

        var (changed, led, ledEtag) = await SendAsync(hr, HttpMethod.Put, $"{Teams}/{id}", LedTeam("Cierre de mes", bruno), etag);
        changed.ShouldBe(HttpStatusCode.OK, led.ToJsonString());
        ((string?)led["leaderEmployeeId"]).ShouldBe(bruno);
        ledEtag.ShouldNotBe(etag);

        // Whom leaves stays as the leader until human resources name another one (a PUT that repeats the data changes nothing); nobody names them anew.
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{bruno}/terminate", Termination("2026-11-15"))).Status.ShouldBe(HttpStatusCode.OK);
        var (repeated, _, repeatedEtag) = await SendAsync(hr, HttpMethod.Put, $"{Teams}/{id}", LedTeam("Cierre de mes", bruno), ledEtag);
        repeated.ShouldBe(HttpStatusCode.OK);
        repeatedEtag.ShouldBe(ledEtag);
        var (refused, refusal, _) = await SendAsync(admin, HttpMethod.Post, Teams, LedTeam("Inventarios", bruno));
        refused.ShouldBe(HttpStatusCode.Conflict);
        ((string?)refusal["code"]).ShouldBe("InvalidStateTransition");

        var (cleared, unled, clearedEtag) = await SendAsync(hr, HttpMethod.Put, $"{Teams}/{id}", new JsonObject { ["name"] = "Cierre de mes" }, ledEtag);
        cleared.ShouldBe(HttpStatusCode.OK, unled.ToJsonString());
        unled["leaderEmployeeId"].ShouldBeNull("a PUT replaces the team: without a leader, it has none");

        // A PUT that names them anew is refused as the creation is (MINOR of #108: the branch of the PUT had no case of its own).
        var (renamed, rejection, _) = await SendAsync(hr, HttpMethod.Put, $"{Teams}/{id}", LedTeam("Cierre de mes", bruno), clearedEtag);
        renamed.ShouldBe(HttpStatusCode.Conflict);
        ((string?)rejection["code"]).ShouldBe("InvalidStateTransition");
    }

    [Fact]
    public async Task RF_ADM_015_a_termination_ends_the_teams_of_the_worker_and_a_rehire_does_not_bring_them_back()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        var inventarios = await TeamIdAsync(admin, "Inventarios");
        var auditoria = await TeamIdAsync(admin, "Auditoría");
        var calidad = await TeamIdAsync(admin, "Calidad");
        var soporte = await TeamIdAsync(admin, "Soporte");
        var nomina = await TeamIdAsync(admin, "Nómina");
        var cobranza = await TeamIdAsync(admin, "Cobranza");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members", Member(ana, "2026-10-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);

        // The edges of the cut (MINOR of #108): one that starts on the last day keeps that day, one that starts the day after never applied.
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{nomina}/members", Member(ana, "2026-11-15"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cobranza}/members", Member(ana, "2026-11-16"))).Status.ShouldBe(HttpStatusCode.Created);
        foreach (var (team, from, to) in new[] { (auditoria, "2026-09-01", "2027-03-01"), (calidad, "2026-12-01", "2027-01-01"), (soporte, "2026-02-01", "2026-03-01") })
        {
            (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{team}/members", Member(ana, from))).Status.ShouldBe(HttpStatusCode.Created);
            (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{team}/members/{ana}/end", End(to))).Status.ShouldBe(HttpStatusCode.OK);
        }

        // No membership covers a day without relation: the one in force, and the one whose programmed end comes later, end the day after the last day;
        // the ones that would start after it, open or with their end, never applied to a day of the relation; one that ended before stays as it was.
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/terminate", Termination("2026-11-15"))).Status.ShouldBe(HttpStatusCode.OK);
        (await MembershipsAsync(identity.Database, ana)).ShouldBe(
            [(soporte, "2026-02-01", "2026-03-01"), (auditoria, "2026-09-01", "2026-11-16"), (cierre, "2026-10-01", "2026-11-16"), (nomina, "2026-11-15", "2026-11-16")]);
        var (refused, refusal, _) = await SendAsync(hr, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(ana, "2026-11-01"));
        refused.ShouldBe(HttpStatusCode.Conflict);
        ((string?)refusal["code"]).ShouldBe("InvalidStateTransition");

        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/rehire", Rehire(alfa, centro, "E-101", "2027-01-10"))).Status.ShouldBe(HttpStatusCode.OK);
        (await MembershipsAsync(identity.Database, ana)).Count.ShouldBe(4, "a rehire brings no team back");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{auditoria}/members", Member(ana, "2027-01-10"))).Status
            .ShouldBe(HttpStatusCode.Created, "the programmed end of the team she left no longer reaches the new relation");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(ana, "2026-12-01"))).Body["code"]!.GetValue<string>()
            .ShouldBe("EffectiveDateConflict", "a day between the termination and the rehire is no day of a member");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members", Member(ana, "2027-01-10"))).Status.ShouldBe(HttpStatusCode.Created);

        // A transfer to another employer is no interruption (O-1): the person kept working, so a membership starts before it.
        var beta = await EmployerAsync(admin, "XYZ010101AAA");
        var (sur, _) = await WorkSiteAsync(admin, "GDL-01", alfa, beta);
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, sur, kioskOnly: true));
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{bruno}/transfer", Transfer("2026-12-01", beta, sur, "B-001", keepSeniority: true))).Status
            .ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(bruno, "2026-06-01"))).Status.ShouldBe(HttpStatusCode.Created);
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Member(string employeeId, string validFrom) => new() { ["employeeId"] = employeeId, ["validFrom"] = validFrom };

    private protected static JsonObject End(string validTo) => new() { ["validTo"] = validTo };

    private protected static JsonObject LedTeam(string name, string leaderEmployeeId) => new() { ["name"] = name, ["leaderEmployeeId"] = leaderEmployeeId };

    /// <summary>The worker with other names (the rest of <see cref="Worker"/> as it is).</summary>
    private protected static JsonObject Named(JsonObject worker, string givenNames, string familyName)
    {
        var person = worker["person"]!.AsObject();
        person["givenNames"] = givenNames;
        person["familyName"] = familyName;
        person["secondFamilyName"] = null;
        return worker;
    }

    private protected static async Task<string> WorkerIdAsync(HttpClient hr, JsonObject worker)
    {
        var (status, created, _) = await SendAsync(hr, HttpMethod.Post, Employees, worker);
        status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
        return (string)created["id"]!;
    }

    private protected static async Task<string> TeamIdAsync(HttpClient admin, string name)
    {
        var (status, team, _) = await SendAsync(admin, HttpMethod.Post, Teams, new JsonObject { ["name"] = name });
        status.ShouldBe(HttpStatusCode.Created, team.ToJsonString());
        return (string)team["id"]!;
    }

    private protected static List<(string EmployeeId, string ValidFrom, string? ValidTo)> Periods(JsonObject page) =>
        [.. page["items"]!.AsArray().Select(static item => ((string)item!["employeeId"]!, (string)item["validFrom"]!, (string?)item["validTo"]))];

    /// <summary>The memberships of a worker as the database holds them: team, first day and first day out.</summary>
    private protected static async Task<List<(string Team, string From, string? To)>> MembershipsAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT TeamId, ValidFrom, ValidTo FROM org.TeamMembership WHERE EmployeeId = @id ORDER BY ValidFrom, TeamId;";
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
