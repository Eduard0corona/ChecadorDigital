using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The real scope of a permission over the workers (BLK-F1-002 part 2e-3; 05 §4.6, 07 §2.3, RF-ADM-011, D38): who is adscribed where today, the subtree of a
/// department, the members of a team, the direct reports of a manager in the closure, and the own records of a person through the employee record of their
/// membership. The endpoints of the workers answer 403 outside the scope (RF-ADM-011 CA2); the probe of a permission over one employee answers 404.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string ProbeEmployees = ApiServer.PermissionProbePath + "/employees";

    // Today for these tests: 3-dec-2026 at noon in Mexico City and Monterrey (18:00 UTC), 10:00 in Tijuana.
    private protected static readonly Instant ScopeToday = Instant.FromUtc(2026, 12, 3, 18, 0);
}

public sealed partial class StructureEndpointsScopeTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_011_CA2_human_resources_of_the_work_site_of_Monterrey_get_403_for_a_worker_of_Guadalajara()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var monterrey = await SiteAsync(admin, "MTY-01", "19", employer);
        var guadalajara = await SiteAsync(admin, "GDL-01", "14", employer);
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", employer, monterrey, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", employer, guadalajara, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("E-003", employer, guadalajara, kioskOnly: true), "Carla", "Mena"));
        var dario = await WorkerIdAsync(admin, Named(Worker("E-004", employer, guadalajara, kioskOnly: true), "Darío", "Luna"));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(monterrey));

        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{ana}")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{bruno}")).Status.ShouldBe(HttpStatusCode.Forbidden, "CA2");
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{bruno}/assignments")).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{bruno}/manager")).Status.ShouldBe(HttpStatusCode.Forbidden);
        Ids((await SendAsync(hr, HttpMethod.Get, Employees)).Body).ShouldBe([ana]);

        // Nor does it change one: neither their data, nor their adscription, nor their relation.
        var (_, _, brunoEtag) = await SendAsync(admin, HttpMethod.Get, $"{Employees}/{bruno}");
        var person = Named(Worker("E-002", employer, guadalajara, kioskOnly: true), "Beto", "Arias")["person"]!.DeepClone().AsObject();
        (await SendAsync(hr, HttpMethod.Put, $"{Employees}/{bruno}", person, ifMatch: brunoEtag)).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{dario}/assignments", Assignment("2026-12-03", monterrey))).Status
            .ShouldBe(HttpStatusCode.Forbidden, "a worker of the scope is not won by moving them into it");
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{dario}/terminate", Termination("2026-11-30"))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // A worker who moves today is in the new unit today; one who moves on a later day changes units that day, not before.
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{carla}/assignments", Assignment("2026-12-03", monterrey))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{bruno}/assignments", Assignment("2026-12-10", monterrey))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{carla}")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{bruno}")).Status.ShouldBe(HttpStatusCode.Forbidden, "adscribed to Monterrey from the 10th");
        Ids((await SendAsync(hr, HttpMethod.Get, Employees)).Body).ShouldBe([carla, ana], "by family name");
        await using (var tenth = await StartAtAsync(identity, Instant.FromUtc(2026, 12, 10, 18, 0)))
        {
            using var hrOnTheTenth = await PersonAsync(identity, tenth, Roles.HrGeneralist, "WorkSite", Guid.Parse(monterrey));
            (await SendAsync(hrOnTheTenth, HttpMethod.Get, $"{Employees}/{bruno}")).Status.ShouldBe(HttpStatusCode.OK, "the 10th");
            using var hrOfGuadalajara = await PersonAsync(identity, tenth, Roles.HrGeneralist, "WorkSite", Guid.Parse(guadalajara));
            Ids((await SendAsync(hrOfGuadalajara, HttpMethod.Get, Employees)).Body).ShouldBe([dario], "Bruno and Carla left Guadalajara");
        }

        // A worker who left stays in the unit of their last adscription: human resources there still sees them (and would rehire them).
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{ana}/terminate", Termination("2026-11-30"))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{ana}")).Status.ShouldBe(HttpStatusCode.OK);
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?status=Terminated")).Body).ShouldBe([ana]);
    }

    [Fact]
    public async Task The_adscription_of_today_is_the_one_that_started_at_its_work_site_today_in_the_zone_of_that_work_site()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var mexico = await SiteAsync(admin, "CDMX-01", "09", employer);
        var tijuana = await SiteAsync(admin, "TIJ-01", "02", employer);
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", employer, tijuana, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", employer, mexico, kioskOnly: true), "Bruno", "Arias"));
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{ana}/assignments", Assignment("2026-12-04", mexico))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{bruno}/assignments", Assignment("2026-12-04", tijuana))).Status.ShouldBe(HttpStatusCode.Created);

        // 4-dec at 00:30 in Mexico City is still 3-dec at 22:30 in Tijuana: Ana is in Mexico City already, and Bruno is not in Tijuana yet.
        await using var midnight = await StartAtAsync(identity, Instant.FromUtc(2026, 12, 4, 6, 30));
        using var hrOfMexico = await PersonAsync(identity, midnight, Roles.HrGeneralist, "WorkSite", Guid.Parse(mexico));
        using var hrOfTijuana = await PersonAsync(identity, midnight, Roles.HrGeneralist, "WorkSite", Guid.Parse(tijuana));
        Ids((await SendAsync(hrOfMexico, HttpMethod.Get, Employees)).Body).ShouldBe([bruno, ana]);
        Ids((await SendAsync(hrOfTijuana, HttpMethod.Get, Employees)).Body).ShouldBeEmpty();
        (await SendAsync(hrOfMexico, HttpMethod.Get, $"{Employees}/{ana}")).Body["assignment"]!["workSiteId"]!.GetValue<string>()
            .ShouldBe(mexico, "the view of the worker says the same");
    }

    [Fact]
    public async Task Human_resources_of_an_employer_a_department_or_a_team_reach_the_workers_there_today_and_a_department_its_subtree()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var beta = await EmployerAsync(admin, "BET990101AB2");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", alfa, beta);
        var (ventas, _) = await DepartmentAsync(admin, "VTA", "Ventas");
        var (norte, _) = await DepartmentAsync(admin, "VTA-N", "Ventas norte", ventas);
        var (marketing, _) = await DepartmentAsync(admin, "MKT", "Marketing");
        var ana = await WorkerIdAsync(admin, InDepartment(Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"), norte));
        var bruno = await WorkerIdAsync(admin, InDepartment(Named(Worker("B-001", beta, centro, kioskOnly: true), "Bruno", "Arias"), marketing));
        var carla = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        var inventarios = await TeamIdAsync(admin, "Inventarios");
        (await SendAsync(admin, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(bruno, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, $"{Teams}/{inventarios}/members", Member(carla, "2026-12-10"))).Status.ShouldBe(HttpStatusCode.Created);

        using var hrOfAlfa = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(alfa));
        using var hrOfVentas = await PersonAsync(identity, api, Roles.HrGeneralist, "Department", Guid.Parse(ventas));
        using var hrOfInventarios = await PersonAsync(identity, api, Roles.HrGeneralist, "Team", Guid.Parse(inventarios));
        Ids((await SendAsync(hrOfAlfa, HttpMethod.Get, Employees)).Body).ShouldBe([carla, ana], "the employer of the relation of the adscription of today");
        Ids((await SendAsync(hrOfVentas, HttpMethod.Get, Employees)).Body).ShouldBe([ana], "Ventas norte is under Ventas");
        Ids((await SendAsync(hrOfInventarios, HttpMethod.Get, Employees)).Body).ShouldBe([bruno], "Carla joins on the 10th");
        (await SendAsync(hrOfVentas, HttpMethod.Get, $"{Employees}/{bruno}")).Status.ShouldBe(HttpStatusCode.Forbidden);

        // A transfer to another employer moves the worker on its day; a membership that ends today leaves the team today (its end is the first day out).
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{bruno}/transfer", Transfer("2026-12-03", alfa, centro, "E-003", keepSeniority: true))).Status
            .ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Post, $"{Teams}/{inventarios}/members/{bruno}/end", End("2026-12-03"))).Status.ShouldBe(HttpStatusCode.OK);
        Ids((await SendAsync(hrOfAlfa, HttpMethod.Get, Employees)).Body).ShouldBe([bruno, carla, ana]);
        Ids((await SendAsync(hrOfVentas, HttpMethod.Get, Employees)).Body).ShouldBe([ana], "the transfer adscribed Bruno without a department");
        Ids((await SendAsync(hrOfInventarios, HttpMethod.Get, Employees)).Body).ShouldBeEmpty();
        using var hrOfBeta = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(beta));
        (await SendAsync(hrOfBeta, HttpMethod.Get, $"{Employees}/{bruno}")).Status.ShouldBe(HttpStatusCode.Forbidden, "Bruno left beta today");
    }

    [Fact]
    public async Task D38_the_direct_manager_is_derived_from_the_closure_and_reaches_their_direct_reports_and_a_worker_their_own_records()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        var dario = await WorkerIdAsync(admin, Named(Worker("E-004", alfa, centro, kioskOnly: true), "Darío", "Luna"));
        var elena = await WorkerIdAsync(admin, Named(Worker("E-005", alfa, centro, kioskOnly: true), "Elena", "Paz"));
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(carla), Manager(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(dario), Manager(bruno, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);

        // Ana holds no assigned role: Manager comes from her direct reports, and with it Timesheet.View over her team (T), not over herself.
        using var anaClient = await LinkedPersonAsync(identity, api, ana);
        (await RolesAsync(anaClient)).ShouldBe(["Manager"]);
        (await ProbeAsync(anaClient, bruno)).ShouldBe(HttpStatusCode.OK);
        (await ProbeAsync(anaClient, carla)).ShouldBe(HttpStatusCode.OK);
        (await ProbeAsync(anaClient, dario)).ShouldBe(HttpStatusCode.NotFound, "SUPUESTO: the direct reports only (02 §5.2, until a policy asks for the chain)");
        (await ProbeAsync(anaClient, elena)).ShouldBe(HttpStatusCode.NotFound);
        (await ProbeAsync(anaClient, ana)).ShouldBe(HttpStatusCode.NotFound, "a manager reaches their reports, not themselves: S comes with the role Employee");
        (await SendAsync(anaClient, HttpMethod.Get, $"{Employees}/{bruno}")).Status.ShouldBe(HttpStatusCode.Forbidden, "a manager does not hold Organization.Manage");

        // A change of manager moves the team at once (the closure is read on every query), even while the derived role is in the cache.
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(carla), Manager(elena, "2026-12-03"))).Status.ShouldBe(HttpStatusCode.Created);
        (await ProbeAsync(anaClient, carla)).ShouldBe(HttpStatusCode.NotFound);
        (await ProbeAsync(anaClient, bruno)).ShouldBe(HttpStatusCode.OK);

        // Without direct reports there is no Manager; a worker reaches their own records through the employee record of their membership, and only them.
        using var darioClient = await LinkedPersonAsync(identity, api, dario, Roles.Employee);
        (await RolesAsync(darioClient)).ShouldBe(["Employee"]);
        (await ProbeAsync(darioClient, dario)).ShouldBe(HttpStatusCode.OK);
        (await ProbeAsync(darioClient, bruno)).ShouldBe(HttpStatusCode.NotFound, "the worker does not reach their manager");
        using var unlinked = await PersonAsync(identity, api, Roles.Employee, "Self");
        (await ProbeAsync(unlinked, dario)).ShouldBe(HttpStatusCode.NotFound, "a person without an employee record has no own records");
        using var noReports = await LinkedPersonAsync(identity, api, carla);
        (await RolesAsync(noReports)).ShouldBeEmpty();
        (await ProbeAsync(noReports, carla)).ShouldBe(HttpStatusCode.Forbidden, "no role, no permission");

        // The link counts only while the membership is active.
        var suspended = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(suspended, TenantA);
        await LinkEmployeeAsync(identity.Database, suspended, elena);
        await ApiServer.GrantAsync(identity.Database, TenantA, suspended, Roles.Employee.Code, "Self");
        using var elenaClient = await ClientAsync(identity, api, suspended);
        (await ProbeAsync(elenaClient, elena)).ShouldBe(HttpStatusCode.OK);
        (await RolesAsync(elenaClient)).ShouldBe(["Manager", "Employee"], ignoreOrder: true, "Elena manages Carla since today");
        await identity.SetMembershipStatusAsync(suspended, TenantA, MembershipStatus.Suspended);
        (await ProbeAsync(elenaClient, elena)).ShouldBe(HttpStatusCode.NotFound, "her roles still count, but a suspended member has no employee record");
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static Task<ApiServer> StartAtAsync(IdentityServer identity, Instant now) =>
        ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(now))));

    /// <summary>A work site of the employer in a state (its zone follows the state: 02 Tijuana, 09 and 14 Mexico City, 19 Monterrey).</summary>
    private protected static async Task<string> SiteAsync(HttpClient admin, string code, string state, string employerId)
    {
        var (status, site, _) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft(code, state, [employerId]));
        status.ShouldBe(HttpStatusCode.Created, site.ToJsonString());
        return (string)site["id"]!;
    }

    private protected static JsonObject InDepartment(JsonObject worker, string departmentId)
    {
        worker["assignment"]!["departmentId"] = departmentId;
        return worker;
    }

    /// <summary>A person whose membership is linked to the employee record (what the activation of RF-ADM-008 sets), with a role when given.</summary>
    private protected static async Task<HttpClient> LinkedPersonAsync(IdentityServer identity, ApiServer api, string employeeId, Role? role = null)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await LinkEmployeeAsync(identity.Database, user, employeeId);
        if (role is not null)
        {
            await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, "Self");
        }

        return await ClientAsync(identity, api, user);
    }

    private protected static async Task<HttpClient> ClientAsync(IdentityServer identity, ApiServer api, Guid user)
    {
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return api.CreateClient(tokens.AccessToken!);
    }

    private protected static async Task LinkEmployeeAsync(TestDatabase database, Guid user, string employeeId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE [identity].TenantMembership SET EmployeeId = @employee WHERE UserId = @user AND TenantId = @tenant;";
        command.Parameters.AddWithValue("@employee", Guid.Parse(employeeId));
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@tenant", TenantA);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private protected static async Task<List<string>> RolesAsync(HttpClient client)
    {
        var (status, session, _) = await SendAsync(client, HttpMethod.Get, "/api/v1/me/session");
        status.ShouldBe(HttpStatusCode.OK, session.ToJsonString());
        return [.. session["roles"]!.AsArray().Select(static role => (string)role!)];
    }

    /// <summary>Asks <c>Timesheet.View</c> over one employee of the probe of the tests (the real authorization of the host): 200, 403 or 404.</summary>
    private protected static async Task<HttpStatusCode> ProbeAsync(HttpClient client, string employeeId) =>
        (await SendAsync(client, HttpMethod.Get, $"{ProbeEmployees}/{employeeId}")).Status;
}
