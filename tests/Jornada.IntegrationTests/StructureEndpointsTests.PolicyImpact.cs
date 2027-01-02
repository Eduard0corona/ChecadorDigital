using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The impact of a new value of a policy through the API (BLK-F1-005 part 5d-3; RF-ADM-012 CA1, RN-220, 07 <c>POST /policies/impact</c>): before saving
/// it, how many workers its level reaches on its first day, how many of them it would apply to, how many keep a more specific value, and how many it would
/// reach only by a tie-break.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string PolicyImpact = Policies + "/impact";
}

public sealed partial class StructureEndpointsPolicyImpactTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_012_CA1_the_impact_of_a_value_counts_the_workers_it_would_apply_to_and_those_a_more_specific_value_keeps()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (beta, norte) = await StructureAsync(admin, "BET990101AB2", "MTY-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var carla = await WorkerIdAsync(hr, Worker("E-003", alfa, centro, kioskOnly: true));
        var dora = await WorkerIdAsync(hr, Worker("E-004", beta, norte, kioskOnly: true));
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        foreach (var member in new[] { ana, bruno })
        {
            (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members", Member(member, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        var tiendas = await PolicyGroupIdAsync(admin, "Tiendas", 10);
        var vendedores = await PolicyGroupIdAsync(admin, "Vendedores", 20);
        var noche = await PolicyGroupIdAsync(admin, "Turno de noche", 10);
        foreach (var (policyGroup, members) in new[] { (tiendas, new[] { ana, bruno, carla }), (vendedores, [bruno]), (noche, [carla]) })
        {
            foreach (var member in members)
            {
                (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{policyGroup}/members", Member(member, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
            }
        }

        // The grace of the organization, of ana herself, of the group of the highest priority of bruno, and of a group of carla with the priority of Tiendas.
        foreach (var (level, target, from, minutes) in new (string, string?, string, int)[]
        {
            ("Tenant", null, "2026-06-01", 5), ("Employee", ana, "2026-09-15", 0), ("PolicyGroup", vendedores, "2026-09-15", 12), ("PolicyGroup", noche, "2026-09-15", 8),
        })
        {
            var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, Grace, Value(level, target, from, minutes));
            saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        }

        // The organization reaches the four: the three of alfa keep a more specific value, and dora takes the new one, which replaces the 5 of the
        // organization (a value it replaces at its own level does not keep the key).
        var (counted, tenant, _) = await SendAsync(admin, HttpMethod.Post, PolicyImpact, Change("grace_in_minutes", "Tenant", null, "2026-10-01"));
        counted.ShouldBe(HttpStatusCode.OK, tenant.ToJsonString());
        ((string?)tenant["policy"], (string?)tenant["key"], (string?)tenant["scopeType"], (string?)tenant["date"])
            .ShouldBe(("Attendance", "grace_in_minutes", "Tenant", "2026-10-01"));
        tenant["scopeId"].ShouldBeNull();
        Counts(tenant).ShouldBe((1, 3, 0));
        Counts(await ImpactAsync(admin, Change("reminder_in_minutes", "Tenant", null, "2026-10-01"))).ShouldBe((4, 0, 0), "nobody sets this key");
        Counts(await ImpactAsync(admin, Change("grace_in_minutes", "Tenant", null, "2026-01-04"))).ShouldBe((0, 0, 0), "nobody is hired yet");

        // The employer and the work site reach their workers; the team, its members: here all of them keep the value of a group or their own.
        Counts(await ImpactAsync(admin, Change("grace_in_minutes", "Employer", beta, "2026-10-01"))).ShouldBe((1, 0, 0));
        Counts(await ImpactAsync(admin, Change("grace_in_minutes", "WorkSite", centro, "2026-10-01"))).ShouldBe((0, 3, 0));
        Counts(await ImpactAsync(admin, Change("grace_in_minutes", "Team", cierre, "2026-10-01"))).ShouldBe((0, 2, 0));

        // Tiendas (10) reaches ana, bruno and carla: ana keeps her own value, bruno the one of Vendedores (20), and carla is a tie with Turno de noche
        // (10), which the group with the lowest id wins, flagged as ambiguous (RN-220).
        var group = await ImpactAsync(admin, Change("grace_in_minutes", "PolicyGroup", tiendas, "2026-10-01"));
        Counts(group).ShouldBe(Guid.Parse(tiendas).CompareTo(Guid.Parse(noche)) < 0 ? (1, 2, 1) : (0, 3, 0));
        ((string?)group["scopeId"]).ShouldBe(tiendas);

        // The value of a worker replaces their own and is the most specific of all.
        Counts(await ImpactAsync(admin, Change("grace_in_minutes", "Employee", ana, "2026-10-01"))).ShouldBe((1, 0, 0));
        Counts(await ImpactAsync(admin, Change("grace_in_minutes", "Employee", bruno, "2026-10-01"))).ShouldBe((1, 0, 0));

        // What is not a change, a target that does not exist, and the callers: the target answers as the PUT that would save the value.
        var (empty, emptyProblem, _) = await SendAsync(admin, HttpMethod.Post, PolicyImpact, new JsonObject());
        empty.ShouldBe(HttpStatusCode.BadRequest);
        emptyProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["policy", "scopeType", "validFrom"], ignoreOrder: true);
        var wrong = new JsonObject { ["policy"] = "Attendance", ["key"] = "nada", ["scopeType"] = "Tenant", ["scopeId"] = tiendas, ["validFrom"] = "01/10/2026" };
        var (invalid, invalidProblem, _) = await SendAsync(admin, HttpMethod.Post, PolicyImpact, wrong);
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        invalidProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["key", "scopeId", "validFrom"], ignoreOrder: true);
        (await SendAsync(admin, HttpMethod.Post, PolicyImpact, Change("grace_in_minutes", "Team", Guid.CreateVersion7().ToString(), "2026-10-01"))).Status
            .ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Post, PolicyImpact, Change("grace_in_minutes", "Team", tiendas, "2026-10-01"))).Status
            .ShouldBe(HttpStatusCode.NotFound, "a group is no team");
        (await SendAsync(hr, HttpMethod.Post, PolicyImpact, Change("grace_in_minutes", "Tenant", null, "2026-10-01"))).Status
            .ShouldBe(HttpStatusCode.Forbidden, "07: ADM");
        using var teamAdmin = await PersonAsync(identity, api, Roles.TenantAdmin, "Team", Guid.Parse(cierre));
        Counts(await ImpactAsync(teamAdmin, Change("grace_in_minutes", "Employee", bruno, "2026-10-01"))).ShouldBe((1, 0, 0), "a worker in the scope");
        (await SendAsync(teamAdmin, HttpMethod.Post, PolicyImpact, Change("grace_in_minutes", "Employee", carla, "2026-10-01"))).Status
            .ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(teamAdmin, HttpMethod.Post, PolicyImpact, Change("grace_in_minutes", "Tenant", null, "2026-10-01"))).Status
            .ShouldBe(HttpStatusCode.Forbidden, "the organization is of whoever administers it whole");

        // Counting saves nothing: the targets it counted keep exactly the values the PUTs saved.
        (await ValidFromsAsync(admin, "Employee", bruno)).ShouldBeEmpty("counting saves nothing");
        (await ValidFromsAsync(admin, "Employee", ana)).ShouldBe(["2026-09-15"]);
        (await ValidFromsAsync(admin, "Tenant", null)).ShouldBe(["2026-06-01"]);
        (await ValidFromsAsync(admin, "PolicyGroup", tiendas)).ShouldBeEmpty();
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The start of each value of <c>Attendance.grace_in_minutes</c> saved at a level, history included.</summary>
    private protected static async Task<string?[]> ValidFromsAsync(HttpClient client, string scopeType, string? scopeId)
    {
        var target = scopeId is null ? string.Empty : $"&scopeId={scopeId}";
        var (status, page, _) = await SendAsync(client, HttpMethod.Get, $"{Policies}?policy=Attendance&key=grace_in_minutes&scopeType={scopeType}{target}");
        status.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        return [.. page["items"]!.AsArray().Select(static item => (string?)item!["validFrom"])];
    }

    private protected static JsonObject Change(string key, string scopeType, string? scopeId, string validFrom)
    {
        var change = new JsonObject { ["policy"] = "Attendance", ["key"] = key, ["scopeType"] = scopeType, ["validFrom"] = validFrom };
        if (scopeId is not null)
        {
            change["scopeId"] = scopeId;
        }

        return change;
    }

    private protected static async Task<JsonObject> ImpactAsync(HttpClient client, JsonObject change)
    {
        var (status, impact, _) = await SendAsync(client, HttpMethod.Post, PolicyImpact, change);
        status.ShouldBe(HttpStatusCode.OK, impact.ToJsonString());
        return impact;
    }

    private protected static (int Employees, int Overridden, int Ambiguous) Counts(JsonNode impact) =>
        ((int)impact["employees"]!, (int)impact["overridden"]!, (int)impact["ambiguous"]!);
}
