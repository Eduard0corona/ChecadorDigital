using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Organization.Contracts.IntegrationEvents;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The rule of verification of a worker in the context of a punch (BLK-F1-005 part 5e-1; RF-VER-010, RN-220, PRV-016; 05 §3.4
/// <c>IOrganizationQueries.GetPunchContextAsync</c>): <c>Verification.rule_id</c> of the most specific level, with its version and its origin, or the rule by
/// default of the platform.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    /// <summary>15-oct-2026, 09:00 in Mexico City.</summary>
    private protected static readonly Instant MidOctober = Instant.FromUtc(2026, 10, 15, 15, 0);
}

public sealed partial class StructureEndpointsEffectiveRuleTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task PRV_016_a_new_remote_worker_without_a_rule_of_the_tenant_gets_the_rule_by_default_which_captures_no_coordinates()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var (assigned, mode, _) = await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/work-modes", new JsonObject { ["workMode"] = "Remote", ["validFrom"] = "2026-10-01" });
        assigned.ShouldBe(HttpStatusCode.Created, mode.ToJsonString());

        var (context, day) = await PunchAndDayAsync(api, ana, MidOctober);
        day.WorkMode.Mode.ShouldBe(DayMode.Remote);
        var rule = context.VerificationRule;
        (rule.RuleId, rule.Version, rule.Level, rule.ScopeId, rule.Ambiguous).ShouldBe((null, null, null, null, false), "no level of the tenant names a rule");

        // Remote: from the browser or the app, with no method, so nothing asks for a location or a photo (LFT 330-I; PRV-037).
        var remote = rule.Definition.For(RuleWorkMode.Remote);
        remote.Channels.ShouldBe([PunchChannel.Web, PunchChannel.App], ignoreOrder: true);
        foreach (var type in Enum.GetValues<RulePunchType>())
        {
            var required = remote.For(type);
            required.Methods.ShouldBeEmpty($"{type}: the default captures nothing");
            required.Location.ShouldBe(LocationRequirement.None);
        }

        Enum.GetValues<RuleWorkMode>().SelectMany(item => rule.Definition.For(item).Default.Methods)
            .ShouldNotContain(static method => method == VerificationMethod.SelfieEvidence || method == VerificationMethod.FaceVerification, "no photo, no biometrics by default");
    }

    [Fact]
    public async Task RF_VER_010_CA3_the_effective_rule_of_a_worker_is_the_one_of_the_most_specific_level_with_its_version_and_its_origin()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var vendedores = await PolicyGroupIdAsync(admin, "Vendedores", 20);
        (await SendAsync(admin, HttpMethod.Post, $"{PolicyGroups}/{vendedores}/members", Member(ana, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);

        // "Planta": on site only at the kiosk. Named by the group Vendedores from 1-oct.
        var planta = await VerificationRuleIdAsync(admin);
        var ruleKey = $"{Policies}/Verification/rule_id";
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("PolicyGroup", vendedores, "2026-10-01", planta));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        var (october, _) = await PunchAndDayAsync(api, ana, MidOctober);
        var rule = october.VerificationRule;
        (rule.RuleId, rule.Version, rule.Level, rule.ScopeId, rule.Ambiguous).ShouldBe((Guid.Parse(planta), 1, PolicyValueScope.PolicyGroup, Guid.Parse(vendedores), false));
        rule.Definition.For(RuleWorkMode.OnSite).Channels.ShouldBe([PunchChannel.Kiosk]);

        // Human resources see the same: the rule and where it comes from ("heredada de PolicyGroup Vendedores").
        var (_, view, _) = await SendAsync(hr, HttpMethod.Get, $"{Employees}/{ana}/effective-policy?date=2026-10-15&policy=Verification");
        var item = Item(view, "Verification", "rule_id");
        ((string?)item["value"], (string?)item["origin"], (string?)item["scopeId"]).ShouldBe((planta, "PolicyGroup", vendedores));

        // Before the value, and for a worker out of the group: the rule by default.
        var (september, _) = await PunchAndDayAsync(api, ana, Instant.FromUtc(2026, 9, 15, 15, 0));
        (september.VerificationRule.RuleId, september.VerificationRule.Level).ShouldBe((null, null));
        var (other, _) = await PunchAndDayAsync(api, bruno, MidOctober);
        (other.VerificationRule.RuleId, other.VerificationRule.Level).ShouldBe((null, null));

        // A change of the rule is a new version of the same row: the next punch reads it.
        var (_, current, etag) = await SendAsync(admin, HttpMethod.Get, $"/api/v1/verification-rules/{planta}");
        var expression = current["expression"]!.DeepClone();
        expression["byWorkMode"]!["OnSite"]!["allowedChannels"] = new JsonArray("Kiosk", "App");
        var (changed, edited, _) = await SendAsync(admin, HttpMethod.Put, $"/api/v1/verification-rules/{planta}", new JsonObject { ["name"] = "Planta", ["expression"] = expression }, etag);
        changed.ShouldBe(HttpStatusCode.OK, edited.ToJsonString());
        var (later, _) = await PunchAndDayAsync(api, ana, MidOctober);
        (later.VerificationRule.Version, later.VerificationRule.Definition.Allows(RuleWorkMode.OnSite, PunchChannel.App)).ShouldBe((2, true));

        // A value of the worker is the most specific of all: "Oficina" lets ana punch on site from the browser too.
        var oficina = new JsonObject
        {
            ["name"] = "Oficina",
            ["expression"] = JsonNode.Parse("""
                {"byWorkMode":{
                  "OnSite":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
                  "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
                  "Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}
                """),
        };
        var (created, office, _) = await SendAsync(admin, HttpMethod.Post, "/api/v1/verification-rules", oficina);
        created.ShouldBe(HttpStatusCode.Created, office.ToJsonString());
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Employee", ana, "2026-11-01", (string)office["id"]!))).Status.ShouldBe(HttpStatusCode.OK);
        var (november, _) = await PunchAndDayAsync(api, ana, Instant.FromUtc(2026, 11, 15, 15, 0));
        (november.VerificationRule.RuleId, november.VerificationRule.Version, november.VerificationRule.Level, november.VerificationRule.ScopeId)
            .ShouldBe((Guid.Parse((string)office["id"]!), 1, PolicyValueScope.Employee, Guid.Parse(ana)));
        november.VerificationRule.Definition.Allows(RuleWorkMode.OnSite, PunchChannel.Web).ShouldBeTrue();
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The context of a punch of the worker at an instant, and their context of that day, as TimeTracking reads them.</summary>
    private protected static async Task<(PunchContext Punch, DayContext Day)> PunchAndDayAsync(ApiServer api, string employee, Instant instant)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        var worker = EmployeeId.From(Guid.Parse(employee));
        var punch = (await scope.ServiceProvider.GetRequiredService<IOrganizationQueries>().GetPunchContextAsync(worker, instant, Token)).ShouldNotBeNull();
        var day = (await scope.ServiceProvider.GetRequiredService<ISchedulingQueries>().GetDayContextAsync(worker, punch.Date, Token)).ShouldNotBeNull();
        return (punch, day);
    }
}
