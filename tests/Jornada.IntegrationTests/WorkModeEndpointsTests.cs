using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The base work modes and the hybrid calendars through the API (BLK-F1-004 part 4e-1; RF-MOD-001, RF-MOD-002, 07 <c>/employees/{employeeId}/work-modes</c>
/// and <c>/hybrid-patterns</c>): real tokens of Jornada.Identity, the endpoints of the Scheduling module in Jornada.Api, the workers and teams of
/// Organization with the scope of the caller, the row-level security of <c>sched</c>, the locks of a worker and of an owner, and the audit log.
/// </summary>
public sealed class WorkModeEndpointsTests(SqlServerFixture sql)
{
    private const string Patterns = "/api/v1/hybrid-patterns";

    private const string MondayAndFriday = """{"Mon":"Remote","Fri":"Remote"}""";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_MOD_001_a_new_mode_closes_the_one_before_on_the_previous_day_and_the_list_answers_which_one_rules_each_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
        var modes = Modes(employee);

        // A worker without modes is on site (SUPUESTO): the list is empty.
        Ids(await PageAsync(admin, modes)).ShouldBeEmpty();

        var key = Guid.NewGuid().ToString();
        var (status, onSite, _, location) = await SendAsync(admin, HttpMethod.Post, modes, Mode("OnSite", "2027-01-04"), key: key);
        status.ShouldBe(HttpStatusCode.Created, onSite.ToJsonString());
        location.ShouldBe($"{modes}?activeOn=2027-01-04");
        ((string?)onSite["employeeId"]).ShouldBe(employee.ToString());
        ((string?)onSite["workMode"]).ShouldBe("OnSite");
        ((string?)onSite["validFrom"]).ShouldBe("2027-01-04");
        ((string?)onSite["validTo"]).ShouldBeNull();
        ((string?)(await SendAsync(admin, HttpMethod.Post, modes, Mode("OnSite", "2027-01-04"), key: key)).Body["id"]).ShouldBe(Id(onSite), "the same Idempotency-Key (07 §1.4)");

        // CA1: from on site to hybrid from 1-feb; CA2: the one before covers up to 31-jan.
        var pattern = await CreatedPatternAsync(admin, Pattern("Employee", employee, MondayAndFriday, "2027-02-01"));
        var hybrid = await CreatedModeAsync(admin, employee, Mode("Hybrid", "2027-02-01", Id(pattern), " ACU-2027-014 "));
        ((string?)hybrid["hybridPatternId"]).ShouldBe(Id(pattern));
        ((string?)hybrid["teleworkAgreementRef"]).ShouldBe("ACU-2027-014", "stored without the spaces around it");
        var history = (await PageAsync(admin, modes))["items"]!.AsArray();
        history.Select(static item => ((string?)item!["workMode"], (string?)item["validFrom"], (string?)item["validTo"]))
            .ShouldBe([("OnSite", "2027-01-04", "2027-02-01"), ("Hybrid", "2027-02-01", (string?)null)]);
        Ids(await PageAsync(admin, $"{modes}?activeOn=2027-01-31")).ShouldBe([Id(onSite)]);
        Ids(await PageAsync(admin, $"{modes}?activeOn=2027-02-01")).ShouldBe([Id(hybrid)]);
        Ids(await PageAsync(admin, $"{modes}?activeOn=2027-01-03")).ShouldBeEmpty("before its first mode, the worker has none");

        // A future change is scheduled (RF-MOD-001); a mode on or before the first day of the last one rewrites the history and is refused.
        var remote = await CreatedModeAsync(admin, employee, Mode("Remote", "2027-06-01"));
        await ExpectConflictAsync(admin, modes, Mode("Field", "2027-06-01"), "EffectiveDateConflict");
        await ExpectConflictAsync(admin, modes, Mode("Field", "2027-03-01"), "EffectiveDateConflict");
        ((string?)(await PageAsync(admin, $"{modes}?activeOn=2027-05-31"))["items"]![0]!["validTo"]).ShouldBe("2027-06-01");

        // By first day, by pages of a cursor that is of this worker and these filters.
        var first = await PageAsync(admin, $"{modes}?limit=2");
        Ids(first).ShouldBe([Id(onSite), Id(hybrid)]);
        var second = await PageAsync(admin, $"{modes}?limit=2&cursor={Uri.EscapeDataString((string)first["nextCursor"]!)}");
        Ids(second).ShouldBe([Id(remote)]);
        ((string?)second["nextCursor"]).ShouldBeNull();
        var other = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
        var (stale, staleBody, _, _) = await SendAsync(admin, HttpMethod.Get, $"{Modes(other)}?limit=2&cursor={Uri.EscapeDataString((string)first["nextCursor"]!)}");
        stale.ShouldBe(HttpStatusCode.BadRequest, "a cursor of another worker");
        Fields(staleBody).ShouldBe(["cursor"]);
    }

    [Fact]
    public async Task A_mode_is_refused_field_by_field_and_by_its_calendar_and_nothing_is_written()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
        var modes = Modes(employee);
        var pattern = await CreatedPatternAsync(admin, Pattern("Employee", employee, MondayAndFriday, "2027-02-01", "2027-07-01"));

        await ExpectInvalidAsync(admin, modes, Mode(null, "2027-02-01"), "workMode");
        await ExpectInvalidAsync(admin, modes, Mode("Telework", "2027-02-01"), "workMode");
        await ExpectInvalidAsync(admin, modes, Mode("Hybrid", "2027-02-01"), "hybridPatternId");
        await ExpectInvalidAsync(admin, modes, Mode("Remote", "2027-02-01", Id(pattern)), "hybridPatternId");
        await ExpectInvalidAsync(admin, modes, Mode("OnSite", "2027-02-01", agreement: "ACU-1"), "teleworkAgreementRef");
        await ExpectInvalidAsync(admin, modes, Mode("Remote", "2027-02-01", agreement: new string('a', 201)), "teleworkAgreementRef");
        await ExpectInvalidAsync(admin, modes, Mode("Remote", "01/02/2027"), "validFrom");

        // The calendar of a hybrid mode exists, rules on its first day and is not that of another worker.
        await ExpectInvalidAsync(admin, modes, Mode("Hybrid", "2027-01-31", Id(pattern)), "hybridPatternId");
        await ExpectInvalidAsync(admin, modes, Mode("Hybrid", "2027-07-01", Id(pattern)), "hybridPatternId");
        await ExpectInvalidAsync(admin, Modes(await EmployeeAsync(identity.Database, TestDatabase.TenantA)), Mode("Hybrid", "2027-02-01", Id(pattern)), "hybridPatternId");
        (await SendAsync(admin, HttpMethod.Post, modes, Mode("Hybrid", "2027-02-01", Guid.CreateVersion7().ToString()))).Status.ShouldBe(HttpStatusCode.NotFound);

        // What 06 does not store is refused, not ignored: the reason of RF-MOD-001 (a proposal to 06).
        var unknown = Mode("Remote", "2027-02-01");
        unknown["reason"] = "Acuerdo firmado";
        (await SendAsync(admin, HttpMethod.Post, modes, unknown)).Status.ShouldBe(HttpStatusCode.BadRequest);

        // A worker that does not exist, and the filters of the list.
        (await SendAsync(admin, HttpMethod.Post, Modes(Guid.CreateVersion7()), Mode("Remote", "2027-02-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, Modes(Guid.CreateVersion7()))).Status.ShouldBe(HttpStatusCode.NotFound);
        foreach (var (query, field) in new[] { ("activeOn=2027-02-30", "activeOn"), ("limit=0", "limit"), ("limit=201", "limit"), ("cursor=x", "cursor") })
        {
            var (status, reply, _, _) = await SendAsync(admin, HttpMethod.Get, $"{modes}?{query}");
            status.ShouldBe(HttpStatusCode.BadRequest, query);
            Fields(reply).ShouldBe([field], query);
        }

        Ids(await PageAsync(admin, modes)).ShouldBeEmpty("nothing was written");
        (await CreatedModeAsync(admin, employee, Mode("Hybrid", "2027-02-01", Id(pattern), "ACU-1")))["workMode"]!.GetValue<string>().ShouldBe("Hybrid");
    }

    [Fact]
    public async Task RF_MOD_002_a_calendar_is_created_read_and_changed_with_its_version_and_never_overlaps_another_of_its_owner()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var team = await TeamAsync(identity.Database, TestDatabase.TenantA);
        var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);

        // Created with its ETag and stored in canonical form: the days from Monday, weeks only for a cycle.
        var (status, created, etag, location) = await SendAsync(admin, HttpMethod.Post, Patterns, Pattern("Team", team, """{"Fri":"Remote","Mon":"Remote"}""", "2027-02-01", "2027-07-01"));
        status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
        location.ShouldBe($"{Patterns}/{Id(created)}");
        etag.ShouldBe((string?)created["etag"]);
        created["weekPattern"]!.ToJsonString().ShouldBe(MondayAndFriday);
        ((string?)created["ownerType"], (string?)created["ownerId"], (string?)created["validFrom"], (string?)created["validTo"])
            .ShouldBe(("Team", team.ToString(), "2027-02-01", "2027-07-01"));
        var path = $"{Patterns}/{Id(created)}";
        var (read, readBody, readTag, _) = await SendAsync(admin, HttpMethod.Get, path);
        read.ShouldBe(HttpStatusCode.OK);
        readTag.ShouldBe(etag);
        readBody.ToJsonString().ShouldBe(created.ToJsonString());

        // No overlap with another calendar of the same team; the day it ends, or another owner, does not overlap.
        await ExpectConflictAsync(admin, Patterns, Pattern("Team", team, MondayAndFriday, "2027-06-30"), "HybridPatternOverlap");
        await ExpectConflictAsync(admin, Patterns, Pattern("Team", team, MondayAndFriday, "2027-01-01", "2027-02-02"), "HybridPatternOverlap");
        var cycle = await CreatedPatternAsync(admin, Pattern("Team", team, """{"weeks":[{"Mon":"Remote"},{"Thu":"Remote","Fri":"Remote"}]}""", "2027-07-01"));
        cycle["weekPattern"]!.ToJsonString().ShouldBe("""{"weeks":[{"Mon":"Remote"},{"Thu":"Remote","Fri":"Remote"}]}""");
        var own = await CreatedPatternAsync(admin, Pattern("Employee", employee, """{"Wed":"Remote"}""", "2027-02-01"));

        // 07 §1.6: without If-Match, 428; with an old version, 412; a change of the days and the period moves the version.
        var edit = Edit("""{"Tue":"Remote","Mon":"Remote"}""", "2027-01-04", "2027-07-01");
        (await SendAsync(admin, HttpMethod.Put, path, edit)).Status.ShouldBe((HttpStatusCode)428);
        var (changed, changedBody, changedTag, _) = await SendAsync(admin, HttpMethod.Put, path, edit, etag);
        changed.ShouldBe(HttpStatusCode.OK, changedBody.ToJsonString());
        changedTag.ShouldNotBe(etag);
        changedBody["weekPattern"]!.ToJsonString().ShouldBe("""{"Mon":"Remote","Tue":"Remote"}""");
        ((string?)changedBody["validFrom"]).ShouldBe("2027-01-04");
        var (old, oldBody, _, _) = await SendAsync(admin, HttpMethod.Put, path, edit, etag);
        old.ShouldBe(HttpStatusCode.PreconditionFailed);
        ((string?)oldBody["code"]).ShouldBe("ConcurrencyConflict");

        // A PUT that repeats it writes nothing and keeps the version; one that runs into the next calendar of the team is refused.
        (await SendAsync(admin, HttpMethod.Put, path, edit, changedTag)).ETag.ShouldBe(changedTag);
        var (overlap, overlapBody, _, _) = await SendAsync(admin, HttpMethod.Put, path, Edit(MondayAndFriday, "2027-01-04", "2027-07-02"), changedTag);
        overlap.ShouldBe(HttpStatusCode.Conflict);
        ((string?)overlapBody["code"]).ShouldBe("HybridPatternOverlap");

        // A hybrid mode that names the calendar keeps its first day inside the period.
        await CreatedModeAsync(admin, employee, Mode("Hybrid", "2027-03-01", Id(own)));
        var ownPath = $"{Patterns}/{Id(own)}";
        var (inUse, inUseBody, _, _) = await SendAsync(admin, HttpMethod.Put, ownPath, Edit("""{"Wed":"Remote"}""", "2027-03-02"), (string)own["etag"]!);
        inUse.ShouldBe(HttpStatusCode.Conflict);
        ((string?)inUseBody["code"]).ShouldBe("EffectiveDateConflict");
        (await SendAsync(admin, HttpMethod.Put, ownPath, Edit("""{"Wed":"Remote","Thu":"Remote"}""", "2027-03-01"), (string)own["etag"]!)).Status.ShouldBe(HttpStatusCode.OK);

        // The list by first day and id, with its filters and pages.
        Ids(await PageAsync(admin, Patterns)).ShouldBe([Id(created), Id(own), Id(cycle)]);
        Ids(await PageAsync(admin, $"{Patterns}?ownerType=Team")).ShouldBe([Id(created), Id(cycle)]);
        Ids(await PageAsync(admin, $"{Patterns}?ownerId={employee}")).ShouldBe([Id(own)], "an id without its kind");
        Ids(await PageAsync(admin, $"{Patterns}?ownerType=Team&ownerId={team}&activeOn=2027-07-01")).ShouldBe([Id(cycle)]);
        Ids(await PageAsync(admin, $"{Patterns}?activeOn=2027-01-31")).ShouldBe([Id(created)]);
        var first = await PageAsync(admin, $"{Patterns}?limit=2");
        Ids(await PageAsync(admin, $"{Patterns}?limit=2&cursor={Uri.EscapeDataString((string)first["nextCursor"]!)}")).ShouldBe([Id(cycle)]);
        (await SendAsync(admin, HttpMethod.Get, $"{Patterns}?ownerType=Employee&ownerId={team}")).Status.ShouldBe(HttpStatusCode.NotFound, "a team is not a worker");
    }

    [Fact]
    public async Task A_calendar_is_refused_field_by_field_with_the_path_of_each_day_and_nothing_is_written()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var team = await TeamAsync(identity.Database, TestDatabase.TenantA);

        await ExpectInvalidAsync(admin, Patterns, Pattern("Department", team, MondayAndFriday, "2027-02-01"), "ownerType");
        await ExpectInvalidAsync(admin, Patterns, Pattern("Team", null, MondayAndFriday, "2027-02-01"), "ownerId");
        await ExpectInvalidAsync(admin, Patterns, Pattern("Team", team, """{"Mon":"OnSite"}""", "2027-02-01"), "weekPattern");
        await ExpectInvalidAsync(admin, Patterns, Pattern("Team", team, """{"Mon":"Remote","Lun":"Remote"}""", "2027-02-01"), "weekPattern.Lun");
        await ExpectInvalidAsync(admin, Patterns, Pattern("Team", team, """{"weeks":[{"Mon":"Remote"},{"Fri":"remote"}]}""", "2027-02-01"), "weekPattern.weeks[1].Fri");
        await ExpectInvalidAsync(admin, Patterns, Pattern("Team", team, """{"weeks":[{"Mon":"Remote"}]}""", "2027-02-01"), "weekPattern.weeks");
        await ExpectInvalidAsync(admin, Patterns, Pattern("Team", team, MondayAndFriday, "2027-2-1"), "validFrom");
        await ExpectInvalidAsync(admin, Patterns, Pattern("Team", team, MondayAndFriday, "2027-02-01", "2027-02-01"), "validTo");
        var unknown = Pattern("Team", team, MondayAndFriday, "2027-02-01");
        unknown["name"] = "Híbrido";
        (await SendAsync(admin, HttpMethod.Post, Patterns, unknown)).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Post, Patterns, Pattern("Team", Guid.CreateVersion7(), MondayAndFriday, "2027-02-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Patterns, Pattern("Employee", team, MondayAndFriday, "2027-02-01"))).Status.ShouldBe(HttpStatusCode.NotFound, "a team is not a worker");

        // A change is refused the same way, and the owner is not one of its fields.
        var pattern = await CreatedPatternAsync(admin, Pattern("Team", team, MondayAndFriday, "2027-02-01"));
        var path = $"{Patterns}/{Id(pattern)}";
        var etag = (string)pattern["etag"]!;
        var (status, reply, _, _) = await SendAsync(admin, HttpMethod.Put, path, Edit("""{"Sun":"Away"}""", "2027-02-01"), etag);
        status.ShouldBe(HttpStatusCode.BadRequest);
        Fields(reply).ShouldBe(["weekPattern.Sun"]);
        var withOwner = Edit(MondayAndFriday, "2027-02-01");
        withOwner["ownerId"] = Guid.CreateVersion7().ToString();
        (await SendAsync(admin, HttpMethod.Put, path, withOwner, etag)).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(admin, HttpMethod.Put, $"{Patterns}/{Guid.CreateVersion7()}", Edit(MondayAndFriday, "2027-02-01"), etag)).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Patterns}/{Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        foreach (var (query, field) in new[] { ("ownerType=team", "ownerType"), ("activeOn=2027-13-01", "activeOn"), ("limit=0", "limit"), ("cursor=x", "cursor") })
        {
            var (listed, listReply, _, _) = await SendAsync(admin, HttpMethod.Get, $"{Patterns}?{query}");
            listed.ShouldBe(HttpStatusCode.BadRequest, query);
            Fields(listReply).ShouldBe([field], query);
        }

        (await SendAsync(admin, HttpMethod.Get, $"{Patterns}?ownerId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        var (_, kept, keptTag, _) = await SendAsync(admin, HttpMethod.Get, path);
        keptTag.ShouldBe(etag, "nothing was written");
        kept["weekPattern"]!.ToJsonString().ShouldBe(MondayAndFriday);
        Ids(await PageAsync(admin, Patterns)).ShouldBe([Id(pattern)]);
    }

    [Fact]
    public async Task The_workers_teams_modes_and_calendars_of_another_tenant_are_not_found()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var database = identity.Database;
        var otherEmployee = await EmployeeAsync(database, TestDatabase.TenantB);
        var otherTeam = await TeamAsync(database, TestDatabase.TenantB);
        var otherPattern = await InsertPatternAsync(database, TestDatabase.TenantB, otherTeam);
        await InsertModeAsync(database, TestDatabase.TenantB, otherEmployee);
        var employee = await EmployeeAsync(database, TestDatabase.TenantA);

        (await SendAsync(admin, HttpMethod.Get, Modes(otherEmployee))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Modes(otherEmployee), Mode("Remote", "2027-02-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Modes(employee), Mode("Hybrid", "2027-02-01", otherPattern.ToString()))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Patterns, Pattern("Employee", otherEmployee, MondayAndFriday, "2027-02-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, Patterns, Pattern("Team", otherTeam, MondayAndFriday, "2027-02-01"))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Patterns}/{otherPattern}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, $"{Patterns}/{otherPattern}", Edit(MondayAndFriday, "2027-03-01"), "\"AAAAAAAAB9E\"")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Get, $"{Patterns}?ownerId={otherTeam}")).Status.ShouldBe(HttpStatusCode.NotFound);
        Ids(await PageAsync(admin, Patterns)).ShouldBeEmpty();

        // The rows of the other tenant are as they were, and it sees none of this one.
        await CreatedModeAsync(admin, employee, Mode("Remote", "2027-02-01"));
        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.WorkModeAssignment WHERE ValidTo IS NULL;")).ShouldBe(1);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sched.HybridPattern WHERE ValidFrom = '2027-01-04';")).ShouldBe(1);
    }

    [Fact]
    public async Task SEC_029_the_modes_follow_the_scope_of_the_caller_and_the_calendars_are_written_over_the_whole_tenant()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var database = identity.Database;
        var site = await WorkSiteAsync(database, TestDatabase.TenantA);
        var inside = await EmployeeAsync(database, TestDatabase.TenantA, site);
        var outside = await EmployeeAsync(database, TestDatabase.TenantA);
        var team = await TeamAsync(database, TestDatabase.TenantA);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hrOfTheSite = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", site);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        using var worker = await PersonAsync(identity, api, Roles.Employee);
        var pattern = await CreatedPatternAsync(admin, Pattern("Team", team, MondayAndFriday, "2027-02-01"));

        // A human resources of a work site reads and assigns the modes of its workers; a worker of another site is out of scope (403), one that does not
        // exist is not found first (404, 07 §2.4).
        var assigned = await CreatedModeAsync(hrOfTheSite, inside, Mode("Hybrid", "2027-02-01", Id(pattern)));
        Ids(await PageAsync(hrOfTheSite, Modes(inside))).ShouldBe([Id(assigned)]);
        var (forbidden, forbiddenBody, _, _) = await SendAsync(hrOfTheSite, HttpMethod.Post, Modes(outside), Mode("Remote", "2027-02-01"));
        forbidden.ShouldBe(HttpStatusCode.Forbidden);
        ((string?)forbiddenBody["code"]).ShouldBe("Forbidden");
        (await SendAsync(hrOfTheSite, HttpMethod.Get, Modes(outside))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hrOfTheSite, HttpMethod.Get, Modes(Guid.CreateVersion7()))).Status.ShouldBe(HttpStatusCode.NotFound);

        // It reads the calendars and does not write them (SUPUESTO, as the templates); the auditor reads; payroll and the worker do not.
        foreach (var reader in new[] { hrOfTheSite, auditor })
        {
            (await SendAsync(reader, HttpMethod.Get, Patterns)).Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(reader, HttpMethod.Get, $"{Patterns}/{Id(pattern)}")).Status.ShouldBe(HttpStatusCode.OK);
        }

        (await SendAsync(auditor, HttpMethod.Get, Modes(inside))).Status.ShouldBe(HttpStatusCode.OK);
        var (scoped, scopedBody, _, _) = await SendAsync(hrOfTheSite, HttpMethod.Post, Patterns, Pattern("Employee", inside, MondayAndFriday, "2027-02-01"));
        scoped.ShouldBe(HttpStatusCode.Forbidden);
        ((string?)scopedBody["code"]).ShouldBe("Forbidden");
        (await SendAsync(hrOfTheSite, HttpMethod.Put, $"{Patterns}/{Id(pattern)}", Edit(MondayAndFriday, "2027-03-01"), (string)pattern["etag"]!)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(auditor, HttpMethod.Post, Modes(inside), Mode("Remote", "2027-06-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(auditor, HttpMethod.Post, Patterns, Pattern("Team", team, MondayAndFriday, "2028-01-03"))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, Modes(inside))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(payroll, HttpMethod.Get, Patterns)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(worker, HttpMethod.Get, $"{Patterns}/{Id(pattern)}")).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(worker, HttpMethod.Post, Modes(inside), Mode("Remote", "2027-06-01"))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // Nothing was written by the refused requests.
        Ids(await PageAsync(admin, Modes(inside))).ShouldBe([Id(assigned)]);
        Ids(await PageAsync(admin, Modes(outside))).ShouldBeEmpty();
        Ids(await PageAsync(admin, Patterns)).ShouldBe([Id(pattern)]);
    }

    [Fact]
    public async Task Two_modes_of_a_worker_or_two_calendars_of_an_owner_sent_at_once_save_one_and_refuse_the_other()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);

        for (var round = 0; round < 5; round++)
        {
            var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
            await CreatedModeAsync(admin, employee, Mode("OnSite", "2027-01-04"));
            var modes = await Task.WhenAll(
                SendAsync(admin, HttpMethod.Post, Modes(employee), Mode("Remote", "2027-02-01")),
                SendAsync(hr, HttpMethod.Post, Modes(employee), Mode("Field", "2027-02-01")));
            modes.Select(static answer => answer.Status).Order().ToList().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], $"round {round}");
            var history = (await PageAsync(admin, Modes(employee)))["items"]!.AsArray();
            history.Select(static item => (string?)item!["validTo"]).ShouldBe(["2027-02-01", null], $"round {round}: no gap and no overlap");

            var team = await TeamAsync(identity.Database, TestDatabase.TenantA);
            var patterns = await Task.WhenAll(
                SendAsync(admin, HttpMethod.Post, Patterns, Pattern("Team", team, MondayAndFriday, "2027-02-01")),
                SendAsync(hr, HttpMethod.Post, Patterns, Pattern("Team", team, """{"Wed":"Remote"}""", "2027-03-01", "2027-04-01")));
            patterns.Select(static answer => answer.Status).Order().ToList().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict], $"round {round}");
            ((string?)patterns.Single(static answer => answer.Status == HttpStatusCode.Conflict).Body["code"]).ShouldBe("HybridPatternOverlap");
        }
    }

    [Fact]
    public async Task A_hybrid_mode_and_a_change_of_its_calendar_sent_at_once_never_leave_the_mode_outside_its_calendar()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var pattern = await CreatedPatternAsync(admin, Pattern("Team", await TeamAsync(identity.Database, TestDatabase.TenantA), MondayAndFriday, "2027-01-04"));
        var path = $"{Patterns}/{Id(pattern)}";
        var etag = (string)pattern["etag"]!;
        (HttpStatusCode Mode, HttpStatusCode Change)[] serial = [(HttpStatusCode.Created, HttpStatusCode.Conflict), (HttpStatusCode.BadRequest, HttpStatusCode.OK)];

        for (var round = 0; round < 5; round++)
        {
            // A hybrid mode from 1-feb with the calendar, and a change of the calendar to start on 1-mar: one waits for the other, never both are saved.
            var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
            var answers = await Task.WhenAll(
                SendAsync(hr, HttpMethod.Post, Modes(employee), Mode("Hybrid", "2027-02-01", Id(pattern))),
                SendAsync(admin, HttpMethod.Put, path, Edit(MondayAndFriday, "2027-03-01"), etag));
            serial.ShouldContain((answers[0].Status, answers[1].Status), $"round {round}: {answers[0].Body.ToJsonString()} {answers[1].Body.ToJsonString()}");
            if (answers[1].Status == HttpStatusCode.OK)
            {
                // The change went first: back to 4-jan for the next round.
                var back = await SendAsync(admin, HttpMethod.Put, path, Edit(MondayAndFriday, "2027-01-04"), answers[1].ETag);
                back.Status.ShouldBe(HttpStatusCode.OK);
                etag = back.ETag!;
            }
            else
            {
                ((string?)answers[1].Body["code"]).ShouldBe("EffectiveDateConflict", $"round {round}");
            }
        }
    }

    [Fact]
    public async Task A_change_that_waits_too_long_for_another_one_of_its_worker_or_owner_is_told_to_try_again()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
        var other = await EmployeeAsync(identity.Database, TestDatabase.TenantA);

        // Another change holds the locks of the modes of the worker and of the calendars of the worker past the wait of the API.
        await using var holder = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = await holder.BeginTransactionAsync(Token);
        foreach (var resource in new[] { $"sched.WorkModeAssignment/{TenantA:N}/{employee:N}", $"sched.HybridPattern/{TenantA:N}/Employee/{employee:N}" })
        {
            await using var take = holder.CreateCommand();
            take.Transaction = (SqlTransaction)transaction;
            take.CommandText = "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @result;";
            take.Parameters.AddWithValue("@resource", resource);
            ((int)(await take.ExecuteScalarAsync(Token))!).ShouldBe(0);
        }

        // Another worker does not wait for it.
        await CreatedModeAsync(admin, other, Mode("Remote", "2027-02-01"));
        await ExpectConflictAsync(admin, Modes(employee), Mode("Remote", "2027-02-01"), "WorkModesBusy");
        await ExpectConflictAsync(admin, Patterns, Pattern("Employee", employee, MondayAndFriday, "2027-02-01"), "WorkModesBusy");
        await transaction.RollbackAsync(Token);

        await CreatedModeAsync(admin, employee, Mode("Remote", "2027-02-01"));
        await CreatedPatternAsync(admin, Pattern("Employee", employee, MondayAndFriday, "2027-02-01"));
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_a_mode_changes_only_its_end_and_never_its_content()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
        await CreatedModeAsync(admin, employee, Mode("Remote", "2027-01-04", agreement: "ACU-1"));
        await CreatedModeAsync(admin, employee, Mode("OnSite", "2027-02-01"));

        // Content-immutable (06 §5.1): not even the owner of the database changes the mode, its worker or its first day; only its end moves.
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        foreach (var change in new[] { "WorkMode = 'Field', TeleworkAgreementRef = NULL", "TeleworkAgreementRef = N'ACU-2'", "ValidFrom = '2027-01-05'", $"EmployeeId = '{Guid.CreateVersion7()}'" })
        {
            (await Should.ThrowAsync<SqlException>(() => ScalarAsync(connection, $"UPDATE sched.WorkModeAssignment SET {change} WHERE WorkMode = 'Remote';"))).Number
                .ShouldBe(51001, change);
        }

        (await ScalarAsync(connection, "UPDATE sched.WorkModeAssignment SET ValidTo = '2027-03-01' WHERE WorkMode = 'Remote'; SELECT @@ROWCOUNT;")).ShouldBe(1);
        (await ScalarAsync(connection, "SELECT WorkMode FROM sched.WorkModeAssignment WHERE ValidFrom = '2027-01-04';")).ShouldBe("Remote");
        (await ScalarAsync(connection, "SELECT TeleworkAgreementRef FROM sched.WorkModeAssignment WHERE ValidFrom = '2027-01-04';")).ShouldBe("ACU-1");
    }

    [Fact]
    public async Task RF_ADM_017_each_mode_and_each_change_of_a_calendar_are_recorded_once_and_chained()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonWithIdAsync(identity, api, Roles.TenantAdmin);
        var (hr, hrId) = await PersonWithIdAsync(identity, api, Roles.HrGeneralist);
        using (admin)
        using (hr)
        {
            var employee = await EmployeeAsync(identity.Database, TestDatabase.TenantA);
            var pattern = await CreatedPatternAsync(admin, Pattern("Employee", employee, MondayAndFriday, "2027-02-01"));
            var onSite = await CreatedModeAsync(hr, employee, Mode("OnSite", "2027-01-04"));
            var hybrid = await CreatedModeAsync(hr, employee, Mode("Hybrid", "2027-02-01", Id(pattern), "ACU-2027-014"));

            // A refused command records nothing: its transaction rolls back; a PUT that repeats the calendar changes nothing and records nothing.
            (await SendAsync(hr, HttpMethod.Post, Modes(employee), Mode("Remote", "2027-02-01"))).Status.ShouldBe(HttpStatusCode.Conflict);
            var path = $"{Patterns}/{Id(pattern)}";
            var same = await SendAsync(admin, HttpMethod.Put, path, Edit(MondayAndFriday, "2027-02-01"), (string)pattern["etag"]!);
            same.Status.ShouldBe(HttpStatusCode.OK);
            (await SendAsync(admin, HttpMethod.Put, path, Edit("""{"Fri":"Remote"}""", "2027-02-01", "2028-01-03"), same.ETag)).Status.ShouldBe(HttpStatusCode.OK);

            var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
            rows.Select(static row => (row.Seq, row.Action, row.EntityType, row.ActorRole)).ShouldBe(
            [
                (1L, "HybridPatternCreated", "HybridPattern", "TenantAdmin"),
                (2L, "WorkModeAssigned", "WorkModeAssignment", "HrGeneralist"),
                (3L, "WorkModeAssigned", "WorkModeAssignment", "HrGeneralist"),
                (4L, "HybridPatternUpdated", "HybridPattern", "TenantAdmin"),
            ]);
            rows.Select(static row => row.ActorUserId).ShouldBe([adminId, hrId, hrId, adminId]);
            rows.Select(static row => row.EntityId).ShouldBe([Id(pattern), Id(onSite), Id(hybrid), Id(pattern)]);

            var created = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
            created.Select(static change => (string)change!["field"]!).ShouldBe(["ownerType", "ownerId", "weekPattern", "validFrom"]);
            // The changes are stored in JCS (its keys sorted), so the pattern is compared as an object, not as text.
            JsonNode.DeepEquals(created[2]!["after"], JsonNode.Parse(MondayAndFriday)).ShouldBeTrue("the pattern as an object");

            var first = JsonNode.Parse(rows[1].ChangesJson!)!.AsArray();
            first.Select(static change => (string)change!["field"]!).ShouldBe(["employeeId", "workMode", "validFrom"]);

            // The new mode and the mode it closed, in one entry: the closed one as a row by its first day.
            var second = JsonNode.Parse(rows[2].ChangesJson!)!.AsArray();
            second.Select(static change => (string)change!["field"]!).ShouldBe(["employeeId", "workMode", "hybridPatternId", "teleworkAgreementRef", "validFrom", "previous.20270104"]);
            second[5]!["before"]!.ToJsonString().ShouldBe("""{"validTo":null}""");
            second[5]!["after"]!.ToJsonString().ShouldBe("""{"validTo":"2027-02-01"}""");

            var updated = JsonNode.Parse(rows[3].ChangesJson!)!.AsArray();
            updated.Select(static change => (string)change!["field"]!).ShouldBe(["weekPattern", "validTo"]);
            ((string?)updated[1]!["after"]).ShouldBe("2028-01-03");

            var verification = AuditChainVerifier.Verify(TenantA, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
            verification.IsValid.ShouldBeTrue(verification.ToString());
        }
    }

    private static string Modes(Guid employee) => $"/api/v1/employees/{employee}/work-modes";

    private static JsonObject Mode(string? workMode, string validFrom, string? hybridPatternId = null, string? agreement = null)
    {
        var draft = new JsonObject { ["workMode"] = workMode, ["validFrom"] = validFrom };
        if (hybridPatternId is not null)
        {
            draft["hybridPatternId"] = hybridPatternId;
        }

        if (agreement is not null)
        {
            draft["teleworkAgreementRef"] = agreement;
        }

        return draft;
    }

    private static JsonObject Pattern(string ownerType, Guid? ownerId, string weekPattern, string validFrom, string? validTo = null)
    {
        var draft = new JsonObject
        {
            ["ownerType"] = ownerType,
            ["ownerId"] = ownerId?.ToString(),
            ["weekPattern"] = JsonNode.Parse(weekPattern),
            ["validFrom"] = validFrom,
        };
        if (validTo is not null)
        {
            draft["validTo"] = validTo;
        }

        return draft;
    }

    private static JsonObject Edit(string weekPattern, string validFrom, string? validTo = null)
    {
        var edit = new JsonObject { ["weekPattern"] = JsonNode.Parse(weekPattern), ["validFrom"] = validFrom };
        if (validTo is not null)
        {
            edit["validTo"] = validTo;
        }

        return edit;
    }

    private static string Id(JsonObject row) => (string)row["id"]!;

    private static List<string> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => (string)item!["id"]!)];

    private static List<string> Fields(JsonObject problem) => [.. problem["errors"]!.AsObject().Select(static error => error.Key)];

    private static async Task<JsonObject> CreatedModeAsync(HttpClient client, Guid employee, JsonObject draft)
    {
        var (status, body, _, _) = await SendAsync(client, HttpMethod.Post, Modes(employee), draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body;
    }

    private static async Task<JsonObject> CreatedPatternAsync(HttpClient client, JsonObject draft)
    {
        var (status, body, _, _) = await SendAsync(client, HttpMethod.Post, Patterns, draft);
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        return body;
    }

    private static async Task<JsonObject> PageAsync(HttpClient client, string path)
    {
        var (status, body, _, _) = await SendAsync(client, HttpMethod.Get, path);
        status.ShouldBe(HttpStatusCode.OK, $"{path}: {body.ToJsonString()}");
        return body;
    }

    private static async Task ExpectInvalidAsync(HttpClient client, string path, JsonObject body, string field)
    {
        var (status, reply, _, _) = await SendAsync(client, HttpMethod.Post, path, body);
        status.ShouldBe(HttpStatusCode.BadRequest, $"{field}: {reply.ToJsonString()}");
        Fields(reply).ShouldBe([field], field);
    }

    private static async Task ExpectConflictAsync(HttpClient client, string path, JsonObject body, string code)
    {
        var (status, reply, _, _) = await SendAsync(client, HttpMethod.Post, path, body);
        status.ShouldBe(HttpStatusCode.Conflict, reply.ToJsonString());
        ((string?)reply["code"]).ShouldBe(code);
    }

    /// <summary>A calendar of a team from 2027-01-04 (as the owner, through RLS).</summary>
    private static async Task<Guid> InsertPatternAsync(TestDatabase database, TenantId tenant, Guid team)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO sched.HybridPattern (Id, TenantId, OwnerType, OwnerId, WeekPatternJson, ValidFrom) VALUES (@id, @tenant, 'Team', @team, @pattern, '2027-01-04');";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@team", team);
        command.Parameters.AddWithValue("@pattern", MondayAndFriday);
        await command.ExecuteNonQueryAsync(Token);
        return id;
    }

    /// <summary>A remote mode of a worker from 2027-01-04 without end (as the owner, through RLS).</summary>
    private static async Task InsertModeAsync(TestDatabase database, TenantId tenant, Guid employee)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO sched.WorkModeAssignment (Id, TenantId, EmployeeId, WorkMode, ValidFrom) VALUES (NEWID(), @tenant, @employee, 'Remote', '2027-01-04');";
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@employee", employee);
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>An active work site of the tenant (as the owner, through RLS).</summary>
    private static async Task<Guid> WorkSiteAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            tenant,
            """
            INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
            VALUES (@id, @tenant, @code, N'Centro', 'Office', N'{}', 'America/Mexico_City', 'Active');
            """,
            id,
            "MOD-" + Random(12));
        return id;
    }

    /// <summary>An active team of the tenant without a leader (as the owner, through RLS).</summary>
    private static async Task<Guid> TeamAsync(TestDatabase database, TenantId tenant)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(database, tenant, "INSERT INTO org.Team (Id, TenantId, Name, Status) VALUES (@id, @tenant, @code, 'Active');", id, "Equipo " + Random(8));
        return id;
    }

    /// <summary>
    /// A worker record of the tenant for the kiosk only (as the owner, through RLS), with an adscription to <paramref name="site"/> since 2026 when given:
    /// what places the worker within the scope of a human resources of that work site.
    /// </summary>
    private static async Task<Guid> EmployeeAsync(TestDatabase database, TenantId tenant, Guid? site = null)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            database,
            tenant,
            """
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@id, @tenant, N'TST', @code, N'TST', 1, 0, 'Active');
            """,
            id,
            "MOD");
        if (site is { } workSite)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom) VALUES (NEWID(), @tenant, @id, @site, '2026-01-01');";
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@site", workSite);
            await command.ExecuteNonQueryAsync(Token);
        }

        return id;
    }

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string text, Guid id, string code)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@code", code);
        await command.ExecuteNonQueryAsync(Token);
    }

    private static string Random(int length) =>
        string.Create(length, "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", static (span, letters) => System.Random.Shared.GetItems(letters.AsSpan(), span));

    private static async Task<object?> ScalarAsync(SqlConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        return await command.ExecuteScalarAsync(Token);
    }

    private static async Task<HttpClient> PersonAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null) =>
        (await PersonWithIdAsync(identity, api, role, scope, scopeId)).Client;

    private static async Task<(HttpClient Client, Guid Person)> PersonWithIdAsync(IdentityServer identity, ApiServer api, Role role, string scope = "Tenant", Guid? scopeId = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, scope, scopeId);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    /// <summary>
    /// A request: a POST carries an <c>Idempotency-Key</c> (a fresh one unless <paramref name="key"/>), a change its <c>If-Match</c> when given. Its status,
    /// its body, its <c>ETag</c> and its <c>Location</c>.
    /// </summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? Location)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? ifMatch = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var etag = response.Headers.TryGetValues("ETag", out var values) ? values.Single() : null;
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), etag, response.Headers.Location?.OriginalString);
    }
}
