using System.Data.SqlTypes;
using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking.Contracts.IntegrationEvents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// The review inbox (BLK-F1-018 part 18c-2; RF-VER-014, 07 API-PunchReviews): <c>GET /punch-reviews</c> lists the punches "en revisión" of the workers the
/// caller reviews, the highest severity first and the oldest first within it, by pages of a cursor, with the worker, the score, the signals by their code
/// and since when each punch has its status; filterable by status, severity, signal, work site and business dates.
/// </summary>
public sealed class ReviewInboxTests(SqlServerFixture sql)
{
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    [Fact]
    public async Task RF_VER_014_the_inbox_lists_the_punches_under_review_by_severity_then_age_with_their_worker_and_signals_by_pages()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var world = await SeedAsync(identity, api, clock);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        // High before Medium; the two High ones by the time of the punch, the oldest first, although the later one went to review first. The valid punch
        // with an Info signal is not "en revisión".
        var all = await InboxAsync(admin);
        Ids(all).ShouldBe([world.High, world.LaterHigh, world.Medium]);
        all["nextCursor"].ShouldBeNull();

        // Each item: the summary of the search, the worker by name, the risk of the view, the signals of the detail and since when it is "en revisión".
        var item = all["items"]!.AsArray()[0]!.AsObject();
        var (found, detail) = await PunchReadTests.GetAsync(admin, $"/api/v1/punches/{world.High}");
        found.ShouldBe(HttpStatusCode.OK, detail.ToJsonString());
        foreach (var (name, value) in item["punch"]!.AsObject())
        {
            JsonNode.DeepEquals(value, detail[name]).ShouldBeTrue(name);
        }

        JsonNode.DeepEquals(item["employee"], new JsonObject { ["employeeId"] = world.HighWorker.ToString(), ["displayName"] = "Persona De Prueba" })
            .ShouldBeTrue(item["employee"]!.ToJsonString());
        ((string?)item["maxSeverity"]).ShouldBe("High");
        ((int)item["riskScore"]!).ShouldBe(60);
        JsonNode.DeepEquals(item["signals"], detail["signals"]).ShouldBeTrue(item["signals"]!.ToJsonString());
        ((string?)item["signals"]![0]!["code"]).ShouldBe("PunchDuringAbsence");
        ((string?)item["statusSince"]).ShouldBe("2027-01-15T15:22:00.000Z");
        ((string?)all["items"]![1]!["statusSince"]).ShouldBe("2027-01-15T15:21:00.000Z", "LaterHigh went to review before High");
        ((string?)all["items"]![2]!["statusSince"]).ShouldBe("2027-01-15T15:20:00.000Z");

        // By pages: the cursor goes on where the page ended, in the same order.
        var first = await InboxAsync(admin, "?limit=2");
        Ids(first).ShouldBe([world.High, world.LaterHigh]);
        var next = (string)first["nextCursor"]!;
        var second = await InboxAsync(admin, $"?limit=2&cursor={Uri.EscapeDataString(next)}");
        Ids(second).ShouldBe([world.Medium]);
        second["nextCursor"].ShouldBeNull();

        // A validated punch leaves the inbox and is listed among the valid ones, by its severity, since its validation.
        clock.Now = Nine + Duration.FromMinutes(40);
        var (validated, decision) = await ReviewPunchTests.ReviewAsync(admin, world.High, "validate", [], Guid.NewGuid());
        validated.ShouldBe(HttpStatusCode.OK, decision.ToJsonString());
        Ids(await InboxAsync(admin)).ShouldBe([world.LaterHigh, world.Medium]);
        var valid = await InboxAsync(admin, "?status=Valid");
        Ids(valid).ShouldBe([world.High, world.Info]);
        ((string?)valid["items"]![0]!["statusSince"]).ShouldBe("2027-01-15T15:40:00.000Z");
        ((string?)valid["items"]![1]!["maxSeverity"]).ShouldBe("Info");
        ((string?)valid["items"]![1]!["punch"]!["status"]).ShouldBe("Valid");

