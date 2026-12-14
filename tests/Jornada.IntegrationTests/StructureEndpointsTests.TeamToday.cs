using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// "Mi equipo hoy" (07 <c>GET /team/today</c>; UX-050; RF-REP-001, RF-REP-011, SEC-002; BLK-F1-032 part 32c-2) over SQL Server: the rows of the date of
/// <c>rep.DailyEmployeeFact</c> within the real scope of <c>Team.View</c>, the shift of 22:00 on its date with the presence of
/// <c>time.EmployeePunchState</c>, the list by urgency with the names of Organization in pages, its tag for a 304 and no-store.
/// </summary>
public sealed partial class StructureEndpointsTests
{
    private const string TeamTodayPath = "/api/v1/team/today";

    /// <summary>22:15 of 3-dec-2026 in Mexico City.</summary>
    private static readonly Instant QuarterPastTen = Instant.FromUtc(2026, 12, 4, 4, 15);

    [Fact]
    public async Task RF_REP_001_D54_interim_the_shift_of_22_00_with_40_scheduled_at_22_15_has_35_present_and_5_not_registered()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        var night = Enumerable.Range(0, 40).Select(static _ => Guid.CreateVersion7()).ToList();
        var day = Guid.CreateVersion7();
        await using (var api = await StartAtAsync(identity, QuarterPastTen))
        {
            using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
            await TodayFactsAsync(api, [.. night.Select(static worker => NightShift(worker)), DayShift(day)]);
            await WorkingAsync(api, night.Take(35), QuarterPastTen);

            // D54 (DD-3): CA1 is not credited; "2 con retardo avisado" needs the notices of BLK-F2-005, late and lateNotified are null until then.
            var team = await TeamTodayAsync(admin, "?shift=22:00");
            team.Status.ShouldBe(HttpStatusCode.OK);
            (Counter(team.Body, "scheduled"), Counter(team.Body, "present"), Counter(team.Body, "notRegistered")).ShouldBe((40, 35, 5), "CA1");
            team.Body["counters"]!["late"].ShouldBeNull();
            team.Body["counters"]!["lateNotified"].ShouldBeNull();
            team.Body["shift"]!.GetValue<string>().ShouldBe("22:00");
            team.Body["date"]!.GetValue<string>().ShouldBe("2026-12-03");
            var people = team.Body["people"]!.AsArray();
            people.Count.ShouldBe(40);
            people.Take(5).ShouldAllBe(static person => person!["state"]!.GetValue<string>() == "NotRegistered");
            people.Skip(5).ShouldAllBe(static person => person!["state"]!.GetValue<string>() == "Working");
            people[0]!["local"]!["expectedStart"]!.GetValue<string>().ShouldBe("22:00");
            team.Body["nextCursor"].ShouldBeNull();
            team.Body["shifts"]!.AsArray().Select(static shift => (shift!["start"]!.GetValue<string>(), shift["people"]!.GetValue<int>()))
                .ShouldBe([("09:00", 1), ("22:00", 40)]);

            // Without a shift the worker of 09:00 is also scheduled, without an entry: 41 and 6.
            var whole = await TeamTodayAsync(admin);
            (Counter(whole.Body, "scheduled"), Counter(whole.Body, "notRegistered")).ShouldBe((41, 6));
        }

