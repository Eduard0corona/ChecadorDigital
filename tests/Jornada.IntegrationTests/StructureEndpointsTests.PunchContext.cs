using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Application.Authorization;
using Jornada.IntegrationTests.Support;
using Jornada.IntegrationTests.Tst050;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The context of a punch (BLK-F1-002 part 2e-4; 05 §3.4 <c>IOrganizationQueries.GetPunchContextAsync</c>): a punch is of the employee record of the person
/// and falls under the employer and the work site in force at its trusted time, on the date of the zone of that work site; without a labour relation in
/// force it is not recorded (RF-ADM-015 CA1, RF-MAR-001 CA3, RN-144). And the team of a manager goes as far as the policy of the tenant (02 §5.2).
/// </summary>
public sealed partial class StructureEndpointsTests
{
    private const string PunchesPath = "/api/v1/punches";

    [Fact]
    public async Task RF_ADM_015_CA1_after_a_termination_effective_on_the_15th_the_punch_of_the_16th_is_not_recorded()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var person = await WorkerPersonAsync(identity, ana);
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{ana}/terminate", Termination("2026-11-15"))).Status.ShouldBe(HttpStatusCode.OK);

        // Her last day, up to 23:59 in Mexico City (05:59 UTC of the 16th): recorded, under the employer and the work site in force.
        var lastDay = Guid.CreateVersion7();
        await using (var late = await StartAtAsync(identity, Instant.FromUtc(2026, 11, 16, 5, 30)))
        {
            using var client = await ClientAsync(identity, late, person);
            var (status, body, _) = await SendAsync(client, HttpMethod.Post, PunchesPath, WebPunch(lastDay));
            status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
            (await PunchContextAsync(identity.Database, lastDay)).ShouldBe((ana, alfa, centro));
        }

        // The day after, from 00:00 in Mexico City: not recorded, and the worker is told why; nothing is stored. A retry of the punch of her last day
        // still answers it (RN-023): it was recorded while the relation was in force.
        await using (var nextDay = await StartAtAsync(identity, Instant.FromUtc(2026, 11, 16, 6, 30)))
        {
            using var client = await ClientAsync(identity, nextDay, person);
            var refused = Guid.CreateVersion7();
            var (status, problem, _) = await SendAsync(client, HttpMethod.Post, PunchesPath, WebPunch(refused));
            status.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("PunchNotRecorded");
            ((string?)problem["detail"]).ShouldBe("Tu marcaje no se registró: tu cuenta no está activa. Habla con RH.", "09 F-02: the worker sees why and what to do");
            (await PunchCountAsync(identity.Database, refused)).ShouldBe(0);

            var (again, replay, _) = await SendAsync(client, HttpMethod.Post, PunchesPath, WebPunch(lastDay));
            again.ShouldBe(HttpStatusCode.OK, replay.ToJsonString());
            ((string?)replay["outcome"]).ShouldBe("Duplicate");
        }

