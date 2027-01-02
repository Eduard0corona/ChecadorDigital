using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The effective policy of a worker through the API (BLK-F1-005 part 5d-2; RF-ADM-012 CA2, RN-220, RN-221, 07
/// <c>GET /employees/{employeeId}/effective-policy</c>): key by key, the most specific level that sets it over the default of the platform or the law,
/// with its origin, the tie-breaks flagged and the law of the day over a value a later reform left behind.
/// </summary>
public sealed partial class StructureEndpointsEffectivePolicyTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_012_the_effective_policy_of_a_worker_says_the_value_of_each_key_and_where_it_comes_from()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        var inventario = await TeamIdAsync(admin, "Inventario");
        var tiendas = await PolicyGroupIdAsync(admin, "Tiendas", 10);
        var vendedores = await PolicyGroupIdAsync(admin, "Vendedores", 20);
        var noche = await PolicyGroupIdAsync(admin, "Turno de noche", 20);
        foreach (var team in new[] { cierre, inventario })
        {
            (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{team}/members", Member(ana, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        foreach (var policyGroup in new[] { tiendas, vendedores, noche })
        {
            (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{policyGroup}/members", Member(ana, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        // The grace at every level: the group of the highest priority wins over the work site, the team and the employer (RF-ADM-012 CA2).
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (level, target, minutes) in new (string, string?, int)[]
        {
            ("Tenant", null, 5), ("Employer", alfa, 7), ("WorkSite", centro, 8), ("Team", cierre, 9), ("PolicyGroup", tiendas, 10), ("PolicyGroup", vendedores, 12),
        })
        {
            var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, Grace, Value(level, target, "2026-10-01", minutes));
            saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
            values[$"{level}.{target}"] = (string)value["id"]!;
        }

        // Two teams of the worker, and two groups of the same priority: the lowest id wins, flagged as ambiguous (RN-220).
        (await SendAsync(admin, HttpMethod.Put, $"{Policies}/Attendance/reminder_out_minutes", Value("Team", cierre, "2026-10-01", 20))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Put, $"{Policies}/Attendance/reminder_out_minutes", Value("Team", inventario, "2026-10-01", 25))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Put, $"{Policies}/Attendance/reminder_break_minutes", Value("PolicyGroup", vendedores, "2026-10-01", 3))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Put, $"{Policies}/Attendance/reminder_break_minutes", Value("PolicyGroup", noche, "2026-10-01", 4))).Status.ShouldBe(HttpStatusCode.OK);

        // An improvement of the weekly maximum that the reform of 2030 leaves behind.
        var (improved, improvement, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Attendance/weekly_max_ordinary_hours", Value("Tenant", null, "2026-06-15", 44));
        improved.ShouldBe(HttpStatusCode.OK, improvement.ToJsonString());

        var effective = $"{Employees}/{ana}/effective-policy";
        var (read, october, _) = await SendAsync(hr, HttpMethod.Get, $"{effective}?date=2026-10-15");
        read.ShouldBe(HttpStatusCode.OK, october.ToJsonString());
        ((string?)october["employeeId"]).ShouldBe(ana);
        ((string?)october["date"]).ShouldBe("2026-10-15");
        october["items"]!.AsArray().Count.ShouldBe(76, "every key of the catalogue (Approval.fallback_business_hours since part 4j-2 of BLK-F2-004)");
        Origin(october, "Attendance", "grace_in_minutes").ShouldBe(("PolicyGroup", vendedores, 12, false));
        ((string?)Item(october, "Attendance", "grace_in_minutes")["policyValueId"]).ShouldBe(values[$"PolicyGroup.{vendedores}"]);
        Origin(october, "Attendance", "reminder_in_minutes").ShouldBe(("Default", null, 10, false), "no level sets it");
        var teamWinner = Origin(october, "Attendance", "reminder_out_minutes");
        (teamWinner.Origin, teamWinner.Ambiguous).ShouldBe(("Team", true));
        teamWinner.ShouldBe(teamWinner.ScopeId == cierre ? ("Team", cierre, 20, true) : ("Team", inventario, 25, true));
        var groupWinner = Origin(october, "Attendance", "reminder_break_minutes");
        (groupWinner.Origin, groupWinner.Ambiguous).ShouldBe(("PolicyGroup", true));
        groupWinner.ShouldBe(groupWinner.ScopeId == vendedores ? ("PolicyGroup", vendedores, 3, true) : ("PolicyGroup", noche, 4, true));
        Origin(october, "Attendance", "weekly_max_ordinary_hours").ShouldBe(("Tenant", null, 44, false), "44 hours improve the 48 of 2026");
        var rule = Item(october, "Verification", "rule_id");
        ((string?)rule["origin"]).ShouldBe("Default");
        rule["value"].ShouldBeNull("without a rule of the tenant, the default rule of the platform");
        var vacation = Item(october, "Vacation", "vacation_days_by_seniority");
        ((string?)vacation["origin"]).ShouldBe("Law");
        ((int)vacation["value"]!["1"]!).ShouldBe(12);
        ((string?)vacation["legalParameterId"]).ShouldNotBeNull("the version of the law that applies (RN-222)");

        // The value of the worker is the most specific of all.
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("Employee", ana, "2026-11-01", 0))).Status.ShouldBe(HttpStatusCode.OK);
        var (_, november, _) = await SendAsync(hr, HttpMethod.Get, $"{effective}?date=2026-11-15&policy=Attendance");
        Origin(november, "Attendance", "grace_in_minutes").ShouldBe(("Employee", ana, 0, false));
        november["items"]!.AsArray().ShouldAllBe(static item => (string?)item!["policy"] == "Attendance");

        // From 2030 the law is 40 hours: the improvement of 44 no longer improves anything, so the law applies and says which value it replaces (RN-221).
        var (_, reform, _) = await SendAsync(hr, HttpMethod.Get, $"{effective}?date=2030-06-15&policy=Attendance");
        var weekly = Item(reform, "Attendance", "weekly_max_ordinary_hours");
        ((string?)weekly["origin"]).ShouldBe("Law");
        ((int)weekly["value"]!).ShouldBe(40);
        ((string?)weekly["supersededPolicyValueId"]).ShouldBe((string?)improvement["id"]);
        ((string?)weekly["legalParameterId"]).ShouldNotBeNull();
        weekly["policyValueId"].ShouldBeNull();

        // A day without a labour relation, a date or a policy that are not, a worker that does not exist.
        var (unhired, unhiredProblem, _) = await SendAsync(hr, HttpMethod.Get, $"{effective}?date=2026-01-04");
        unhired.ShouldBe(HttpStatusCode.BadRequest, "hired on 2026-01-05");
        unhiredProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["date"]);
        var (invalid, invalidProblem, _) = await SendAsync(hr, HttpMethod.Get, $"{effective}?date=15/10/2026&policy=Nada");
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        invalidProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["date", "policy"], ignoreOrder: true);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{Guid.CreateVersion7()}/effective-policy")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Get, effective)).Status.ShouldBe(HttpStatusCode.OK, "today, in the zone of reference");

        // Human resources of one team reach the workers of that team only: another one is as absent as one of another tenant (07 §1.3).
        using var scoped = await PersonAsync(identity, api, Roles.HrGeneralist, "Team", Guid.Parse(cierre));
        (await SendAsync(scoped, HttpMethod.Get, $"{effective}?date=2026-10-15")).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(scoped, HttpMethod.Get, $"{Employees}/{bruno}/effective-policy?date=2026-10-15")).Status.ShouldBe(HttpStatusCode.NotFound);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        (await SendAsync(auditor, HttpMethod.Get, $"{effective}?date=2026-10-15")).Status.ShouldBe(HttpStatusCode.Forbidden, "07: HR and ADM");
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonNode Item(JsonNode page, string policy, string key) =>
        page["items"]!.AsArray().Single(item => (string?)item!["policy"] == policy && (string?)item["key"] == key)!;

    private protected static (string? Origin, string? ScopeId, int Value, bool Ambiguous) Origin(JsonNode page, string policy, string key)
    {
        var item = Item(page, policy, key);
        return ((string?)item["origin"], (string?)item["scopeId"], (int)item["value"]!, (bool)item["ambiguous"]!);
    }
}
