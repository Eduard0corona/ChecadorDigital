using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Reporting.Persistence;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The summary of the worker (07 <c>GET /me/summary</c> of API-Me and its alias <c>GET /me/reports/summary</c>; RF-MAR-013, SEC-002, SEC-028, SEC-029;
/// BLK-F1-027 part 27b-2) over SQL Server: the days of <c>rep.DailyEmployeeFact</c> of the employee record of the session, by week or by month, never those
/// of another worker nor of another tenant. The rows are written as the consumer of the daily fact does; synthetic names (11 §3.4).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string MySummaryPath = "/api/v1/me/summary";

    private protected const string MyReportsSummaryPath = "/api/v1/me/reports/summary";

    private protected const string NovemberByWeek = "?granularity=week&from=2026-11-02&to=2026-11-29";
}

public sealed partial class StructureEndpointsMySummaryTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_MAR_013_the_worker_gets_their_own_days_by_week_and_by_month_never_those_of_another_worker_and_the_alias_answers_the_same()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centro, kioskOnly: true), "Bruno", "Arias"));

        // Ana: Monday 2 to Friday 6 of November 2026, 510 minutes on Monday and Tuesday and the other three without a punch ("Sin registro"). Bruno: the
        // same week and the next one worked, which Ana never sees.
        await TodayFactsAsync(
            api,
            [
                .. Week(ana, alfa, centro).Select(static fact => fact.WorkdayDate.Day is 2 or 3 ? Worked(fact, 510) : fact),
                .. Week(bruno, alfa, centro).Select(static fact => Worked(fact, 480)),
                .. Week(bruno, alfa, centro, from: 9, until: 13).Select(static fact => Worked(fact, 480)),
            ]);
        using var anaClient = await LinkedPersonAsync(identity, api, ana, Roles.Employee);
        using var brunoClient = await LinkedPersonAsync(identity, api, bruno, Roles.Employee);

        var summary = await MySummaryAsync(anaClient, MySummaryPath, NovemberByWeek);
        summary.Status.ShouldBe(HttpStatusCode.OK, summary.Body.ToJsonString());
        summary.CacheControl.ShouldBe("no-store");
        var body = summary.Body;
        (body["granularity"]!.GetValue<string>(), body["weekStart"]!.GetValue<string>(), body["metricVersion"]!.GetValue<string>())
            .ShouldBe(("week", "Monday", "met/v1"));
        body["notices"]!.AsArray().Select(static notice => notice!.GetValue<string>()).ShouldBe(["AuthorizedAbsencesNotRecorded", "AuthorizedOvertimeNotRecorded"]);
        SummaryPeriods(body).ShouldBe(
            [("2026-11-02", "2026-11-08", 5), ("2026-11-09", "2026-11-15", 0), ("2026-11-16", "2026-11-22", 0), ("2026-11-23", "2026-11-29", 0)],
            "her week only: Bruno's second week is not hers");
        var totals = body["totals"]!;
        totals["days"]!.GetValue<int>().ShouldBe(5);
        totals["scheduledHours"]!["numerator"]!.GetValue<long>().ShouldBe(2400);
        totals["workedHours"]!["numerator"]!.GetValue<long>().ShouldBe(1020);
        totals["differenceMinutes"]!.GetValue<long>().ShouldBe(-1380);
        totals["daysWithoutRecord"]!["value"]!.GetValue<decimal>().ShouldBe(3m, "Sin registro, never Falta");
        totals["lates"].ShouldBeNull("without its source: null, never 0");
        totals["overtimeHours"].ShouldBeNull();
        body["dataAsOf"].ShouldNotBeNull();
        body.ToJsonString().ShouldNotContain(ana, Case.Insensitive, "the caller is the worker: no id in the answer");
        body.ToJsonString().ShouldNotContain(bruno, Case.Insensitive);

        // The alias of API-Reports answers the same body (the clock of the host is fixed).
        var alias = await MySummaryAsync(anaClient, MyReportsSummaryPath, NovemberByWeek);
        alias.Status.ShouldBe(HttpStatusCode.OK);
        alias.CacheControl.ShouldBe("no-store");
        alias.Body.ToJsonString().ShouldBe(body.ToJsonString());

        // By month: October clipped to the range, without days, and November with Ana's five.
        var byMonth = await MySummaryAsync(anaClient, MySummaryPath, "?granularity=month&from=2026-10-15&to=2026-11-30");
        byMonth.Status.ShouldBe(HttpStatusCode.OK);
        byMonth.Body["weekStart"].ShouldBeNull();
        SummaryPeriods(byMonth.Body).ShouldBe([("2026-10-15", "2026-10-31", 0), ("2026-11-01", "2026-11-30", 5)]);
        (await MySummaryAsync(anaClient, MyReportsSummaryPath, "?granularity=month&from=2026-10-15&to=2026-11-30")).Body.ToJsonString()
            .ShouldBe(byMonth.Body.ToJsonString());

        // Bruno gets his ten days and never Ana's.
        var his = await MySummaryAsync(brunoClient, MySummaryPath, NovemberByWeek);
        SummaryPeriods(his.Body).ShouldBe(
            [("2026-11-02", "2026-11-08", 5), ("2026-11-09", "2026-11-15", 5), ("2026-11-16", "2026-11-22", 0), ("2026-11-23", "2026-11-29", 0)]);
        his.Body["totals"]!["workedHours"]!["numerator"]!.GetValue<long>().ShouldBe(4800);
        his.Body["totals"]!["daysWithoutRecord"]!["value"]!.GetValue<decimal>().ShouldBe(0m);
    }

    [Fact]
    public async Task SEC_002_the_summary_never_reads_the_days_of_another_tenant_not_even_those_with_the_id_of_the_worker()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centro, kioskOnly: true), "Ana", "Zamora"));
        await TodayFactsAsync(api, Week(ana, alfa, centro));

        // Rows of tenant B that carry the id of Ana, on the next week: RLS keeps them out of tenant A.
        await FactsOfTenantAsync(
            api,
            TestDatabase.TenantB,
            [
                .. Week(ana, alfa, centro, from: 9, until: 13).Select(static fact =>
                {
                    var worked = Worked(fact, 480);
                    worked.TenantId = TestDatabase.TenantB;
                    return worked;
                }),
            ]);
        using var anaClient = await LinkedPersonAsync(identity, api, ana, Roles.Employee);

        var summary = await MySummaryAsync(anaClient, MySummaryPath, NovemberByWeek);
        summary.Status.ShouldBe(HttpStatusCode.OK, summary.Body.ToJsonString());
        SummaryPeriods(summary.Body).ShouldBe(
            [("2026-11-02", "2026-11-08", 5), ("2026-11-09", "2026-11-15", 0), ("2026-11-16", "2026-11-22", 0), ("2026-11-23", "2026-11-29", 0)]);
        summary.Body["totals"]!["workedHours"]!["numerator"]!.GetValue<long>().ShouldBe(0, "the minutes of tenant B are not hers here");

        // The administrator of tenant B has no employee record there: the weeks come without days, the rows of B with that id included.
        using var otherAdmin = await PersonInAsync(identity, api, Roles.TenantAdmin, TestDatabase.TenantB.Value);
        var elsewhere = await MySummaryAsync(otherAdmin, MySummaryPath, NovemberByWeek);
        elsewhere.Status.ShouldBe(HttpStatusCode.OK);
        elsewhere.Body["totals"]!["days"]!.GetValue<int>().ShouldBe(0);
        elsewhere.Body["dataAsOf"].ShouldBeNull();
    }

    [Fact]
    public async Task The_summary_is_a_400_for_a_wrong_parameter_a_403_without_Report_View_and_empty_for_a_person_without_an_employee_record()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var devices = await PersonAsync(identity, api, Roles.DeviceAdmin);

        foreach (var path in (string[])[MySummaryPath, MyReportsSummaryPath])
        {
            // A person without an employee record (here, the administrator): the weeks of the range, without days.
            var empty = await MySummaryAsync(admin, path, NovemberByWeek);
            empty.Status.ShouldBe(HttpStatusCode.OK, path);
            SummaryPeriods(empty.Body).ShouldAllBe(static period => period.Days == 0);
            SummaryPeriods(empty.Body).Length.ShouldBe(4);
            empty.Body["dataAsOf"].ShouldBeNull();

            // 400 ValidationFailed for each wrong parameter, without repeating what was sent.
            var wrong = await MySummaryAsync(admin, path, "?granularity=quincena&from=2026-11-30&to=2026-11-01");
            wrong.Status.ShouldBe(HttpStatusCode.BadRequest, path);
            ((string?)wrong.Body["code"]).ShouldBe("ValidationFailed");
            wrong.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["granularity", "to"], ignoreOrder: true);
            wrong.Body.ToJsonString().ShouldNotContain("quincena");

            var missing = await MySummaryAsync(admin, path, string.Empty);
            missing.Status.ShouldBe(HttpStatusCode.BadRequest, path);
            missing.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["granularity", "from", "to"], ignoreOrder: true);

            var tooLong = await MySummaryAsync(admin, path, "?granularity=week&from=2026-11-01&to=2026-12-15");
            tooLong.Status.ShouldBe(HttpStatusCode.BadRequest, path);
            tooLong.Body["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["to"]);
            (await MySummaryAsync(admin, path, "?granularity=month&from=2026-01-01&to=2027-01-31")).Status.ShouldBe(HttpStatusCode.BadRequest, path);
            (await MySummaryAsync(admin, path, "?granularity=week&from=1999-12-27&to=2000-01-02")).Status.ShouldBe(HttpStatusCode.BadRequest, path);

            // The administrator of devices does not hold Report.View (07 §2.3): deny by default.
            var refused = await MySummaryAsync(devices, path, NovemberByWeek);
            refused.Status.ShouldBe(HttpStatusCode.Forbidden, path);
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>Writes rows of the daily fact in <paramref name="tenant"/>, as its consumer does there.</summary>
    private protected static async Task FactsOfTenantAsync(ApiServer api, TenantId tenant, IEnumerable<DailyEmployeeFact> facts)
    {
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        context.DailyEmployeeFacts.AddRange(facts);
        await context.SaveChangesAsync(Token);
    }

    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? CacheControl)> MySummaryAsync(HttpClient client, string path, string query)
    {
        using var response = await client.GetAsync(path + query, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.CacheControl?.ToString());
    }

    private protected static (string Start, string End, int Days)[] SummaryPeriods(JsonObject summary) =>
    [
        .. summary["periods"]!.AsArray().Select(static period =>
            (period!["start"]!.GetValue<string>(), period["end"]!.GetValue<string>(), period["figures"]!["days"]!.GetValue<int>())),
    ];
}
