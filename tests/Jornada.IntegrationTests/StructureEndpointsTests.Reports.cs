using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The reports on screen (07 <c>GET /reports/{reportCode}</c>; RF-REP-006, RF-REP-011, SEC-002, SEC-003; BLK-F1-032 part 32d-1) over SQL Server: the
/// rows of <c>rep.DailyEmployeeFact</c> of a past range within the real scope of <c>Report.View</c>, on the structure of the date of each row, with
/// their filters, groups and pages. The rows are written as the consumer of the daily fact does; synthetic names (11 §3.4).
/// </summary>
public sealed partial class StructureEndpointsTests
{
    private const string ReportsPath = "/api/v1/reports";

    [Fact]
    public async Task RF_REP_011_CA1_human_resources_of_employer_A_get_only_the_rows_of_A_in_a_report_and_a_transfer_shows_only_the_dates_since()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centroA) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (beta, centroB) = await StructureAsync(admin, "BET990101AB2", "CDMX-02");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centroA, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centroA, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("B-001", beta, centroB, kioskOnly: true), "Carla", "Mena"));

        // Monday 2 to Friday 6 of November 2026: Ana in A, Carla in B, Bruno in B until Tuesday and in A since Wednesday (he is of A today).
        await TodayFactsAsync(
            api,
            [
                .. Week(ana, alfa, centroA), .. Week(carla, beta, centroB), .. Week(bruno, beta, centroB, until: 3), .. Week(bruno, alfa, centroA, from: 4),
            ]);
        using var hrOfAlfa = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(alfa));

        var report = await ReportAsync(hrOfAlfa, "attendance", Range);
        report.Status.ShouldBe(HttpStatusCode.OK);
        report.CacheControl.ShouldBe("no-store");
        (Figure(report.Body, "workers"), Figure(report.Body, "workerDays")).ShouldBe((2, 8), "CA1, and Bruno only since his transfer (S6)");
        report.Body["reportCode"]!.GetValue<string>().ShouldBe("REP-005");
        report.Body["metricVersion"]!.GetValue<string>().ShouldBe("met/v1");
        report.Body["notices"]!.AsArray().Select(static notice => notice!.GetValue<string>()).ShouldContain("AuthorizedAbsencesNotRecorded");
        report.Body["totals"]!["attendance"]!["attendanceRate"]!["denominator"]!.GetValue<long>().ShouldBe(8);

        // The tenant administrator sees the three of them; a filter narrows on the employer of the date of each row, and a group goes by it, with its name.
        Figure((await ReportAsync(admin, "REP-005", Range)).Body, "workerDays").ShouldBe(15);
        Figure((await ReportAsync(admin, "attendance", Range + $"&employerId={beta}")).Body, "workerDays").ShouldBe(7);
        Figure((await ReportAsync(hrOfAlfa, "attendance", Range + $"&employerId={beta}")).Body, "workerDays").ShouldBe(0, "a filter never widens");
        var byEmployer = await ReportAsync(admin, "attendance", Range + "&groupBy=employer&granularity=day&limit=3");
        byEmployer.Body["rowCount"]!.GetValue<int>().ShouldBe(10);
        var rows = byEmployer.Body["rows"]!.AsArray();
        rows.Count.ShouldBe(3);
        rows.ShouldAllBe(row => row!["groupName"] != null);
        var next = byEmployer.Body["nextCursor"]!.GetValue<string>();
        var second = await ReportAsync(admin, "attendance", Range + $"&groupBy=employer&granularity=day&limit=3&cursor={Uri.EscapeDataString(next)}");
        second.Body["rows"]!.AsArray().Count.ShouldBe(3);
        (await ReportAsync(admin, "attendance", Range + $"&groupBy=team&cursor={Uri.EscapeDataString(next)}")).Status
            .ShouldBe(HttpStatusCode.BadRequest, "a cursor of another query (07 §1.5)");
    }

    [Fact]
    public async Task RF_REP_006_the_worked_against_scheduled_hours_and_the_filter_by_work_mode()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));

        // Five days of 480 scheduled minutes: 510 worked on Monday, Wednesday and Friday at the site, 480 on Tuesday and Thursday remote.
        await TodayFactsAsync(
            api,
            [
                .. Week(ana, alfa, centro).Select(static fact => fact.WorkdayDate.Day is 3 or 5 ? Worked(fact, 480, "Remote") : Worked(fact, 510)),
            ]);

        var report = await ReportAsync(admin, "worked-vs-scheduled", Range);
        report.Status.ShouldBe(HttpStatusCode.OK);
        var worked = report.Body["totals"]!["workedTime"]!;
        worked["scheduledHours"]!["value"]!.GetValue<decimal>().ShouldBe(40m);
        worked["workedHours"]!["value"]!.GetValue<decimal>().ShouldBe(41.5m);
        worked["differenceHours"]!.GetValue<decimal>().ShouldBe(1.5m, "CA1 without the authorized part (DD-3)");
        worked["expectedHours"].ShouldBeNull("without its source: null, never 0");

        var remote = await ReportAsync(admin, "worked-vs-scheduled", Range + "&workMode=remote");
        remote.Body["totals"]!["workedTime"]!["workedHours"]!["value"]!.GetValue<decimal>().ShouldBe(16m, "CA2");
        remote.Body["filters"]!["workMode"]!.GetValue<string>().ShouldBe("remote");
    }

    [Fact]
    public async Task SEC_002_the_report_of_another_tenant_has_none_of_these_rows_and_its_filters_answer_404_to_ids_of_this_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (ventas, _) = await DepartmentAsync(admin, "VTA", "Ventas");
        var ana = await WorkerIdAsync(admin, InDepartment(Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"), ventas));
        await TodayFactsAsync(api, Week(ana, alfa, centro, department: ventas));
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);

        Figure((await ReportAsync(admin, "attendance", Range + $"&departmentId={ventas}")).Body, "workerDays").ShouldBe(5);
        var elsewhere = await ReportAsync(otherAdmin, "attendance", Range);
        elsewhere.Status.ShouldBe(HttpStatusCode.OK);
        Figure(elsewhere.Body, "workerDays").ShouldBe(0);
        elsewhere.Body["dataAsOf"].ShouldBeNull();

        // SEC-003: an employer, a work site, a department or a worker of another tenant does not exist for this one.
        foreach (var filter in (string[])[$"&employerId={alfa}", $"&workSiteId={centro}", $"&departmentId={ventas}", $"&employeeId={ana}", $"&managerId={ana}"])
        {
            var missing = await ReportAsync(otherAdmin, "attendance", Range + filter);
            missing.Status.ShouldBe(HttpStatusCode.NotFound, filter);
            missing.Body["code"]!.GetValue<string>().ShouldBe("NotFound");
        }
    }

    [Fact]
    public async Task The_options_without_a_source_are_a_422_an_unknown_report_a_404_and_more_than_10000_rows_a_422_ReportTooLarge()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);

        foreach (var query in (string[])["&mode=asClosed", "&granularity=year", "&granularity=payPeriod"])
        {
            var later = await ReportAsync(admin, "attendance", Range + query);
            later.Status.ShouldBe(HttpStatusCode.UnprocessableEntity, query);
            later.Body["code"]!.GetValue<string>().ShouldBe("ReportOptionNotAvailable");
        }

        (await ReportAsync(admin, "punctuality", Range)).Status.ShouldBe(HttpStatusCode.NotFound, "a report of 04 not built yet");
        var wrong = await ReportAsync(admin, "attendance", "?from=2026-11-30&to=2026-11-01&groupBy=everyone");
        wrong.Status.ShouldBe(HttpStatusCode.BadRequest);
        wrong.Body["errors"]!["to"].ShouldNotBeNull();
        wrong.Body["errors"]!["groupBy"].ShouldNotBeNull();
        wrong.Body.ToJsonString().ShouldNotContain("everyone");

        // 92 days of 110 workers by worker and day: 10,120 rows.
        var from = new LocalDate(2026, 8, 1);
        await TodayFactsAsync(
            api,
            [
                .. Enumerable.Range(0, 110).SelectMany(_ =>
                {
                    var worker = Guid.CreateVersion7().ToString();
                    return Enumerable.Range(0, 92).Select(day => Day(worker, Guid.Empty.ToString(), Guid.Empty.ToString(), from.PlusDays(day)));
                }),
            ]);
        var large = await ReportAsync(admin, "attendance", "?from=2026-08-01&to=2026-10-31&groupBy=employee&granularity=day");
        large.Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        large.Body["code"]!.GetValue<string>().ShouldBe("ReportTooLarge");
        (await ReportAsync(admin, "attendance", "?from=2026-08-01&to=2026-10-31&groupBy=employee")).Body["rowCount"]!.GetValue<int>().ShouldBe(110);
    }

    private const string Range = "?from=2026-11-02&to=2026-11-06";

    /// <summary>The working days of a worker from Monday 2 to Friday 6 of November 2026 (between two days), scheduled 480 minutes, never punched.</summary>
    private static IEnumerable<DailyEmployeeFact> Week(string employee, string employer, string workSite, int from = 2, int until = 6, string? department = null) =>
        Enumerable.Range(from, until - from + 1).Select(day => Day(employee, employer, workSite, new LocalDate(2026, 11, day), department));

    /// <summary>A scheduled date of 480 minutes in Mexico City without punches: a closed day "Sin registro".</summary>
    private static DailyEmployeeFact Day(string employee, string employer, string workSite, LocalDate date, string? department = null) => new()
    {
        TenantId = TestDatabase.TenantA,
        EmployeeId = EmployeeId.From(Guid.Parse(employee)),
        WorkdayDate = date.ToDateOnly(),
        FactVersion = 1,
        UpdatedAtUtc = ScopeToday.ToDateTimeUtc(),
        EmployerId = Guid.Parse(employer),
        WorkSiteId = Guid.Parse(workSite),
        DepartmentId = department is null ? null : Guid.Parse(department),
        DayKind = "Workday",
        ScheduleKind = "Fixed",
        AgreementStatus = "Accepted",
        NoAgreement = false,
        ReferenceTimeZone = "America/Mexico_City",
        EffectiveWorkMode = "OnSite",
        ScheduledMinutes = 480,
        PunchCount = 0,
        PunchValidCount = 0,
        PunchUnderReviewCount = 0,
        PunchInitialUnderReviewCount = 0,
        PunchInvalidatedCount = 0,
        PunchByCorrectionCount = 0,
    };

    /// <summary>The date worked <paramref name="minutes"/> in one day workday with two valid punches, in a work mode.</summary>
    private static DailyEmployeeFact Worked(DailyEmployeeFact day, int minutes, string workMode = "OnSite") => new()
    {
        TenantId = day.TenantId,
        EmployeeId = day.EmployeeId,
        WorkdayDate = day.WorkdayDate,
        FactVersion = 1,
        CalculationVersion = 1,
        RuleSetVersion = "LFT-2026-05",
        UpdatedAtUtc = day.UpdatedAtUtc,
        EmployerId = day.EmployerId,
        WorkSiteId = day.WorkSiteId,
        DepartmentId = day.DepartmentId,
        DayKind = "Workday",
        ScheduleKind = "Fixed",
        AgreementStatus = "Accepted",
        NoAgreement = false,
        WorkdayType = "Day",
        ActualWorkdayType = "Day",
        ReferenceTimeZone = day.ReferenceTimeZone,
        EffectiveWorkMode = workMode,
        ScheduledMinutes = day.ScheduledMinutes,
        GrossMinutes = minutes,
        EffectiveMinutes = minutes,
        WorkdayCount = 1,
        PunchCount = 2,
        PunchValidCount = 2,
        PunchUnderReviewCount = 0,
        PunchInitialUnderReviewCount = 0,
        PunchInvalidatedCount = 0,
        PunchByCorrectionCount = 0,
    };

    private static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> ReportAsync(HttpClient client, string reportCode, string query)
    {
        using var response = await client.GetAsync($"{ReportsPath}/{reportCode}{query}", Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    private static int Figure(JsonObject report, string name) => report["totals"]![name]!.GetValue<int>();
}
