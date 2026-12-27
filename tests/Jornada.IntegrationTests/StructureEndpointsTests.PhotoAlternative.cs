using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The method alternative to the photo that human resources assign (BLK-F1-023 part 23f; D27, RF-VER-008 CA1, PRV-009, ADR-007 point 4 ter): a value of
/// <c>Verification.rule_id</c> for one worker, through <c>PUT /policies/Verification/rule_id</c> with <c>Policy.Manage</c> and without a reason, naming a
/// rule that is the rule in force for the worker less the photo. From then on the worker's punches ask for no photo, are valid when they meet the
/// alternative and carry no review nor signal for the missing photo; the assignment is audited as any other value.
/// </summary>
public sealed partial class StructureEndpointsTests
{
    /// <summary>On site from the browser, on the network of the office and with the photo of evidence.</summary>
    private const string OfficeWithPhoto = """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["WebIp"]},{"anyOf":["SelfieEvidence"]}]}}""";

    /// <summary>The same rule less the photo: the alternative of D27.</summary>
    private const string OfficeWithoutPhoto = """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["WebIp"]}]}}""";

    [Fact]
    public async Task RF_VER_008_CA1_human_resources_assign_the_alternative_without_a_reason_and_the_punches_no_longer_ask_for_the_photo_nor_go_to_review_for_it()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));

        // From 1-oct the organization asks, on site, for the network of the office and the photo; the administrator also leaves the rule without it.
        var withPhoto = await ChannelRuleIdAsync(admin, "Oficina con foto", OfficeWithPhoto);
        var ruleKey = $"{Policies}/Verification/rule_id";
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-10-01", withPhoto))).Status.ShouldBe(HttpStatusCode.OK);
        await RangeIdAsync(admin, "201.150.10.0/24", "Oficina CDMX piso 3", "WorkSite", oficina);
        var withoutPhoto = await ChannelRuleIdAsync(admin, "Oficina sin foto", OfficeWithoutPhoto);

        // Ana asked not to take the photo. Human resources assign her the alternative: no reason is asked for, and none is kept but the catalogue text.
        var (assigned, value, etag) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", withoutPhoto));
        assigned.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        ((string?)value["scopeType"], (string?)value["scopeId"], (string?)value["value"]).ShouldBe(("Employee", ana, withoutPhoto));
        ((string?)value["changeReason"]).ShouldBe("Método alternativo a la foto de evidencia (D27): se asigna sin motivo.");
        etag.ShouldNotBeNull();

        // Sent again (a retry after a lost answer), it changes nothing and needs no precondition.
        var (again, repeated, sameTag) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", withoutPhoto));
        (again, (string?)repeated["id"], sameTag).ShouldBe((HttpStatusCode.OK, (string?)value["id"], etag));

        // Audited as any other value: who (human resources), what (the rule of the worker, by id) and when; no reason of the worker anywhere.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Last(static row => row.Action == "PolicyChanged");
        (entry.EntityType, entry.EntityId, entry.ActorKind, entry.ActorRole, entry.Reason).ShouldBe(("PolicyValue", (string)value["id"]!, "User", "HrGeneralist", (string?)null));
        entry.ActorUserId.ShouldNotBeNull();
        var changes = JsonNode.Parse(entry.ChangesJson!)!.AsArray();
        ((string?)changes.Single(static change => (string)change!["field"]! == "scopeId")!["after"]).ShouldBe(ana);
        ((string?)changes.Single(static change => (string)change!["field"]! == "value")!["after"]).ShouldBe(withoutPhoto);

        await using var october = await ApiServer.StartAsync(identity, services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(MidOctober)));
            services.Replace(ServiceDescriptor.Singleton(Gateway));
        });

        // Her punch from the office asks for no photo, passes the network and is valid: no review, no signal.
        using var anaClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, ana, workMode: null));
        var (_, anaContext, _) = await SendAsync(anaClient, HttpMethod.Get, MyPunchContextPath);
        anaContext["methods"]!.ToJsonString().ShouldNotContain("SelfieEvidence", Case.Sensitive, anaContext.ToJsonString());
        var anaPunch = await PunchThroughGatewayAsync(anaClient, "201.150.10.45, 10.40.0.5");
        anaPunch.Status.ShouldBe(HttpStatusCode.Created, anaPunch.Body.ToJsonString());
        var valid = anaPunch.Body["punch"]!.AsObject();
        ((string?)valid["status"], (string?)valid["statusReasonCategory"], (string?)valid["verification"]!["outcome"]).ShouldBe(("Valid", (string?)null, "Pass"), valid.ToJsonString());
        JsonNode.DeepEquals(valid["verification"]!["methods"], JsonNode.Parse("""[{"method":"WebIp","result":"Pass"}]""")).ShouldBeTrue(valid.ToJsonString());
        ((bool)valid["evidenceUpload"]!["selfieRequired"]!).ShouldBeFalse();
        (await PunchPipelineTests.SignalRowsAsync(identity.Database, Guid.Parse((string)valid["punchId"]!))).ShouldBeEmpty();

        // Bruno, from the same office under the rule of the organization, is still asked for the photo: the alternative is Ana's alone.
        using var brunoClient = await ClientAsync(identity, october, await WorkerPersonAsync(identity, bruno, workMode: null));
        var (_, brunoContext, _) = await SendAsync(brunoClient, HttpMethod.Get, MyPunchContextPath);
        brunoContext["methods"]!.ToJsonString().ShouldContain("SelfieEvidence", Case.Sensitive, brunoContext.ToJsonString());
        var brunoPunch = await PunchThroughGatewayAsync(brunoClient, "201.150.10.46, 10.40.0.5");
        brunoPunch.Status.ShouldBe(HttpStatusCode.Created, brunoPunch.Body.ToJsonString());
        var reviewed = brunoPunch.Body["punch"]!.AsObject();
        ((string?)reviewed["status"], (string?)reviewed["statusReasonCategory"]).ShouldBe(("UnderReview", "IdentityNotVerified"), reviewed.ToJsonString());
        reviewed["verification"]!["methods"]!.ToJsonString().ShouldContain("SelfieEvidence", Case.Sensitive);
    }

    [Fact]
    public async Task RF_VER_008_CA1_only_the_alternative_goes_without_a_reason_only_for_a_worker_in_scope_and_only_human_resources_get_no_more_than_that()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members", Member(bruno, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);
        var withPhoto = await ChannelRuleIdAsync(admin, "Oficina con foto", OfficeWithPhoto);
        var ruleKey = $"{Policies}/Verification/rule_id";
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-10-01", withPhoto))).Status.ShouldBe(HttpStatusCode.OK);
        var withoutPhoto = await ChannelRuleIdAsync(admin, "Oficina sin foto", OfficeWithoutPhoto);

        // Not the alternative: the photo still, a channel the rule in force does not offer, or no longer the network of the office.
        var wider = await ChannelRuleIdAsync(admin, "Oficina desde la app", """{"allowedChannels":["Web","App"],"default":{"allOf":[{"anyOf":["WebIp"]}]}}""");
        var looser = await ChannelRuleIdAsync(admin, "Oficina sin red", """{"allowedChannels":["Web"],"default":{"allOf":[]}}""");
        foreach (var (rule, why) in new[] { (withPhoto, "pide la foto de evidencia"), (wider, "canal"), (looser, "deja de pedir") })
        {
            var (status, problem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", rule));
            status.ShouldBe(HttpStatusCode.Forbidden, problem.ToJsonString());
            ((string?)problem["detail"]).ShouldNotBeNull().ShouldContain(why, Case.Insensitive, problem.ToJsonString());
        }

        // Human resources never send a reason with it (D27: "sin justificar"), and get nothing else of the route: other keys, levels or values with a reason.
        var (reasoned, reasonProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Value("Employee", ana, "2026-10-01", withoutPhoto, "No quiere la foto"));
        reasoned.ShouldBe(HttpStatusCode.BadRequest, reasonProblem.ToJsonString());
        reasonProblem["errors"]!["changeReason"].ShouldNotBeNull(reasonProblem.ToJsonString());
        (await SendAsync(hr, HttpMethod.Put, ruleKey, Value("WorkSite", oficina, "2026-10-01", withoutPhoto))).Status.ShouldBe(HttpStatusCode.Forbidden);
        var site = Alternative(ana, "2026-10-01", withoutPhoto);
        site["scopeType"] = "WorkSite";
        site["scopeId"] = oficina;
        (await SendAsync(hr, HttpMethod.Put, ruleKey, site)).Status.ShouldBe(HttpStatusCode.BadRequest, "only the rule of one worker goes without a reason");
        var grace = Alternative(ana, "2026-10-01", withoutPhoto);
        grace["value"] = 5;
        (await SendAsync(hr, HttpMethod.Put, Grace, grace)).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(hr, HttpMethod.Put, Grace, Value("Employee", ana, "2026-10-01", 5))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // A worker who does not exist (or is of another tenant) is 404; a day without a relation and an adscription has no rule in force to compare with.
        (await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(Guid.CreateVersion7().ToString(), "2026-10-01", withoutPhoto))).Status.ShouldBe(HttpStatusCode.NotFound);
        using var otherHr = await PersonInAsync(identity, api, Roles.HrGeneralist, TestDatabase.TenantB.Value);
        (await SendAsync(otherHr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", withoutPhoto))).Status.ShouldBe(HttpStatusCode.NotFound);
        var (beforeHire, hireProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2025-12-01", withoutPhoto));
        beforeHire.ShouldBe(HttpStatusCode.BadRequest, hireProblem.ToJsonString());
        hireProblem["errors"]!["validFrom"].ShouldNotBeNull(hireProblem.ToJsonString());

        // Human resources of one team assign it to their workers only.
        using var teamHr = await PersonAsync(identity, api, Roles.HrGeneralist, "Team", Guid.Parse(cierre));
        (await SendAsync(teamHr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", withoutPhoto))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(teamHr, HttpMethod.Put, ruleKey, Alternative(bruno, "2026-10-01", withoutPhoto))).Status.ShouldBe(HttpStatusCode.OK);

        // The administrator may send the same without a reason; any other rule of a worker needs one, and with it the administrator assigns any rule.
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", withoutPhoto))).Status.ShouldBe(HttpStatusCode.OK);
        var (_, current, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Verification&key=rule_id&scopeType=Employee&scopeId={ana}");
        current["items"]!.AsArray().Count.ShouldBe(1);
        var lastTag = (string?)current["items"]![0]!["etag"];
        var (unreasoned, unreasonedProblem, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Alternative(ana, "2026-11-01", wider), lastTag);
        unreasoned.ShouldBe(HttpStatusCode.BadRequest, unreasonedProblem.ToJsonString());
        unreasonedProblem["errors"]!["changeReason"].ShouldNotBeNull(unreasonedProblem.ToJsonString());
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Employee", ana, "2026-11-01", wider), lastTag)).Status.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>The alternative for a worker from a day: the rule of the worker, without <c>changeReason</c>.</summary>
    private static JsonObject Alternative(string employee, string validFrom, string rule) =>
        new() { ["scopeType"] = "Employee", ["scopeId"] = employee, ["validFrom"] = validFrom, ["value"] = rule };
}