        // At 00:30 the shift of 22:00 is of yesterday: date names it; without date, today has no rows; before yesterday is a 400.
        await using (var api = await StartAtAsync(identity, QuarterPastTen.Plus(Duration.FromMinutes(135))))
        {
            using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
            var yesterday = await TeamTodayAsync(admin, "?shift=22:00&date=2026-12-03");
            yesterday.Status.ShouldBe(HttpStatusCode.OK);
            (Counter(yesterday.Body, "scheduled"), Counter(yesterday.Body, "present"), Counter(yesterday.Body, "notRegistered")).ShouldBe((40, 35, 5));
            Counter((await TeamTodayAsync(admin, "?shift=22:00")).Body, "scheduled").ShouldBe(0);
            var before = await TeamTodayAsync(admin, "?date=2026-12-02");
            before.Status.ShouldBe(HttpStatusCode.BadRequest);
            before.Body["errors"]!["date"].ShouldNotBeNull();
        }
    }

    [Fact]
    public async Task RF_REP_001_CA2_a_manager_sees_their_team_by_urgency_with_names_in_pages_and_nobody_else()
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
        foreach (var report in (string[])[bruno, carla, dario])
        {
            (await SendAsync(admin, HttpMethod.Post, ManagerOf(report), Manager(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        await TodayFactsAsync(api, [Today(bruno, alfa, centro), Today(carla, alfa, centro), Today(dario, alfa, centro), Today(elena, alfa, centro)]);
        await WorkingAsync(api, [Guid.Parse(carla)], ScopeToday);
        using var anaClient = await LinkedPersonAsync(identity, api, ana);

        // Bruno and Darío never came (09:00 + 10 min at noon): first, by their place; Carla is working. Elena is not of Ana.
        var first = await TeamTodayAsync(anaClient, "?limit=2");
        first.Status.ShouldBe(HttpStatusCode.OK);
        (Counter(first.Body, "scheduled"), Counter(first.Body, "notRegistered"), Counter(first.Body, "present")).ShouldBe((3, 2, 1), "CA2");
        var page = first.Body["people"]!.AsArray();
        page.Select(static person => person!["state"]!.GetValue<string>()).ShouldBe(["NotRegistered", "NotRegistered"]);
        page.Select(static person => person!["displayName"]!.GetValue<string>()).Order().ShouldBe(["Bruno Arias", "Darío Luna"]);
        page.Select(static person => person!["initials"]!.GetValue<string>()).Order().ShouldBe(["BA", "DL"]);
        var cursor = first.Body["nextCursor"]!.GetValue<string>();
        first.ETag.ShouldNotBeNull();

        var second = await TeamTodayAsync(anaClient, "?limit=2&cursor=" + Uri.EscapeDataString(cursor));
        var last = second.Body["people"]!.AsArray().ShouldHaveSingleItem()!;
        (last["displayName"]!.GetValue<string>(), last["state"]!.GetValue<string>(), last["employeeId"]!.GetValue<string>()).ShouldBe(("Carla Mena", "Working", carla));
        second.Body["nextCursor"].ShouldBeNull();
        Counter(second.Body, "scheduled").ShouldBe(3, "the counters are of the whole scope on every page");

        // A cursor of another query is a 400 (07 §1.5), and so is a shift that is not an hour; neither echoes the value.
        var other = await TeamTodayAsync(anaClient, "?limit=2&scope=direct&cursor=" + Uri.EscapeDataString(cursor));
        other.Status.ShouldBe(HttpStatusCode.BadRequest);
        other.Body["errors"]!["cursor"].ShouldNotBeNull();
        var shift = await TeamTodayAsync(anaClient, "?shift=noche");
        shift.Status.ShouldBe(HttpStatusCode.BadRequest);
        shift.Body.ToJsonString().ShouldNotContain("noche");

        // The administrator reaches the whole tenant; a worker without reports holds no Team.View.
        Counter((await TeamTodayAsync(admin)).Body, "scheduled").ShouldBe(4);
        using var elenaClient = await LinkedPersonAsync(identity, api, elena, Roles.Employee);
        (await TeamTodayAsync(elenaClient)).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SEC_002_the_team_of_another_tenant_has_none_of_these_workers_and_the_answer_is_never_stored_on_the_way()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        await TodayFactsAsync(api, [Today(ana, alfa, centro)]);
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);

        var mine = await TeamTodayAsync(admin);
        mine.Status.ShouldBe(HttpStatusCode.OK);
        mine.Body["people"]!.AsArray().ShouldHaveSingleItem()!["displayName"]!.GetValue<string>().ShouldBe("Ana Zamora");
        var elsewhere = await TeamTodayAsync(otherAdmin);
        elsewhere.Status.ShouldBe(HttpStatusCode.OK);
        Counter(elsewhere.Body, "scheduled").ShouldBe(0);
        elsewhere.Body["people"]!.AsArray().ShouldBeEmpty();
        elsewhere.Body.ToJsonString().ShouldNotContain("Zamora");

        // no-store and a 304 to the tag of the previous answer; another shift is another answer.
        mine.CacheControl.ShouldBe("no-store");
        mine.ETag.ShouldNotBeNull().ShouldStartWith("W/\"");
        var again = await TeamTodayAsync(admin, ifNoneMatch: mine.ETag);
        again.Status.ShouldBe(HttpStatusCode.NotModified);
        again.CacheControl.ShouldBe("no-store");
        (await TeamTodayAsync(admin, "?shift=09:00", ifNoneMatch: mine.ETag)).Status.ShouldBe(HttpStatusCode.OK);
    }

    /// <summary>A row of 3-dec-2026 of a synthetic worker of the shift of 22:00 in Mexico City (04:00 UTC of the 4th) with 10 minutes of tolerance.</summary>
    private static DailyEmployeeFact NightShift(Guid worker) => Shift(worker, Instant.FromUtc(2026, 12, 4, 4, 0), 22 * 60);

    /// <summary>A row of 3-dec-2026 of a synthetic worker of the shift of 09:00 in Mexico City.</summary>
    private static DailyEmployeeFact DayShift(Guid worker) => Shift(worker, Instant.FromUtc(2026, 12, 3, 15, 0), 9 * 60);

    private static DailyEmployeeFact Shift(Guid worker, Instant start, int minute) => new()
    {
        TenantId = TestDatabase.TenantA,
        EmployeeId = EmployeeId.From(worker),
        WorkdayDate = new DateOnly(2026, 12, 3),
        FactVersion = 1,
        UpdatedAtUtc = ScopeToday.ToDateTimeUtc(),
        EmployerId = Guid.CreateVersion7(),
        WorkSiteId = Guid.CreateVersion7(),
        DayKind = "Workday",
        ScheduleKind = "Fixed",
        ExpectedStartUtc = start.ToDateTimeUtc(),
        ExpectedStartLocalMinute = minute,
        ShiftStartLocalMinute = minute,
        RegistrationGraceMinutes = 10,
        AgreementStatus = "Accepted",
        ReferenceTimeZone = "America/Mexico_City",
        EffectiveWorkMode = "OnSite",
        ScheduledMinutes = 480,
    };

    /// <summary>
    /// Leaves the workers in an open workday at <paramref name="at"/>, working or on a break, as the path of a punch writes it (06 ENT-EmployeePunchState),
    /// in tenant A.
    /// </summary>
    private static async Task WorkingAsync(ApiServer api, IEnumerable<Guid> workers, Instant at, bool onBreak = false)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TimeTrackingDbContext>();
        context.EmployeePunchStates.AddRange(workers.Select(worker => new EmployeePunchState
        {
            TenantId = TestDatabase.TenantA,
            EmployeeId = EmployeeId.From(worker),
            LastPunchId = Guid.CreateVersion7(),
            LastPunchType = onBreak ? "BreakStart" : "ClockIn",
            LastTrustedOccurredAtUtc = at.Minus(Duration.FromMinutes(20)).ToDateTimeUtc(),
            WorkState = onBreak ? "OnBreak" : "Working",
            OpenWorkdayExpiresAtUtc = at.Plus(Duration.FromHours(12)).ToDateTimeUtc(),
            UpdatedAtUtc = at.ToDateTimeUtc(),
        }));
        await context.SaveChangesAsync(Token);
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? CacheControl)> TeamTodayAsync(
        HttpClient client, string query = "", string? ifNoneMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, TeamTodayPath + query);
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString(),
            response.Headers.CacheControl?.ToString());
    }
}
