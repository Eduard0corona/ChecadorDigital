using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Persistence;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// "Mi equipo hoy" (07 <c>GET /team/today</c>; UX-050; RF-REP-001, RF-REP-011, SEC-002; BLK-F1-032 part 32c-2) over SQL Server: the rows of the date of
/// <c>rep.DailyEmployeeFact</c> within the real scope of <c>Team.View</c>, the shift of 22:00 on its date with the presence of
/// <c>time.EmployeePunchState</c>, the list by urgency with the names of Organization in pages, its tag for a 304 and no-store, and the rows of yesterday
/// on the structure of their date too (D54 DD-1).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string TeamTodayPath = "/api/v1/team/today";

    /// <summary>22:15 of 3-dec-2026 in Mexico City.</summary>
    private protected static readonly Instant QuarterPastTen = Instant.FromUtc(2026, 12, 4, 4, 15);
}

public sealed partial class StructureEndpointsTeamTodayTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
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

    [Fact]
    public async Task RF_REP_011_D54_DD_1_yesterday_on_my_team_today_shows_only_the_workers_on_the_team_on_that_date()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var moved = await MovedTodayAsync(api, admin, ScopeToday.InZone(MexicoCity).Date);
        using var bruno = await LinkedPersonAsync(identity, api, moved.Bruno);
        using var ana = await LinkedPersonAsync(identity, api, moved.Ana);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);

        // Yesterday Carla was not on Bruno's team: he does not get her row (state, entry, flags), also narrowed to his team.
        var yesterday = await TeamTodayAsync(bruno, "?date=" + moved.Yesterday);
        yesterday.Status.ShouldBe(HttpStatusCode.OK);
        People(yesterday.Body).ShouldBe([moved.Dario]);
        Counter(yesterday.Body, "scheduled").ShouldBe(1);
        People((await TeamTodayAsync(bruno, $"?date={moved.Yesterday}&scope=direct")).Body).ShouldBe([moved.Dario]);

        // Today (without date, or with the date of today) the scope of today alone decides: Carla is on his team, whatever her row of today says (S6).
        People((await TeamTodayAsync(bruno)).Body).ShouldBe([moved.Carla, moved.Dario], ignoreOrder: true);
        People((await TeamTodayAsync(bruno, "?date=" + moved.Today)).Body).ShouldBe([moved.Carla, moved.Dario], ignoreOrder: true);

        // Ana stopped seeing Carla with the transfer, yesterday too; human resources of the whole tenant and the administrator see every row of yesterday.
        People((await TeamTodayAsync(ana, "?date=" + moved.Yesterday)).Body).ShouldBe([moved.Elena]);
        People((await TeamTodayAsync(ana)).Body).ShouldBe([moved.Elena]);
        People((await TeamTodayAsync(hr, "?date=" + moved.Yesterday)).Body).ShouldBe([moved.Carla, moved.Dario, moved.Elena], ignoreOrder: true);
        People((await TeamTodayAsync(admin, "?date=" + moved.Yesterday)).Body).ShouldBe([moved.Carla, moved.Dario, moved.Elena], ignoreOrder: true);

        static List<string> People(JsonObject body) => [.. body["people"]!.AsArray().Select(static person => person!["employeeId"]!.GetValue<string>())];
    }

    [Fact]
    public async Task RF_REP_011_D54_DD_1_the_csv_of_my_team_today_of_yesterday_holds_only_the_workers_on_the_team_on_that_date()
    {
        // The real clock, held still: the CSV asks for a recent authentication against it (as in RF_REP_012_the_csv_of_my_team_today_…).
        var start = Instant.FromUnixTimeMilliseconds(SystemClock.Instance.GetCurrentInstant().ToUnixTimeMilliseconds());
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(
            identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(start))));
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var moved = await MovedTodayAsync(api, admin, start.InZone(MexicoCity).Date);
        using var bruno = await LinkedPersonAsync(identity, api, moved.Bruno);
        using var ana = await LinkedPersonAsync(identity, api, moved.Ana);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);

        // Yesterday Carla was not on Bruno's team: her line is not in his file, by id or by name.
        var file = await TeamTodayExportAsync(bruno, "?date=" + moved.Yesterday);
        file.Status.ShouldBe(HttpStatusCode.OK, file.Text);
        file.FileName.ShouldBe($"REP-003_{moved.Yesterday}.csv");
        Lines(file.Text).ShouldBe([moved.Dario]);
        file.Text.ShouldNotContain(moved.Carla);
        file.Text.ShouldNotContain("Mena");

        // Today she is on his file; Ana's file of yesterday no longer has her; human resources of the whole tenant still get every line of yesterday.
        Lines((await TeamTodayExportAsync(bruno)).Text).ShouldBe([moved.Carla, moved.Dario], ignoreOrder: true);
        Lines((await TeamTodayExportAsync(ana, "?date=" + moved.Yesterday)).Text).ShouldBe([moved.Elena]);
        Lines((await TeamTodayExportAsync(hr, "?date=" + moved.Yesterday)).Text).ShouldBe([moved.Carla, moved.Dario, moved.Elena], ignoreOrder: true);

        // The id of the worker of each line (comma, the separator by default), without the header nor the end of the last line.
        static List<string> Lines(string text) =>
            [.. text.Split("\r\n").Skip(1).Where(static line => line.Length > 0).Select(static line => line.Split(',')[0])];
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>
    /// Carla and Elena reported to Ana and Darío to Bruno for a week; on <paramref name="today"/> Carla moves to Bruno's team. Each row of yesterday and of
    /// today carries the manager of its date, except Carla's row of today, written before the transfer, which still names Ana.
    /// </summary>
    private protected static async Task<MovedToday> MovedTodayAsync(ApiServer api, HttpClient admin, LocalDate today)
    {
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        var dario = await WorkerIdAsync(admin, Named(Worker("E-004", alfa, centro, kioskOnly: true), "Darío", "Luna"));
        var elena = await WorkerIdAsync(admin, Named(Worker("E-005", alfa, centro, kioskOnly: true), "Elena", "Paz"));
        var aWeekAgo = LocalDatePattern.Iso.Format(today.PlusDays(-7));
        foreach (var (report, manager) in ((string, string)[])[(carla, ana), (elena, ana), (dario, bruno)])
        {
            (await SendAsync(admin, HttpMethod.Post, ManagerOf(report), Manager(manager, aWeekAgo))).Status.ShouldBe(HttpStatusCode.Created);
        }

        (await SendAsync(admin, HttpMethod.Post, ManagerOf(carla), Manager(bruno, LocalDatePattern.Iso.Format(today)))).Status.ShouldBe(HttpStatusCode.Created);
        var yesterday = today.PlusDays(-1);
        await TodayFactsAsync(
            api,
            [
                OnDate(carla, alfa, centro, yesterday, ana), OnDate(elena, alfa, centro, yesterday, ana), OnDate(dario, alfa, centro, yesterday, bruno),
                OnDate(carla, alfa, centro, today, ana), OnDate(elena, alfa, centro, today, ana), OnDate(dario, alfa, centro, today, bruno),
            ]);
        return new MovedToday(ana, bruno, carla, dario, elena, LocalDatePattern.Iso.Format(today), LocalDatePattern.Iso.Format(yesterday));
    }

    /// <summary>
    /// A row of <paramref name="date"/> of a worker scheduled at 09:00 in Mexico City with 10 minutes of tolerance, with the manager of that date (04
    /// §2.2), as the consumer of the daily fact writes it.
    /// </summary>
    private protected static DailyEmployeeFact OnDate(string employee, string employer, string workSite, LocalDate date, string manager) => new()
    {
        TenantId = TestDatabase.TenantA,
        EmployeeId = EmployeeId.From(Guid.Parse(employee)),
        WorkdayDate = date.ToDateOnly(),
        FactVersion = 1,
        UpdatedAtUtc = date.AtStartOfDayInZone(MexicoCity).ToDateTimeUtc(),
        EmployerId = Guid.Parse(employer),
        WorkSiteId = Guid.Parse(workSite),
        ManagerEmployeeId = EmployeeId.From(Guid.Parse(manager)),
        DayKind = "Workday",
        ScheduleKind = "Fixed",
        ExpectedStartUtc = date.At(new LocalTime(9, 0)).InZoneStrictly(MexicoCity).ToDateTimeUtc(),
        ExpectedStartLocalMinute = 540,
        ShiftStartLocalMinute = 540,
        RegistrationGraceMinutes = 10,
        AgreementStatus = "Accepted",
        ReferenceTimeZone = "America/Mexico_City",
        EffectiveWorkMode = "OnSite",
        ScheduledMinutes = 480,
    };

    /// <summary>The workers of <see cref="MovedTodayAsync"/> and the dates of today and yesterday (<c>yyyy-MM-dd</c>).</summary>
    private protected sealed record MovedToday(string Ana, string Bruno, string Carla, string Dario, string Elena, string Today, string Yesterday);

    /// <summary>A row of 3-dec-2026 of a synthetic worker of the shift of 22:00 in Mexico City (04:00 UTC of the 4th) with 10 minutes of tolerance.</summary>
    private protected static DailyEmployeeFact NightShift(Guid worker) => Shift(worker, Instant.FromUtc(2026, 12, 4, 4, 0), 22 * 60);

    /// <summary>A row of 3-dec-2026 of a synthetic worker of the shift of 09:00 in Mexico City.</summary>
    private protected static DailyEmployeeFact DayShift(Guid worker) => Shift(worker, Instant.FromUtc(2026, 12, 3, 15, 0), 9 * 60);

    private protected static DailyEmployeeFact Shift(Guid worker, Instant start, int minute) => new()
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
    private protected static async Task WorkingAsync(ApiServer api, IEnumerable<Guid> workers, Instant at, bool onBreak = false)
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

    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? CacheControl)> TeamTodayAsync(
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