        // Two more punches of Medium at the same instant, after the first one: by pages of one, every branch of the cursor (a lower rank, the same rank at a
        // later time, the same rank and time by the id in the order of SQL Server) lists each punch once and in order.
        clock.Now = Nine + Duration.FromMinutes(50);
        var (_, oneClient) = await WorkerAsync(identity, api);
        var (_, otherClient) = await WorkerAsync(identity, api);
        using (oneClient)
        using (otherClient)
        {
            var one = await RiskSignalAdditionTests.PunchAsync(oneClient, clock.Now);
            var other = await RiskSignalAdditionTests.PunchAsync(otherClient, clock.Now);
            await using (var worker = RiskSignalAdditionTests.Worker(identity.Database, clock))
            {
                foreach (var punch in new[] { one, other })
                {
                    await RiskSignalAdditionTests.SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, SignalCode.ImpossibleTravel, SignalSeverityCode.Medium));
                }

                await RiskSignalAdditionTests.DeliverAsync(worker, identity.Database);
            }

            var walked = new List<Guid>();
            string? cursor = null;
            do
            {
                var page = await InboxAsync(admin, cursor is null ? "?limit=1" : $"?limit=1&cursor={Uri.EscapeDataString(cursor)}");
                Ids(page).Length.ShouldBe(1);
                walked.AddRange(Ids(page));
                cursor = (string?)page["nextCursor"];
            }
            while (cursor is not null);

            walked.ShouldBe([world.LaterHigh, world.Medium, .. new[] { one, other }.OrderBy(static id => new SqlGuid(id))]);
        }
    }

    [Fact]
    public async Task RF_VER_014_the_inbox_filters_by_status_severity_signal_site_and_dates_within_the_scope_of_the_reviewer()
    {
        var clock = new FieldEncryptionTests.MutableClock(Nine);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        var world = await SeedAsync(identity, api, clock);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        Ids(await InboxAsync(admin, "?severity=Medium")).ShouldBe([world.Medium]);
        Ids(await InboxAsync(admin, "?severity=High&severity=Medium&severity=High")).ShouldBe([world.High, world.LaterHigh, world.Medium]);
        Ids(await InboxAsync(admin, "?signal=PunchDuringAbsence")).ShouldBe([world.High, world.LaterHigh]);
        Ids(await InboxAsync(admin, "?signal=OutsideScheduleWork")).ShouldBeEmpty();
        Ids(await InboxAsync(admin, "?signal=OutsideScheduleWork&status=Valid")).ShouldBe([world.Info]);
        Ids(await InboxAsync(admin, "?status=Valid&status=UnderReview")).ShouldBe([world.High, world.LaterHigh, world.Medium, world.Info]);
        Ids(await InboxAsync(admin, "?status=Invalidated")).ShouldBeEmpty();
        Ids(await InboxAsync(admin, $"?workSiteId={world.SiteOfLaterHigh}")).ShouldBe([world.LaterHigh]);

        // 09:00 in UTC is 03:00 of the 15th in Mexico City, the zone of reference of every punch.
        Ids(await InboxAsync(admin, "?from=2027-01-15&to=2027-01-15")).ShouldBe([world.High, world.LaterHigh, world.Medium]);
        Ids(await InboxAsync(admin, "?from=2027-01-16")).ShouldBeEmpty();
        Ids(await InboxAsync(admin, "?to=2027-01-14")).ShouldBeEmpty();

        // The scope bounds the workers: HR of the work site of one worker sees only theirs; a worker does not review.
        using var hr = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, world.MediumWorker));
        Ids(await InboxAsync(hr)).ShouldBe([world.Medium]);
        Ids(await InboxAsync(hr, $"?workSiteId={world.SiteOfLaterHigh}")).ShouldBeEmpty();
        var (forbidden, _) = await PunchReadTests.GetAsync(world.MediumClient, "/api/v1/punch-reviews");
        forbidden.ShouldBe(HttpStatusCode.Forbidden);

        var (notFound, missing) = await PunchReadTests.GetAsync(admin, $"/api/v1/punch-reviews?workSiteId={Guid.CreateVersion7()}");
        notFound.ShouldBe(HttpStatusCode.NotFound, missing.ToJsonString());

        // The shape of the filters; a cursor is of the filters it was given with.
        foreach (var (query, field) in new[]
        {
            ("?severity=Critical", "severity"),
            ("?signal=Teleport", "signal"),
            ("?status=Pending", "status"),
            ("?from=15-01-2027", "from"),
            ("?from=2027-01-16&to=2027-01-15", "to"),
            ("?limit=0", "limit"),
            ("?limit=201", "limit"),
            ("?cursor=nope", "cursor"),
        })
        {
            var (status, problem) = await PunchReadTests.GetAsync(admin, "/api/v1/punch-reviews" + query);
            status.ShouldBe(HttpStatusCode.BadRequest, query);
            problem["errors"]!.AsObject().ContainsKey(field).ShouldBeTrue(problem.ToJsonString());
        }

        var cursor = (string)(await InboxAsync(admin, "?limit=1"))["nextCursor"]!;
        var (refused, other) = await PunchReadTests.GetAsync(admin, $"/api/v1/punch-reviews?limit=1&severity=High&cursor={Uri.EscapeDataString(cursor)}");
        refused.ShouldBe(HttpStatusCode.BadRequest, other.ToJsonString());
        other["errors"]!.AsObject().ContainsKey("cursor").ShouldBeTrue(other.ToJsonString());
    }

    /// <summary>
    /// Four workers, each at their own work site, punch at 09:00, 09:05, 09:10 and 09:15 (UTC 15:00 onwards). Then Attendance and the detectors after the
    /// punch add a signal to each one (18b), one minute apart: <c>ImpossibleTravel</c> Medium to the first (to review, 30), <c>PunchDuringAbsence</c> High
    /// to the third and then to the second (to review, 60: the order by the age of the punch is not the order of <c>statusSince</c>), and
    /// <c>OutsideScheduleWork</c> Info to the fourth, which stays valid.
    /// </summary>
    private static async Task<World> SeedAsync(IdentityServer identity, ApiServer api, FieldEncryptionTests.MutableClock clock)
    {
        var (mediumWorker, mediumClient) = await WorkerAsync(identity, api);
        var (highWorker, highClient) = await WorkerAsync(identity, api);
        var (laterWorker, laterClient) = await WorkerAsync(identity, api);
        var (_, infoClient) = await WorkerAsync(identity, api);
        var medium = await PunchAtAsync(mediumClient, clock, Nine);
        var high = await PunchAtAsync(highClient, clock, Nine + Duration.FromMinutes(5));
        var laterHigh = await PunchAtAsync(laterClient, clock, Nine + Duration.FromMinutes(10));
        var info = await PunchAtAsync(infoClient, clock, Nine + Duration.FromMinutes(15));
        highClient.Dispose();
        laterClient.Dispose();
        infoClient.Dispose();

        await using (var worker = RiskSignalAdditionTests.Worker(identity.Database, clock))
        {
            foreach (var (minute, punch, code, severity) in new[]
            {
                (20, medium, SignalCode.ImpossibleTravel, SignalSeverityCode.Medium),
                (21, laterHigh, SignalCode.PunchDuringAbsence, SignalSeverityCode.High),
                (22, high, SignalCode.PunchDuringAbsence, SignalSeverityCode.High),
                (23, info, SignalCode.OutsideScheduleWork, SignalSeverityCode.Info),
            })
            {
                clock.Now = Nine + Duration.FromMinutes(minute);
                await RiskSignalAdditionTests.SendAsync(worker, TestDatabase.TenantA, new AddRiskSignalV1(punch, code, severity));
                await RiskSignalAdditionTests.DeliverAsync(worker, identity.Database);
            }
        }

        return new World(
            medium, high, laterHigh, info, mediumWorker, highWorker, await ReviewPunchTests.SiteAsync(identity.Database, laterWorker), mediumClient);
    }

    private static async Task<Guid> PunchAtAsync(HttpClient client, FieldEncryptionTests.MutableClock clock, Instant at)
    {
        clock.Now = at;
        return await RiskSignalAdditionTests.PunchAsync(client, at);
    }

    private static async Task<JsonObject> InboxAsync(HttpClient client, string query = "")
    {
        var (status, body) = await PunchReadTests.GetAsync(client, "/api/v1/punch-reviews" + query);
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        return body;
    }

    private static Guid[] Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => Guid.Parse((string)item!["punch"]!["punchId"]!))];

    /// <summary>The punches of <see cref="SeedAsync"/>, the workers of two of them, the work site of the third and the session of the first worker.</summary>
    private sealed record World(
        Guid Medium, Guid High, Guid LaterHigh, Guid Info, Guid MediumWorker, Guid HighWorker, Guid SiteOfLaterHigh, HttpClient MediumClient);
}
