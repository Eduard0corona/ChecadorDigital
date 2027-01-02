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
/// The quality of the register on screen (07 <c>GET /reports/record-quality</c>, 04 REP-019; RF-REP-010, RF-REP-011; BLK-F1-032 part 32d-2) over SQL
/// Server: its metrics over the rows of <c>rep.DailyEmployeeFact</c> of the scope, MET-045 at the cut, and the work sites under 95 % of agreements
/// accepted with the workers that lack one, by name, within the scope of human resources, of the auditor and of the tenant, and never for the roles out
/// of its audience of 04 §4 (a manager, payroll, the worker). Synthetic names (11 §3.4).
/// </summary>
public abstract partial class StructureEndpointsTests
{
    /// <summary>The cut of MET-045 of <see cref="Range"/>: its last date, already past on <see cref="ScopeToday"/>.</summary>
    private protected static readonly LocalDate QualityCut = new(2026, 11, 6);
}

public sealed partial class StructureEndpointsRecordQualityTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_REP_010_CA1_a_work_site_with_12_percent_without_an_accepted_agreement_is_highlighted_under_the_threshold_with_its_list()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centroA) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (beta, centroB) = await StructureAsync(admin, "BET990101AB2", "CDMX-02");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centroA, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centroA, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("E-003", alfa, centroA, kioskOnly: true), "Carla", "Mena"));

        // Site A: 25 people at the cut, 22 with the agreement accepted (12 % without it); Carla accepted it until a new version came on Friday. Site B: 19
        // of 20 (95 %, not under the threshold).
        await TodayFactsAsync(
            api,
            [
                Standing(Day(ana, alfa, centroA, QualityCut), "WithoutAgreement"),
                Standing(Day(bruno, alfa, centroA, QualityCut), "Declined"),
                Day(carla, alfa, centroA, QualityCut.PlusDays(-1)),
                Standing(Day(carla, alfa, centroA, QualityCut), "PendingReacceptance"),
                .. Enumerable.Range(0, 22).Select(_ => Day(Guid.CreateVersion7().ToString(), alfa, centroA, QualityCut)),
                .. Enumerable.Range(0, 19).Select(_ => Day(Guid.CreateVersion7().ToString(), beta, centroB, QualityCut)),
                Standing(Day(Guid.CreateVersion7().ToString(), beta, centroB, QualityCut), "PendingReacceptance"),
            ]);

        var report = await ReportAsync(admin, "record-quality", Range);
        report.Status.ShouldBe(HttpStatusCode.OK);
        report.CacheControl.ShouldBe("no-store");
        (report.Body["reportCode"]!.GetValue<string>(), report.Body["alias"]!.GetValue<string>()).ShouldBe(("REP-019", "record-quality"));
        report.Body["notices"]!.AsArray().Select(static notice => notice!.GetValue<string>()).ShouldBe(["AuthorizedAbsencesNotRecorded", "EnforceabilityNotEvaluated"]);
        (Figure(report.Body, "workers"), Figure(report.Body, "workerDays")).ShouldBe((45, 46));
        report.Body["totals"]!["attendance"].ShouldBeNull("REP-019 is not REP-005");
        var quality = report.Body["totals"]!["recordQuality"]!;
        quality["agreementCut"]!.GetValue<string>().ShouldBe("2026-11-06");
        Parts(quality["agreementRate"]).ShouldBe((41L, 45L));
        (Count(quality["pendingReacceptance"]), Count(quality["withoutAgreement"])).ShouldBe((2, 2), "a pending reacceptance is not \"sin convenio\" (RN-168)");

        // CA1: site A alone, under 95 %, with the three workers without an accepted agreement by urgency and by name.
        var highlight = report.Body["highlights"]!.AsArray().ShouldHaveSingleItem()!;
        (highlight["workSiteId"]!.GetValue<string>(), highlight["workSiteName"]!.GetValue<string>()).ShouldBe((centroA, "Centro CDMX-01"));
        highlight["reasons"]!.AsArray().Select(static reason => reason!.GetValue<string>()).ShouldBe(["AgreementBelowThreshold"]);
        Parts(highlight["agreementRate"]).ShouldBe((22L, 25L), "CA1: 12 % without it");
        highlight["withoutAcceptedAgreement"]!.GetValue<int>().ShouldBe(3);
        Listed(highlight).ShouldBe([("Ana Zamora", "WithoutAgreement"), ("Bruno Arias", "Declined"), ("Carla Mena", "PendingReacceptance")]);
        highlight["workers"]!.AsArray().Select(static worker => worker!["employeeId"]!.GetValue<string>()).ShouldBe([ana, bruno, carla]);

        // By work site each row carries its own MET-045 at the same cut; the highlights stay those of the totals.
        var bySite = await ReportAsync(admin, "REP-019", Range + "&groupBy=workSite");
        bySite.Body["rows"]!.AsArray()
            .Select(static row => (row!["groupName"]!.GetValue<string>(), Parts(row["figures"]!["recordQuality"]!["agreementRate"])))
            .ShouldBe([("Centro CDMX-01", (22L, 25L)), ("Centro CDMX-02", (19L, 20L))], ignoreOrder: true);
        bySite.Body["highlights"]!.AsArray().ShouldHaveSingleItem()!["workSiteId"]!.GetValue<string>().ShouldBe(centroA);

        // The other reports carry no highlights.
        (await ReportAsync(admin, "attendance", Range)).Body["highlights"].ShouldBeNull();
    }

    [Fact]
    public async Task RF_REP_011_human_resources_and_the_auditor_see_the_highlights_of_their_scope_and_a_manager_payroll_or_the_worker_never()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await StartAtAsync(identity, ScopeToday);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centroA) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (beta, centroB) = await StructureAsync(admin, "BET990101AB2", "CDMX-02");
        var ana = await WorkerIdAsync(admin, Named(Worker("E-001", alfa, centroA, kioskOnly: true), "Ana", "Zamora"));
        var bruno = await WorkerIdAsync(admin, Named(Worker("E-002", alfa, centroA, kioskOnly: true), "Bruno", "Arias"));
        var carla = await WorkerIdAsync(admin, Named(Worker("E-003", alfa, centroA, kioskOnly: true), "Carla", "Mena"));
        var elena = await WorkerIdAsync(admin, Named(Worker("E-004", alfa, centroA, kioskOnly: true), "Elena", "Paz"));
        var dario = await WorkerIdAsync(admin, Named(Worker("B-001", beta, centroB, kioskOnly: true), "Darío", "Luna"));
        foreach (var report in (string[])[bruno, carla])
        {
            (await SendAsync(admin, HttpMethod.Post, ManagerOf(report), Manager(ana, "2026-11-01"))).Status.ShouldBe(HttpStatusCode.Created);
        }

        // Ana manages Bruno (declined) and Carla (accepted); Elena (without one) has no manager; Darío (pending) is of employer B.
        await TodayFactsAsync(
            api,
            [
                Managed(Standing(Day(bruno, alfa, centroA, QualityCut), "Declined"), ana),
                Managed(Day(carla, alfa, centroA, QualityCut), ana),
                Standing(Day(elena, alfa, centroA, QualityCut), "WithoutAgreement"),
                Standing(Day(dario, beta, centroB, QualityCut), "PendingReacceptance"),
            ]);

        // 04 REP-019 is of "RH · Dir (agregado) · Aud": payroll of the whole tenant and the worker hold Report.View, and still do not know it exists.
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        using var elenaClient = await LinkedPersonAsync(identity, api, elena, Roles.Employee);
        foreach (var (client, who) in new[] { (payroll, "payroll"), (elenaClient, "the worker") })
        {
            foreach (var code in (string[])["record-quality", "REP-019"])
            {
                var refused = await ReportAsync(client, code, Range);
                refused.Status.ShouldBe(HttpStatusCode.NotFound, $"{who}, {code}");
                refused.Body["code"]!.GetValue<string>().ShouldBe("NotFound");
                refused.Body.ToJsonString().ShouldNotContain("Arias", Case.Sensitive, who);
            }

            (await ReportAsync(client, "attendance", Range)).Status.ShouldBe(HttpStatusCode.OK, $"{who} still reads REP-005");
        }

        // Ana is the manager of her team and HR of employer B: REP-019 is read with the reach of HR only, never with the one of her team.
        var anaUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(anaUser, TenantA);
        await LinkEmployeeAsync(identity.Database, anaUser, ana);
        await ApiServer.GrantAsync(identity.Database, TenantA, anaUser, Roles.HrGeneralist.Code, "Employer", Guid.Parse(beta));
        using var anaClient = await ClientAsync(identity, api, anaUser);
        var ofBeta = await ReportAsync(anaClient, "record-quality", Range);
        ofBeta.Status.ShouldBe(HttpStatusCode.OK);
        Figure(ofBeta.Body, "workers").ShouldBe(1, "Darío only: Bruno and Carla are of her team, not of the audience");
        Listed(ofBeta.Body["highlights"]!.AsArray().ShouldHaveSingleItem()!).ShouldBe([("Darío Luna", "PendingReacceptance")]);
        Figure((await ReportAsync(anaClient, "attendance", Range)).Body, "workers").ShouldBe(3, "REP-005 keeps her team and employer B");

        using var hrOfAlfa = await PersonAsync(identity, api, Roles.HrGeneralist, "Employer", Guid.Parse(alfa));
        var hr = await ReportAsync(hrOfAlfa, "record-quality", Range);
        Figure(hr.Body, "workers").ShouldBe(3);
        var ofAlfa = hr.Body["highlights"]!.AsArray().ShouldHaveSingleItem()!;
        Parts(ofAlfa["agreementRate"]).ShouldBe((1L, 3L));
        Listed(ofAlfa).ShouldBe([("Elena Paz", "WithoutAgreement"), ("Bruno Arias", "Declined")], "never Darío");

        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        foreach (var tenant in new[] { await ReportAsync(admin, "record-quality", Range), await ReportAsync(auditor, "REP-019", Range) })
        {
            Figure(tenant.Body, "workers").ShouldBe(4);
            tenant.Body["highlights"]!.AsArray().Select(static site => (site!["workSiteName"]!.GetValue<string>(), Parts(site["agreementRate"])))
                .ShouldBe([("Centro CDMX-02", (0L, 1L)), ("Centro CDMX-01", (1L, 3L))], "the worst first");
            Parts(tenant.Body["totals"]!["recordQuality"]!["agreementRate"]).ShouldBe((1L, 4L), "only Carla accepted: the totals add up the two sites");
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The row with the standing before the agreement at the end of its date (RN-168), as the consumer of the daily fact writes it.</summary>
    private protected static DailyEmployeeFact Standing(DailyEmployeeFact fact, string agreementStatus)
    {
        fact.AgreementStatus = agreementStatus;
        fact.NoAgreement = agreementStatus is "WithoutAgreement" or "Declined";
        return fact;
    }

    /// <summary>The row with the direct manager of its date (part 32b-1).</summary>
    private protected static DailyEmployeeFact Managed(DailyEmployeeFact fact, string manager)
    {
        fact.ManagerEmployeeId = EmployeeId.From(Guid.Parse(manager));
        return fact;
    }

    private protected static (long Numerator, long Denominator) Parts(JsonNode? metric) => (metric!["numerator"]!.GetValue<long>(), metric["denominator"]!.GetValue<long>());

    private protected static decimal Count(JsonNode? metric) => metric!["value"]!.GetValue<decimal>();

    private protected static List<(string Name, string Status)> Listed(JsonNode highlight) =>
    [
        .. highlight["workers"]!.AsArray().Select(static worker => (worker!["displayName"]!.GetValue<string>(), worker["agreementStatus"]!.GetValue<string>())),
    ];
}
