using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Scheduling.Contracts;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The channel of a punch (BLK-F1-005 part 5e-2; RF-VER-010 CA1 and CA2, RN-141; 05 §7.1 step 4): the rule of verification of the worker, in the work mode
/// of the day, decides whether they may punch from the browser. When it does not, nothing is recorded: <c>409 PunchNotRecorded</c> with the reason
/// <c>ChannelNotAllowed</c> (07 §4), and the worker is told where to punch instead. <c>GET /me/punch-context</c> (part 5g-1) says the same before the tap,
/// so the page offers no button for a channel the rule does not offer.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string MyPunchContextPath = "/api/v1/me/punch-context";
}

public sealed partial class StructureEndpointsPunchChannelTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_VER_010_CA1_with_the_web_allowed_by_the_tenant_an_operator_of_a_plant_that_punches_only_at_the_kiosk_cannot_punch_from_the_web()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var planta = await SiteAsync(admin, "CDMX-02", "09", alfa);
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, planta, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, oficina, kioskOnly: true));

        // From 1-oct the tenant lets its workers punch on site from the browser, and the work site Planta only at the kiosk, with a selfie.
        var web = await ChannelRuleIdAsync(admin, "Web permitida", """{"allowedChannels":["Web","App"],"default":{"allOf":[]}}""");
        var kiosk = await ChannelRuleIdAsync(admin, "Planta", """{"allowedChannels":["Kiosk"],"default":{"allOf":[{"anyOf":["SelfieEvidence"]}]}}""");
        foreach (var (level, target, rule) in new[] { ("Tenant", (string?)null, web), ("WorkSite", planta, kiosk) })
        {
            var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value(level, target, "2026-10-01", rule));
            saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        }

        var operador = await WorkerPersonAsync(identity, ana, workMode: null);
        var oficinista = await WorkerPersonAsync(identity, bruno, workMode: null);
        await using (var october = await StartAtAsync(identity, MidOctober))
        {
            // The operator of Planta cannot punch from the browser, and is told where to: no punch, the attempt is kept (RF-MAR-001 CA3). The page knew it
            // before the tap.
            using var plant = await ClientAsync(identity, october, operador);
            await ShouldPunchFromAsync(plant, "OnSite", "Kiosk");

            // With the methods of its rule by type (07 "regla de verificación efectiva por tipo"): a selfie for every punch, which a browser does not
            // take (09 §3.2, BLK-F1-007 part 7e-2).
            await ShouldAskAsync(
                plant, """{"clockIn":[["SelfieEvidence"]],"clockOut":[["SelfieEvidence"]],"breakStart":[["SelfieEvidence"]],"breakEnd":[["SelfieEvidence"]]}""");
            var refused = Guid.CreateVersion7();
            var (status, problem, _) = await SendAsync(plant, HttpMethod.Post, PunchesPath, WebPunch(refused));
            status.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
            ((string?)problem["code"], (string?)problem["reason"]).ShouldBe(("PunchNotRecorded", "ChannelNotAllowed"), "07 §4");
            ((string?)problem["detail"]).ShouldBe("Tu marcaje no se registró: en tu centro se marca en el kiosco, no desde la web.", "RF-VER-010 CA1; 09 F-02");
            (await PunchCountAsync(identity.Database, refused)).ShouldBe(0);
            (await AttemptAsync(identity.Database, refused)).ShouldBe(((string)problem["attemptId"]!, "ChannelNotAllowed", alfa));

            // Its retry answers the same attempt, with the same words.
            var (again, retry, _) = await SendAsync(plant, HttpMethod.Post, PunchesPath, WebPunch(refused));
            again.ShouldBe(HttpStatusCode.Conflict, retry.ToJsonString());
            ((string?)retry["attemptId"], (string?)retry["reason"], (string?)retry["detail"])
                .ShouldBe(((string?)problem["attemptId"], "ChannelNotAllowed", (string?)problem["detail"]));

            // At the office the rule of the tenant governs: the browser is a channel.
            using var office = await ClientAsync(identity, october, oficinista);
            await ShouldPunchFromAsync(office, "OnSite", "App", "Web");
            await ShouldAskAsync(office, """{"clockIn":[],"clockOut":[],"breakStart":[],"breakEnd":[]}""");
            var (recorded, body, _) = await SendAsync(office, HttpMethod.Post, PunchesPath, WebPunch(Guid.CreateVersion7()));
            recorded.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        }

        // Before the values, the rule by default: on site, from the app only (02 §4.1).
        await using var september = await StartAtAsync(identity, Instant.FromUtc(2026, 9, 15, 15, 0));
        using var early = await ClientAsync(identity, september, oficinista);
        await ShouldPunchFromAsync(early, "OnSite", "App");
        var (before, beforeProblem, _) = await SendAsync(early, HttpMethod.Post, PunchesPath, WebPunch(Guid.CreateVersion7()));
        before.ShouldBe(HttpStatusCode.Conflict, beforeProblem.ToJsonString());
        ((string?)beforeProblem["reason"], (string?)beforeProblem["detail"])
            .ShouldBe(("ChannelNotAllowed", "Tu marcaje no se registró: en tu centro se marca desde la app, no desde la web."));
    }

    [Fact]
    public async Task RF_VER_010_CA2_a_hybrid_worker_punches_from_the_web_on_the_remote_Monday_and_not_on_the_on_site_Tuesday()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));

        // Hybrid from 1-oct: remote on Mondays, on site the other days. No level of the tenant names a rule, so the rule by default applies: remote, from
        // the browser or the app; on site, from the app only (02 §4.1).
        var (patterned, pattern, _) = await SendAsync(admin, HttpMethod.Post, "/api/v1/hybrid-patterns", new JsonObject
        {
            ["ownerType"] = "Employee",
            ["ownerId"] = ana,
            ["weekPattern"] = JsonNode.Parse("""{"Mon":"Remote"}"""),
            ["validFrom"] = "2026-10-01",
        });
        patterned.ShouldBe(HttpStatusCode.Created, pattern.ToJsonString());
        var (assigned, mode, _) = await SendAsync(admin, HttpMethod.Post, $"{Employees}/{ana}/work-modes", new JsonObject
        {
            ["workMode"] = "Hybrid",
            ["validFrom"] = "2026-10-01",
            ["hybridPatternId"] = (string)pattern["id"]!,
        });
        assigned.ShouldBe(HttpStatusCode.Created, mode.ToJsonString());
        var person = await WorkerPersonAsync(identity, ana, workMode: null);

        foreach (var (instant, day, recorded) in new[]
                 {
                     (Instant.FromUtc(2026, 10, 12, 15, 0), DayMode.Remote, true),
                     (Instant.FromUtc(2026, 10, 13, 15, 0), DayMode.OnSite, false),
                 })
        {
            (await PunchAndDayAsync(api, ana, instant)).Day.WorkMode.Mode.ShouldBe(day);
            await using var server = await StartAtAsync(identity, instant);
            using var client = await ClientAsync(identity, server, person);
            if (recorded)
            {
                await ShouldPunchFromAsync(client, "Remote", "App", "Web");
            }
            else
            {
                await ShouldPunchFromAsync(client, "OnSite", "App");
            }

            var key = Guid.CreateVersion7();
            var (status, body, _) = await SendAsync(client, HttpMethod.Post, PunchesPath, WebPunch(key));
            if (recorded)
            {
                status.ShouldBe(HttpStatusCode.Created, $"{day}: {body.ToJsonString()}");
            }
            else
            {
                status.ShouldBe(HttpStatusCode.Conflict, $"{day}: {body.ToJsonString()}");
                ((string?)body["reason"], (string?)body["detail"])
                    .ShouldBe(("ChannelNotAllowed", "Tu marcaje no se registró: en tu centro se marca desde la app, no desde la web."));
            }

            (await PunchCountAsync(identity.Database, key)).ShouldBe(recorded ? 1 : 0, $"{day}");
        }
    }

    [Fact]
    public async Task RF_MAR_001_CA2_a_web_punch_whose_verification_fails_is_recorded_under_review_with_its_reason_and_reaches_the_punches_HR_reviews()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));

        // From 1-oct the tenant lets its workers punch on site from the browser, on the network of the office. This host has no front end that says who
        // called (SEC-020: no proxy is trusted, and the test server has no address of its own), so WebIp has no address to check: the method is
        // Indeterminate, the rule fails (RN-141, RN-142), and a failed rule never refuses the punch (D18: the only action on a failure is to send it to
        // review). StructureEndpointsTests.WebIp checks the method with an address (TST-064).
        var rule = await ChannelRuleIdAsync(admin, "Red de la oficina", """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["WebIp"]}]}}""");
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        var person = await WorkerPersonAsync(identity, ana, workMode: null);
        await using var october = await StartAtAsync(identity, MidOctober);
        using var client = await ClientAsync(identity, october, person);
        await ShouldPunchFromAsync(client, "OnSite", "Web");
        var key = Guid.CreateVersion7();
        var (status, body, _) = await SendAsync(client, HttpMethod.Post, PunchesPath, WebPunch(key));

        // Recorded "en revisión" with the category of its reason, which the worker sees (RN-143: the category, not the method).
        status.ShouldBe(HttpStatusCode.Created, body.ToJsonString());
        var punch = body["punch"]!.AsObject();
        ((string?)punch["status"], (string?)punch["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), punch.ToJsonString());
        ((string?)punch["verification"]!["outcome"]).ShouldBe("Fail", punch.ToJsonString());
        JsonNode.DeepEquals(punch["verification"]!["methods"], JsonNode.Parse("""[{"method":"WebIp","result":"Indeterminate"}]""")).ShouldBeTrue(punch.ToJsonString());
        (await PunchCountAsync(identity.Database, key)).ShouldBe(1, "a real punch is never discarded (D18)");

        // HR finds it among the punches "en revisión" of its reach, with its reason: the review (RF-VER-014) reads them so with BLK-F1-018.
        var (searched, page, _) = await SendAsync(hr, HttpMethod.Get, $"{PunchesPath}?status=UnderReview");
        searched.ShouldBe(HttpStatusCode.OK, page.ToJsonString());
        var found = page["items"]!.AsArray().Single(item => (string?)item!["punchId"] == (string?)punch["punchId"])!;
        ((string?)found["status"], (string?)found["statusReasonCategory"]).ShouldBe(("UnderReview", "LocationNotVerified"), page.ToJsonString());
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>
    /// What <c>GET /me/punch-context</c> tells the person now (RN-141): a labour relation in force, the work mode of the day and the channels of their rule
    /// in it, once each and in the order of 06. The page offers its button only when the browser is one of them (RF-VER-011, 09 F-02).
    /// </summary>
    private protected static async Task ShouldPunchFromAsync(HttpClient client, string workMode, params string[] channels)
    {
        var (status, context, _) = await SendAsync(client, HttpMethod.Get, MyPunchContextPath);
        status.ShouldBe(HttpStatusCode.OK, context.ToJsonString());
        ((string?)context["status"], (string?)context["workMode"]).ShouldBe(("Active", workMode), context.ToJsonString());
        context["channels"]!.AsArray().Select(static channel => (string?)channel).ShouldBe(channels, context.ToJsonString());
    }

    /// <summary>The methods of the rule of the person now by type of punch, as <c>GET /me/punch-context</c> gives them (07, RN-141; BLK-F1-007 part 7e-2).</summary>
    private protected static async Task ShouldAskAsync(HttpClient client, string methods)
    {
        var (status, context, _) = await SendAsync(client, HttpMethod.Get, MyPunchContextPath);
        status.ShouldBe(HttpStatusCode.OK, context.ToJsonString());
        context["methods"].ShouldNotBeNull(context.ToJsonString()).ToJsonString().ShouldBe(methods);
    }

    /// <summary>A rule of verification with <paramref name="onSite"/> on site, and remote and in the field as the rule by default (02 §4.1).</summary>
    private protected static async Task<string> ChannelRuleIdAsync(HttpClient admin, string name, string onSite)
    {
        var draft = new JsonObject
        {
            ["name"] = name,
            ["expression"] = new JsonObject
            {
                ["byWorkMode"] = new JsonObject
                {
                    ["OnSite"] = JsonNode.Parse(onSite),
                    ["Remote"] = JsonNode.Parse("""{"allowedChannels":["Web","App"],"default":{"allOf":[]}}"""),
                    ["Field"] = JsonNode.Parse("""{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}"""),
                },
            },
        };
        var (status, rule, _) = await SendAsync(admin, HttpMethod.Post, "/api/v1/verification-rules", draft);
        status.ShouldBe(HttpStatusCode.Created, rule.ToJsonString());
        return (string)rule["id"]!;
    }
}
