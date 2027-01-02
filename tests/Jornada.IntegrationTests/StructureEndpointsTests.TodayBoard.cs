using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The board of the day (07 <c>GET /dashboards/today</c>; RF-REP-001, RF-REP-011, SEC-002, SEC-003; BLK-F1-032 part 32c-1) over SQL Server: the rows of
/// today of <c>rep.DailyEmployeeFact</c> within the real scope of <c>Team.View</c>, narrowed to the team of the caller, filtered by work site and
/// department, with its tag for a 304 and no-store. The workers of these tests never punch, at noon each one scheduled at 09:00 is "sin registrar", except
/// in the one of the presence live: there the state of work of <c>time.EmployeePunchState</c> makes some of them present.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string TodayBoardPath = "/api/v1/dashboards/today";
}

public sealed partial class StructureEndpointsTodayBoardTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_REP_001_CA2_a_manager_sees_on_the_board_of_the_day_only_the_workers_within_their_reach()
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
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(bruno), Manager(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(carla), Manager(ana, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(admin, HttpMethod.Post, ManagerOf(dario), Manager(bruno, "2026-12-01"))).Status.ShouldBe(HttpStatusCode.Created);
        await TodayFactsAsync(api, [Today(bruno, alfa, centro), Today(carla, alfa, centro), Today(dario, alfa, centro), Today(elena, alfa, centro)]);
        using var anaClient = await LinkedPersonAsync(identity, api, ana);

        // Ana manages Bruno and Carla: Darío reports to Bruno and Elena to nobody, so they are not hers (the direct reports, as the scope of Team.View).
        var board = await TodayBoardAsync(anaClient);
        board.Status.ShouldBe(HttpStatusCode.OK);
        (Counter(board.Body, "scheduled"), Counter(board.Body, "notRegistered"), Counter(board.Body, "present")).ShouldBe((2, 2, 0), "CA2");
        board.Body["date"]!.GetValue<string>().ShouldBe("2026-12-03");
        board.Body["metricVersion"]!.GetValue<string>().ShouldBe("met/v1");
        board.Body["counters"]!["late"].ShouldBeNull("without its source a counter is null, never 0");
        board.Body["counters"]!["kiosksOffline"].ShouldBeNull();
        Counter(board.Body, "withoutAgreement").ShouldBe(0);
        (await TodayBoardAsync(anaClient, "?scope=direct")).Body["counters"]!["scheduled"]!.GetValue<int>().ShouldBe(2);
        (await TodayBoardAsync(anaClient, "?scope=chain")).Body["counters"]!["scheduled"]!.GetValue<int>()
            .ShouldBe(2, "the chain narrows the scope of the permission, it never widens it");

        // The tenant administrator reaches the whole tenant; narrowed to their own team, they have none (no employee record).
        Counter((await TodayBoardAsync(admin)).Body, "scheduled").ShouldBe(4);
        Counter((await TodayBoardAsync(admin, "?scope=direct")).Body, "scheduled").ShouldBe(0);

        // Any other value of scope is a validation problem of the catalogue (07 §1.5), in es-MX, that echoes nothing.
        var wrong = await TodayBoardAsync(anaClient, "?scope=everyone");
        wrong.Status.ShouldBe(HttpStatusCode.BadRequest);
        wrong.Body["code"]!.GetValue<string>().ShouldBe("ValidationFailed");
        wrong.Body["errors"]!["scope"].ShouldNotBeNull();
        wrong.Body.ToJsonString().ShouldNotContain("everyone");

        // A worker without direct reports holds no Team.View.
        using var elenaClient = await LinkedPersonAsync(identity, api, elena, Roles.Employee);
        (await TodayBoardAsync(elenaClient)).Status.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task RF_REP_011_CA1_human_resources_of_employer_A_get_only_the_data_of_A_without_a_filter()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centroA) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (beta, centroB) = await StructureAsync(admin, "BET990101AB2", "CDMX-02");
        var (ventas, _) = await DepartmentAsync(admin, "VTA", "Ventas");
        var ana = await WorkerIdAsync(admin, InDepartment(Named(Worker("E-001", alfa, centroA, kioskOnly: true), "Ana", "Zamora"), ventas));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centroA, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("B-001", beta, centroB, kioskOnly: true), "Carla", "Mena"));
        var dario = await WorkerIdAsync(admin, Named(Worker("B-002", beta, centroB, kioskOnly: true), "Darío", "Luna"));
        var elena = await WorkerIdAsync(admin, Named(Worker("B-003", beta, centroB, kioskOnly: true), "Elena", "Paz"));
        await TodayFactsAsync(
            api,
            [
                Today(ana, alfa, centroA, ventas), Today(bruno, alfa, centroA, agreement: "WithoutAgreement"), Today(carla, beta, centroB),
                Today(dario, beta, centroB), Today(elena, beta, centroB, ventas),
            ]);
        using var hrOfAlfa = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(alfa));

        var board = await TodayBoardAsync(hrOfAlfa);
        board.Status.ShouldBe(HttpStatusCode.OK);
        (Counter(board.Body, "scheduled"), Counter(board.Body, "notRegistered"), Counter(board.Body, "withoutAgreement")).ShouldBe((2, 2, 1), "CA1");

        // A filter narrows the scope, never widens it: the work site of B is empty for them, and Ventas holds Ana only (Elena is of B).
        Counter((await TodayBoardAsync(hrOfAlfa, $"?workSiteId={centroB}")).Body, "scheduled").ShouldBe(0);
        Counter((await TodayBoardAsync(hrOfAlfa, $"?workSiteId={centroA}")).Body, "scheduled").ShouldBe(2);
        Counter((await TodayBoardAsync(hrOfAlfa, $"?departmentId={ventas}")).Body, "scheduled").ShouldBe(1);
        Counter((await TodayBoardAsync(admin, $"?departmentId={ventas}")).Body, "scheduled").ShouldBe(2);
        Counter((await TodayBoardAsync(admin)).Body, "scheduled").ShouldBe(5);
    }

    [Fact]
    public async Task SEC_002_the_board_of_another_tenant_has_none_of_these_workers_and_its_filters_answer_404_to_ids_of_this_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (ventas, _) = await DepartmentAsync(admin, "VTA", "Ventas");
        var ana = await WorkerIdAsync(admin, InDepartment(Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"), ventas));
        await TodayFactsAsync(api, [Today(ana, alfa, centro, ventas)]);
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);

        Counter((await TodayBoardAsync(admin)).Body, "scheduled").ShouldBe(1);
        var elsewhere = await TodayBoardAsync(otherAdmin);
        elsewhere.Status.ShouldBe(HttpStatusCode.OK);
        (Counter(elsewhere.Body, "scheduled"), Counter(elsewhere.Body, "notRegistered")).ShouldBe((0, 0));
        elsewhere.Body["presenceRate"]!["value"].ShouldBeNull();

        // SEC-003: a work site or a department of another tenant does not exist for this one, the same answer as one that never existed.
        foreach (var query in (string[])[$"?workSiteId={centro}", $"?departmentId={ventas}", $"?workSiteId={Guid.CreateVersion7()}"])
        {
            var missing = await TodayBoardAsync(otherAdmin, query);
            missing.Status.ShouldBe(HttpStatusCode.NotFound, query);
            missing.Body["code"]!.GetValue<string>().ShouldBe("NotFound");
        }
    }

    [Fact]
    public async Task MET_005_the_board_counts_who_is_working_or_on_a_break_now_from_the_live_state_of_TimeTracking()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("E-003", alfa, centro, kioskOnly: true), "Carla", "Mena"));
        var dario = await WorkerIdAsync(admin, Named(Worker("E-004", alfa, centro, kioskOnly: true), "Darío", "Luna"));
        await TodayFactsAsync(api, [Today(ana, alfa, centro), Today(bruno, alfa, centro), Today(carla, alfa, centro), Today(dario, alfa, centro)]);
        await WorkingAsync(api, [Guid.Parse(ana), Guid.Parse(bruno)], ScopeToday);
        await WorkingAsync(api, [Guid.Parse(carla)], ScopeToday, onBreak: true);

        // At noon Ana and Bruno are working and Carla is on a break: three present of four scheduled, and only Darío "sin registrar". The rows say
        // nothing of it (nobody punched when the fact was written): the presence is read live from TimeTracking, on the date of each row.
        var board = await TodayBoardAsync(admin);
        board.Status.ShouldBe(HttpStatusCode.OK);
        (Counter(board.Body, "scheduled"), Counter(board.Body, "present"), Counter(board.Body, "working"), Counter(board.Body, "onBreak"))
            .ShouldBe((4, 3, 2, 1), "MET-005");
        Counter(board.Body, "notRegistered").ShouldBe(1);
        Counter(board.Body, "underReview").ShouldBe(0);
        var rate = board.Body["presenceRate"]!;
        (rate["numerator"]!.GetValue<long>(), rate["denominator"]!.GetValue<long>()).ShouldBe((3, 4));
    }

    [Fact]
    public async Task The_board_is_never_stored_on_the_way_and_answers_304_to_the_tag_of_the_previous_answer()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        await TodayFactsAsync(api, [Today(ana, alfa, centro)]);

        var first = await TodayBoardAsync(admin);
        first.Status.ShouldBe(HttpStatusCode.OK);
        first.CacheControl.ShouldBe("no-store");
        first.ETag.ShouldNotBeNull().ShouldStartWith("W/\"");

        var again = await TodayBoardAsync(admin, ifNoneMatch: first.ETag);
        again.Status.ShouldBe(HttpStatusCode.NotModified);
        again.ETag.ShouldBe(first.ETag);
        again.CacheControl.ShouldBe("no-store");
        (await TodayBoardAsync(admin, ifNoneMatch: $"\"other\", {first.ETag}")).Status.ShouldBe(HttpStatusCode.NotModified);
        (await TodayBoardAsync(admin, ifNoneMatch: "W/\"other\"")).Status.ShouldBe(HttpStatusCode.OK);

        // Another scope is another board with its own tag.
        var narrowed = await TodayBoardAsync(admin, "?scope=direct", ifNoneMatch: first.ETag);
        narrowed.Status.ShouldBe(HttpStatusCode.OK);
        narrowed.ETag.ShouldNotBe(first.ETag);
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>A row of today (3-dec-2026) of a worker scheduled at 09:00 in Mexico City with 10 minutes of tolerance, never punched.</summary>
    private protected static DailyEmployeeFact Today(string employee, string employer, string workSite, string? department = null, string agreement = "Accepted") => new()
    {
        TenantId = TestDatabase.TenantA,
        EmployeeId = EmployeeId.From(Guid.Parse(employee)),
        WorkdayDate = new DateOnly(2026, 12, 3),
        FactVersion = 1,
        UpdatedAtUtc = ScopeToday.ToDateTimeUtc(),
        EmployerId = Guid.Parse(employer),
        WorkSiteId = Guid.Parse(workSite),
        DepartmentId = department is null ? null : Guid.Parse(department),
        DayKind = "Workday",
        ScheduleKind = "Fixed",
        ExpectedStartUtc = Instant.FromUtc(2026, 12, 3, 15, 0).ToDateTimeUtc(),
        ExpectedStartLocalMinute = 540,
        RegistrationGraceMinutes = 10,
        AgreementStatus = agreement,
        ReferenceTimeZone = "America/Mexico_City",
        EffectiveWorkMode = "OnSite",
        ScheduledMinutes = 480,
    };

    /// <summary>Writes the rows as the consumer of the daily fact does, in tenant A.</summary>
    private protected static async Task TodayFactsAsync(ApiServer api, IEnumerable<DailyEmployeeFact> facts)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        context.DailyEmployeeFacts.AddRange(facts);
        await context.SaveChangesAsync(Token);
    }

    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? ETag, string? CacheControl)> TodayBoardAsync(
        HttpClient client, string query = "", string? ifNoneMatch = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, TodayBoardPath + query);
        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.ETag?.ToString(),
            response.Headers.CacheControl?.ToString());
    }

    private protected static int Counter(JsonObject board, string name) => board["counters"]![name]!.GetValue<int>();
}
