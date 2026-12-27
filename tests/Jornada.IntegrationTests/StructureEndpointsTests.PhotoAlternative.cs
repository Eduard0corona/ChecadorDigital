using System.Net;
using System.Net.Http.Json;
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
/// <c>Verification.rule_id</c> for one worker, through <c>PUT /policies/Verification/rule_id</c> with <c>purpose</c> <c>PhotoAlternative</c>,
/// <c>Policy.Manage</c> and without a reason, naming a rule that is exactly the rule in force for the worker less the photo. From then on the worker's punches ask for no photo, are valid when they meet the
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
    public async Task RF_VER_008_CA1_the_alternative_is_an_explicit_operation_without_a_reason_for_a_worker_in_scope_and_the_route_without_it_stays_the_configuration()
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

        // Not the rule in force less the photo: the photo still, a channel more, or a method fewer. 400 on value, with what the administration must fix.
        var wider = await ChannelRuleIdAsync(admin, "Oficina desde la app", """{"allowedChannels":["Web","App"],"default":{"allOf":[{"anyOf":["WebIp"]}]}}""");
        var looser = await ChannelRuleIdAsync(admin, "Oficina sin red", """{"allowedChannels":["Web"],"default":{"allOf":[]}}""");
        foreach (var (rule, why) in new[] { (withPhoto, "pide la foto de evidencia"), (wider, "mismos canales"), (looser, "mismos métodos") })
        {
            var (status, problem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", rule));
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            var detail = (string?)problem["errors"]!["value"]![0];
            detail.ShouldNotBeNull(problem.ToJsonString()).ShouldContain(why, Case.Sensitive, problem.ToJsonString());
            detail.ShouldContain("quien administra la organización debe crear una igual a la vigente pero sin la foto");
        }

        // With purpose, never a reason (D27: "sin justificar"); purpose is for the rule of one worker only, and only PhotoAlternative.
        var reasoned = Alternative(ana, "2026-10-01", withoutPhoto);
        reasoned["changeReason"] = "No quiere la foto";
        var (withReason, reasonProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, reasoned);
        withReason.ShouldBe(HttpStatusCode.BadRequest, reasonProblem.ToJsonString());
        reasonProblem["errors"]!["changeReason"].ShouldNotBeNull(reasonProblem.ToJsonString());
        var site = Alternative(ana, "2026-10-01", withoutPhoto);
        site["scopeType"] = "WorkSite";
        site["scopeId"] = oficina;
        var grace = Alternative(ana, "2026-10-01", withoutPhoto);
        grace["value"] = 5;
        var other = Alternative(ana, "2026-10-01", withoutPhoto);
        other["purpose"] = "Otro";
        foreach (var (path, body) in new[] { (ruleKey, site), (Grace, grace), (ruleKey, other) })
        {
            var (status, problem, _) = await SendAsync(hr, HttpMethod.Put, path, body);
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            problem["errors"]!["purpose"].ShouldNotBeNull(problem.ToJsonString());
        }

        // Without purpose the route is the configuration: human resources hold no Policy.Configure (403, whatever the body), and the absence of a reason
        // never stands for the alternative: the administrator gets 400 on changeReason, also with the text of the catalogue as a reason, in any case (the
        // database compares it without case).
        foreach (var body in new[] { Value("Employee", ana, "2026-10-01", withoutPhoto), Unreasoned(ana, "2026-10-01", withoutPhoto), Value("WorkSite", oficina, "2026-10-01", withoutPhoto) })
        {
            (await SendAsync(hr, HttpMethod.Put, ruleKey, body)).Status.ShouldBe(HttpStatusCode.Forbidden, body.ToJsonString());
        }

        (await SendAsync(hr, HttpMethod.Put, Grace, Value("Employee", ana, "2026-10-01", 5))).Status.ShouldBe(HttpStatusCode.Forbidden);
        foreach (var body in new[] { Unreasoned(ana, "2026-10-01", withoutPhoto), Value("Employee", ana, "2026-10-01", withoutPhoto, CatalogueReason), Value("Employee", ana, "2026-10-01", withoutPhoto, CatalogueReason.ToUpperInvariant()) })
        {
            var (status, problem, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, body);
            status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
            problem["errors"]!["changeReason"].ShouldNotBeNull(problem.ToJsonString());
        }

        // A worker who does not exist, or of another tenant, is 404; a day without a relation and an adscription has no rule in force to compare with.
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

        // The administrator holds Policy.Manage too and assigns it the same way. From then on, while the alternative is in force or future, no reason of
        // the configuration changes the rule of the worker (409): the preference of the worker is withdrawn by no administrator.
        var (assigned, value, etag) = await SendAsync(admin, HttpMethod.Put, ruleKey, Alternative(ana, "2026-10-01", withoutPhoto));
        assigned.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        foreach (var from in new[] { "2026-11-01", "2027-03-01" })
        {
            var (blocked, conflict, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Employee", ana, from, wider), etag);
            blocked.ShouldBe(HttpStatusCode.Conflict, conflict.ToJsonString());
            ((string?)conflict["code"]).ShouldBe("PhotoAlternativeInForce");
        }
    }

    [Fact]
    public async Task RF_VER_008_CA1_the_alternative_keeps_the_precondition_the_retry_and_the_recent_authentication_of_any_value()
    {
        var clock = new FieldEncryptionTests.MutableClock(Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds()));
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var ruleKey = $"{Policies}/Verification/rule_id";
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-02-01", await ChannelRuleIdAsync(admin, "Oficina con foto", OfficeWithPhoto))))
            .Status.ShouldBe(HttpStatusCode.OK);
        var first = await ChannelRuleIdAsync(admin, "Oficina sin foto", OfficeWithoutPhoto);
        var second = await ChannelRuleIdAsync(admin, "Oficina sin foto 2", OfficeWithoutPhoto);

        // A worker without a value of their own: no If-Match, or 412 with one. Then the same value again is the same answer, without a precondition.
        (await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", first), "\"0\"")).Status.ShouldBe(HttpStatusCode.PreconditionFailed);
        var (_, value, etag) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", first));
        var (again, repeated, sameTag) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", first));
        (again, (string?)repeated["id"], sameTag).ShouldBe((HttpStatusCode.OK, (string?)value["id"], etag));

        // Another alternative replaces it: 428 without If-Match, 412 with an old one, 409 on a day before the last; with the ETag, it is saved.
        (await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-04-01", second))).Status.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-04-01", second), "\"0\"")).Status.ShouldBe(HttpStatusCode.PreconditionFailed);
        var (earlier, earlierProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-02-15", second), etag);
        (earlier, (string?)earlierProblem["code"]).ShouldBe((HttpStatusCode.Conflict, "EffectiveDateConflict"));
        var (replaced, replacement, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-04-01", second), etag);
        replaced.ShouldBe(HttpStatusCode.OK, replacement.ToJsonString());
        ((string?)replacement["changeReason"]).ShouldBe(CatalogueReason);
        var ended = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Count(static row => row.Action == "PolicyValueEnded");
        ended.ShouldBe(1);

        // Eleven minutes after the sign-in: 401 with the challenge of RFC 9470, and nothing saved.
        clock.Now = SystemClock.Instance.GetCurrentInstant() + Duration.FromMinutes(11);
        using var stale = new HttpRequestMessage(HttpMethod.Put, ruleKey) { Content = JsonContent.Create(Alternative(ana, "2026-05-01", first)) };
        stale.Headers.TryAddWithoutValidation("If-Match", (string?)replacement["etag"]);
        using var refused = await hr.SendAsync(stale, Token);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        refused.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer error=\"insufficient_user_authentication\", max_age=600");
    }

    [Fact]
    public async Task RF_VER_008_CA1_the_alternative_is_assigned_from_a_day_of_the_current_adscription_and_only_where_a_photo_is_asked_for()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (norte, _) = await WorkSiteAsync(admin, "CDMX-02", alfa);
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var ruleKey = $"{Policies}/Verification/rule_id";
        var withoutPhoto = await ChannelRuleIdAsync(admin, "Oficina sin foto", OfficeWithoutPhoto);

        // The rule by default of the platform asks for no photo: nothing to replace, and the message says so.
        var (nothing, nothingProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-02-01", withoutPhoto));
        nothing.ShouldBe(HttpStatusCode.BadRequest, nothingProblem.ToJsonString());
        ((string?)nothingProblem["errors"]!["value"]![0]).ShouldNotBeNull().ShouldContain("no hay nada que reemplazar");

        // Ana moved to the north office on 1-mar. A day before is another adscription: 400 on validFrom; a day after is hers today.
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-01-01", await ChannelRuleIdAsync(admin, "Oficina con foto", OfficeWithPhoto))))
            .Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ana}/assignments", Assignment("2026-03-01", norte))).Status.ShouldBe(HttpStatusCode.Created);
        var (before, beforeProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-02-01", withoutPhoto));
        before.ShouldBe(HttpStatusCode.BadRequest, beforeProblem.ToJsonString());
        ((string?)beforeProblem["errors"]!["validFrom"]![0]).ShouldNotBeNull().ShouldContain("elige una fecha dentro de la adscripción actual");
        (await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", withoutPhoto))).Status.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task RF_VER_008_CA1_an_individual_rule_of_the_administrator_stays_the_base_of_every_alternative_of_the_worker()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var ruleKey = $"{Policies}/Verification/rule_id";
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-01-01", await ChannelRuleIdAsync(admin, "Oficina con foto", OfficeWithPhoto))))
            .Status.ShouldBe(HttpStatusCode.OK);

        // The administrator gave Ana a rule of her own, from the browser or the app, with the network and the photo.
        var individual = await ChannelRuleIdAsync(admin, "Ana con foto", """{"allowedChannels":["Web","App"],"default":{"allOf":[{"anyOf":["WebIp"]},{"anyOf":["SelfieEvidence"]}]}}""");
        var (_, ownValue, ownTag) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Employee", ana, "2026-02-01", individual));
        ((string?)ownValue["value"]).ShouldBe(individual);
        const string Both = """{"allowedChannels":["Web","App"],"default":{"allOf":[{"anyOf":["WebIp"]}]}}""";
        var first = await ChannelRuleIdAsync(admin, "Ana sin foto", Both);
        var second = await ChannelRuleIdAsync(admin, "Ana sin foto 2", Both);

        // Her alternative is her rule less the photo, never the one of the organization less the photo (it drops the app).
        var office = await ChannelRuleIdAsync(admin, "Oficina sin foto", OfficeWithoutPhoto);
        var (narrower, narrowerProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", office), ownTag);
        narrower.ShouldBe(HttpStatusCode.BadRequest, narrowerProblem.ToJsonString());
        ((string?)narrowerProblem["errors"]!["value"]![0]).ShouldNotBeNull().ShouldContain("mismos canales");
        var (_, value, etag) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", first), ownTag);
        ((string?)value["value"]).ShouldBe(first, value.ToJsonString());

        // The next alternative is compared with her rule again, not with the alternative it replaces (which asks for no photo).
        var (replaced, replacement, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-04-01", second), etag);
        replaced.ShouldBe(HttpStatusCode.OK, replacement.ToJsonString());
    }

    /// <summary>What a value of the alternative keeps as its reason: a text of the catalogue.</summary>
    private const string CatalogueReason = "Método alternativo a la foto de evidencia (D27): se asigna sin motivo.";

    /// <summary>The alternative for a worker from a day: the explicit operation, <c>purpose</c> <c>PhotoAlternative</c>, without <c>changeReason</c>.</summary>
    private static JsonObject Alternative(string employee, string validFrom, string rule) =>
        new() { ["scopeType"] = "Employee", ["scopeId"] = employee, ["validFrom"] = validFrom, ["value"] = rule, ["purpose"] = "PhotoAlternative" };

    /// <summary>The rule of a worker without <c>purpose</c> and without <c>changeReason</c>: never the alternative.</summary>
    private static JsonObject Unreasoned(string employee, string validFrom, string rule) =>
        new() { ["scopeType"] = "Employee", ["scopeId"] = employee, ["validFrom"] = validFrom, ["value"] = rule };
}
