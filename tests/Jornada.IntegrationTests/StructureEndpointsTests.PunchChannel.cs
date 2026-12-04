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
public sealed partial class StructureEndpointsTests
{
    private const string MyPunchContextPath = "/api/v1/me/punch-context";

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

    /// <summary>
    /// What <c>GET /me/punch-context</c> tells the person now (RN-141): a labour relation in force, the work mode of the day and the channels of their rule
    /// in it, once each and in the order of 06. The page offers its button only when the browser is one of them (RF-VER-011, 09 F-02).
    /// </summary>
    private static async Task ShouldPunchFromAsync(HttpClient client, string workMode, params string[] channels)
    {
        var (status, context, _) = await SendAsync(client, HttpMethod.Get, MyPunchContextPath);
        status.ShouldBe(HttpStatusCode.OK, context.ToJsonString());
        ((string?)context["status"], (string?)context["workMode"]).ShouldBe(("Active", workMode), context.ToJsonString());
        context["channels"]!.AsArray().Select(static channel => (string?)channel).ShouldBe(channels, context.ToJsonString());
    }

    /// <summary>A rule of verification with <paramref name="onSite"/> on site, and remote and in the field as the rule by default (02 §4.1).</summary>
    private static async Task<string> ChannelRuleIdAsync(HttpClient admin, string name, string onSite)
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