        // A worker hired on a later day has no relation in force yet: their first punch waits for their first day.
        var bruno = await WorkerIdAsync(admin, Named(HiredOn(Worker("E-002", alfa, centro, kioskOnly: true), "2026-12-07"), "Bruno", "Arias"));
        using var brunoClient = await ClientAsync(identity, api, await WorkerPersonAsync(identity, bruno));
        (await SendAsync(brunoClient, HttpMethod.Post, PunchesPath, WebPunch(Guid.CreateVersion7()))).Body["code"]!.GetValue<string>().ShouldBe("PunchNotRecorded");
    }

    [Fact]
    public async Task Across_a_transfer_between_employers_each_punch_falls_under_the_employer_of_the_relation_in_force_on_its_day_and_the_worker_keeps_all()
    {
        // TST-080, the part of BLK-F1-002: "una transferencia entre razones sociales … cada periodo bajo su patrón" (the export is BLK-F1-029).
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var beta = await EmployerAsync(admin, "XYZ010101AAA");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", alfa, beta);
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        (await SendAsync(admin, HttpMethod.Post, $"{Employees}/{ana}/transfer", Transfer("2026-12-01", beta, centro, "B-001", keepSeniority: true))).Status
            .ShouldBe(HttpStatusCode.OK);
        var person = await WorkerPersonAsync(identity, ana);

        List<string> recorded = [];
        foreach (var (instant, employer, why) in new[]
                 {
                     (Instant.FromUtc(2026, 12, 1, 5, 30), alfa, "23:30 of 30-nov in Mexico City: the last day under Alfa"),
                     (Instant.FromUtc(2026, 12, 1, 6, 30), beta, "00:30 of 1-dec in Mexico City: the first day under Beta"),
                 })
        {
            await using var server = await StartAtAsync(identity, instant);
            using var client = await ClientAsync(identity, server, person);
            var key = Guid.CreateVersion7();
            var (status, body, _) = await SendAsync(client, HttpMethod.Post, PunchesPath, WebPunch(key));
            status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
            (await PunchContextAsync(identity.Database, key)).ShouldBe((ana, employer, centro), why);
            recorded.Add((string)body["punch"]!["punchId"]!);
        }

        // One worker across both relations: their history holds both punches, newest first.
        using var mine = await ClientAsync(identity, api, person);
        var (listed, page, _) = await SendAsync(mine, HttpMethod.Get, "/api/v1/me/punches");
        listed.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        page["items"]!.AsArray().Select(static item => (string)item!["punchId"]!).ShouldBe([recorded[1], recorded[0]]);
    }

    [Fact]
    public async Task The_team_of_a_manager_is_the_whole_chain_under_them_when_the_policy_of_the_tenant_says_so()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var dario = await WorkerIdAsync(admin, Named(Worker("E-004", alfa, centro, kioskOnly: true), "Darío", "Luna"));
        var elena = await WorkerIdAsync(admin, Named(Worker("E-005", alfa, centro, kioskOnly: true), "Elena", "Paz"));
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(dario), Manager(bruno, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        var anaPerson = await WorkerPersonAsync(identity, ana, asWorker: false);

        // By default the direct reports (D38_… covers the rest of the team); with the policy of the whole chain, every worker under Ana at any depth.
        using (var direct = await ClientAsync(identity, api, anaPerson))
        {
            (await ProbeAsync(direct, bruno)).ShouldBe(HttpStatusCode.OK);
            (await ProbeAsync(direct, dario)).ShouldBe(HttpStatusCode.NotFound, "the direct reports only");
        }

        await using var chained = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(ScopeToday)));
            services.Replace(ServiceDescriptor.Scoped<IManagerReachPolicy, WholeChain>());
        });
        using var chain = await ClientAsync(identity, chained, anaPerson);
        (await RolesAsync(chain)).ShouldBe(["Manager"]);
        (await ProbeAsync(chain, bruno)).ShouldBe(HttpStatusCode.OK);
        (await ProbeAsync(chain, dario)).ShouldBe(HttpStatusCode.OK, "a report of her report");
        (await ProbeAsync(chain, elena)).ShouldBe(HttpStatusCode.NotFound, "outside her chain");
        (await ProbeAsync(chain, ana)).ShouldBe(HttpStatusCode.NotFound, "never herself, at any depth");
    }

    /// <summary>
    /// A person whose membership is linked to the worker (what the activation of RF-ADM-008 sets up), with the role of worker unless
    /// <paramref name="asWorker"/> is false (then only the roles derived from the structure, such as the manager of their reports).
    /// </summary>
    private static async Task<Guid> WorkerPersonAsync(IdentityServer identity, string employeeId, bool asWorker = true)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await LinkEmployeeAsync(identity.Database, user, employeeId);
        if (asWorker)
        {
            await ApiServer.GrantAsync(identity.Database, TenantA, user, Roles.Employee.Code, "Self");
        }

        return user;
    }

    private static JsonObject WebPunch(Guid key) => JsonSerializer.SerializeToNode(OperationFixtures.WebPunch(key.ToString()))!.AsObject();

    /// <summary>The worker, the employer and the work site of a punch, as the database holds them.</summary>
    private static async Task<(string Employee, string Employer, string WorkSite)> PunchContextAsync(TestDatabase database, Guid key)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EmployeeId, EmployerId, WorkSiteId FROM [time].Punch WHERE ClientPunchId = @key;";
        command.Parameters.AddWithValue("@key", key);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue();
        return (reader.GetGuid(0).ToString(), reader.GetGuid(1).ToString(), reader.GetGuid(2).ToString());
    }

    private static async Task<int> PunchCountAsync(TestDatabase database, Guid key)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM [time].Punch WHERE ClientPunchId = @key;";
        command.Parameters.AddWithValue("@key", key);
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>The policy of a tenant that gives a manager the whole chain under them.</summary>
    private sealed class WholeChain : IManagerReachPolicy
    {
        public ValueTask<ManagerReach> GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(ManagerReach.WholeChain);
    }
}
