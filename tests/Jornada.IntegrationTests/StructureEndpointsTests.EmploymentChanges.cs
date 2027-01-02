using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The termination, the rehire and the transfer of a worker through the API (BLK-F1-002 part 2d-2; RF-ADM-015, O-1): the labour relation ends on its last
/// day and the adscription the next day, a rehire is a new relation of the same person, and a transfer to another employer splits the days between them.
/// </summary>
public sealed partial class StructureEndpointsEmploymentChangesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_015_a_termination_closes_the_relation_on_its_last_day_and_the_adscription_the_next_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (_, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", alfa, centro, kioskOnly: true));
        var id = (string)worker["id"]!;
        var (_, staying, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-002", alfa, centro, kioskOnly: true));
        var terminate = $"{Employees}/{id}/terminate";

        // The shape: a date and a reason of the catalog; and never before the hire date (5-jan-2026).
        var (invalid, problem, _) = await SendAsync(hr, HttpMethod.Post, terminate, new JsonObject { ["terminationDate"] = "15/11/2026", ["reasonCode"] = "Fired" });
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["terminationDate", "reasonCode"], ignoreOrder: true);
        (await SendAsync(hr, HttpMethod.Post, terminate, Termination("2026-01-04"))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");

        var (ended, change, _) = await SendAsync(hr, HttpMethod.Post, terminate, Termination("2026-11-15"));
        ended.ShouldBe(HttpStatusCode.OK, change.ToJsonString());
        ((string?)change["employment"]!["terminationDate"]).ShouldBe("2026-11-15");
        ((string?)change["employment"]!["terminationReasonCode"]).ShouldBe("Resignation");
        ((string?)change["assignment"]!["validTo"]).ShouldBe("2026-11-16", "the adscription is half-open: it covers the last day worked and ends the next");

        // CA1 in the record of the worker: from the 16th they no longer have a relation in force. The punch that the 16th refuses reads it with the
        // context of the punch (IOrganizationQueries.GetPunchContext, part 2e).
        var (_, record, _) = await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}");
        ((string?)record["status"]).ShouldBe("Terminated");
        ((string?)record["employment"]!["terminationDate"]).ShouldBe("2026-11-15");
        ((string?)record["assignment"]!["workSiteId"]).ShouldBe(centro, "the record of whom left shows their last adscription");
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?status=Terminated")).Body).ShouldBe([id]);
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?status=Active")).Body).ShouldBe([(string)staying["id"]!]);
        Ids((await SendAsync(hr, HttpMethod.Get, Employees)).Body).Count.ShouldBe(2, "without status, every worker");
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?workSiteId={centro}")).Body).ShouldBe([(string)staying["id"]!], "nobody adscribed today");
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}?status=Inactive")).Status.ShouldBe(HttpStatusCode.BadRequest);

        // Whom left is not terminated again, nor moved: a return is a rehire.
        var (twice, conflict, _) = await SendAsync(hr, HttpMethod.Post, terminate, Termination("2026-11-20"));
        twice.ShouldBe(HttpStatusCode.Conflict);
        ((string?)conflict["code"]).ShouldBe("InvalidStateTransition");
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{id}/assignments", Assignment("2026-11-20", centro))).Body["code"]!.GetValue<string>()
            .ShouldBe("EffectiveDateConflict");
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{id}/transfer", Transfer("2026-12-01", alfa, centro))).Body["code"]!.GetValue<string>()
            .ShouldBe("InvalidStateTransition");
        (await EmploymentsAsync(identity.Database, id)).ShouldBe([(alfa, "2026-01-05", "2026-01-05", "2026-11-15", "Resignation")]);

        // A termination on a future day keeps the worker active until then; and a change of adscription programmed after the last day is never erased.
        var leaving = (string)staying["id"]!;
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{leaving}/assignments", Assignment("2099-02-01", centro, position: "Gerente"))).Status
            .ShouldBe(HttpStatusCode.Created);
        var (early, programmed, _) = await SendAsync(hr, HttpMethod.Post, $"{Employees}/{leaving}/terminate", Termination("2099-01-31"));
        early.ShouldBe(HttpStatusCode.Conflict);
        ((string?)programmed["code"]).ShouldBe("EffectiveDateConflict");
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{leaving}/terminate", Termination("2099-02-28", "EndOfTerm"))).Status.ShouldBe(HttpStatusCode.OK);
        ((string?)(await SendAsync(hr, HttpMethod.Get, $"{Employees}/{leaving}")).Body["status"]).ShouldBe("Active");

        // Until that day the number is theirs (RF-ADM-006 CA2; the kiosk identifies by it): nobody else starts with it while their relation lasts.
        (await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-002", alfa, centro, kioskOnly: true))).Body["code"]!.GetValue<string>()
            .ShouldBe("DuplicateEmployeeNumber");
        (await SendAsync(hr, HttpMethod.Post, Employees, HiredOn(Worker("E-002", alfa, centro, kioskOnly: true), "2099-03-01"))).Status
            .ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{Guid.CreateVersion7()}/terminate", Termination("2026-11-15"))).Status.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RF_ADM_015_a_rehire_is_a_new_relation_of_the_same_person_after_their_last_day()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (_, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", alfa, centro, kioskOnly: true));
        var id = (string)worker["id"]!;
        var rehire = $"{Employees}/{id}/rehire";

        var (working, active, _) = await SendAsync(hr, HttpMethod.Post, rehire, Rehire(alfa, centro, "E-001", "2026-12-01"));
        working.ShouldBe(HttpStatusCode.Conflict, "whom still works is not rehired");
        ((string?)active["code"]).ShouldBe("InvalidStateTransition");

        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{id}/terminate", Termination("2026-06-30", "Dismissal"))).Status.ShouldBe(HttpStatusCode.OK);
        foreach (var day in new[] { "2026-06-30", "2026-06-01" })
        {
            var (early, conflict, _) = await SendAsync(hr, HttpMethod.Post, rehire, Rehire(alfa, centro, "E-001", day));
            early.ShouldBe(HttpStatusCode.Conflict, day);
            ((string?)conflict["code"]).ShouldBe("EffectiveDateConflict", day);
        }

        // Its number is free after the last day, so another worker hired on 1-jul took it: the rehire needs another one.
        (await SendAsync(hr, HttpMethod.Post, Employees, HiredOn(Worker("E-001", alfa, centro, kioskOnly: true), "2026-07-01"))).Status
            .ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, rehire, Rehire(alfa, centro, "E-001", "2026-09-01"))).Body["code"]!.GetValue<string>()
            .ShouldBe("DuplicateEmployeeNumber");

        // RN-100: human resources recognize the first seniority.
        var (back, change, _) = await SendAsync(hr, HttpMethod.Post, rehire, Rehire(alfa, centro, "E-101", "2026-09-01", seniorityDate: "2026-01-05"));
        back.ShouldBe(HttpStatusCode.OK, change.ToJsonString());
        ((string?)change["employment"]!["hireDate"]).ShouldBe("2026-09-01");
        ((string?)change["employment"]!["seniorityDate"]).ShouldBe("2026-01-05");
        ((string?)change["employment"]!["terminationDate"]).ShouldBeNull();
        ((string?)change["assignment"]!["validFrom"]).ShouldBe("2026-09-01");
        (await EmploymentsAsync(identity.Database, id)).ShouldBe(
        [
            (alfa, "2026-01-05", "2026-01-05", "2026-06-30", "Dismissal"),
            (alfa, "2026-09-01", "2026-01-05", null, null),
        ]);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}/assignments")).Body["items"]!.AsArray()
            .Select(static item => ((string?)item!["validFrom"], (string?)item["validTo"]))
            .ShouldBe([("2026-01-05", "2026-07-01"), ("2026-09-01", null)], "the gap between the relations has no adscription");
        var (_, record, _) = await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}");
        ((string?)record["status"]).ShouldBe("Active");
        ((string?)record["employment"]!["employeeNumber"]).ShouldBe("E-101");

        // A seniority after the new hire date, an unknown employer or a work site of nobody: refused before anything is written.
        (await SendAsync(hr, HttpMethod.Post, rehire, Rehire(alfa, centro, "E-102", "2027-01-01", seniorityDate: "2027-02-01"))).Status
            .ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(hr, HttpMethod.Post, rehire, Rehire(Guid.CreateVersion7().ToString(), centro, "E-102", "2027-01-01"))).Status
            .ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Post, rehire, Rehire(alfa, Guid.CreateVersion7().ToString(), "E-102", "2027-01-01"))).Status
            .ShouldBe(HttpStatusCode.NotFound);
        (await EmploymentsAsync(identity.Database, id)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task RF_ADM_015_a_transfer_to_another_employer_leaves_the_days_before_under_the_first_one()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var beta = await EmployerAsync(admin, "XYZ010101AAA");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", alfa, beta);
        var (norte, _) = await WorkSiteAsync(admin, "MTY-01", alfa);
        var (sur, _) = await WorkSiteAsync(admin, "GDL-01", beta);
        var (_, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", alfa, centro, kioskOnly: true));
        var id = (string)worker["id"]!;
        var transfer = $"{Employees}/{id}/transfer";

        // To another employer, human resources say whether the seniority stays; the number is taken in the new employer by another worker.
        var (undecided, problem, _) = await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2026-12-01", beta, centro));
        undecided.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["keepSeniority"]);
        (await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", beta, centro, kioskOnly: true))).Status.ShouldBe(HttpStatusCode.Created);
        (await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2026-12-01", beta, centro, keepSeniority: true))).Body["code"]!.GetValue<string>()
            .ShouldBe("DuplicateEmployeeNumber");
        (await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2026-12-01", beta, norte, "B-001", keepSeniority: true))).Body["code"]!.GetValue<string>()
            .ShouldBe("EmployerNotAtWorkSite");
        (await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2026-01-05", beta, centro, "B-001", keepSeniority: true))).Body["code"]!.GetValue<string>()
            .ShouldBe("EffectiveDateConflict", "the first day of the relation: there would be no day under the first employer");

        var (moved, change, _) = await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2026-12-01", beta, centro, "B-001", keepSeniority: true));
        moved.ShouldBe(HttpStatusCode.OK, change.ToJsonString());
        ((string?)change["employment"]!["employerId"]).ShouldBe(beta);
        ((string?)change["employment"]!["seniorityDate"]).ShouldBe("2026-01-05");
        ((string?)change["employment"]!["payPeriodFrequency"]).ShouldBe("Weekly", "as in the first employer when not given");
        (await EmploymentsAsync(identity.Database, id)).ShouldBe(
        [
            (alfa, "2026-01-05", "2026-01-05", "2026-11-30", "EmployerTransfer"),
            (beta, "2026-12-01", "2026-01-05", null, null),
        ]);

        // The employer of each day is the one of the relation in force that day: November under Alfa and December under Beta (the base of CA2, whose
        // proof is the export of BLK-F1-029).
        (await EmployerOnAsync(identity.Database, id, "2026-11-30")).ShouldBe(alfa);
        (await EmployerOnAsync(identity.Database, id, "2026-12-01")).ShouldBe(beta);

        // The number stays taken in Alfa while that relation lasts (RF-ADM-006 CA2): up to 30-nov, its last day included.
        (await SendAsync(hr, HttpMethod.Post, Employees, HiredOn(Worker("E-001", alfa, centro, kioskOnly: true), "2026-11-30"))).Body["code"]!
            .GetValue<string>().ShouldBe("DuplicateEmployeeNumber");
        var (successor, successorWorker, _) = await SendAsync(hr, HttpMethod.Post, Employees, HiredOn(Worker("E-001", alfa, centro, kioskOnly: true), "2026-12-01"));
        successor.ShouldBe(HttpStatusCode.Created, successorWorker.ToJsonString());
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}/assignments")).Body["items"]!.AsArray()
            .Select(static item => ((string?)item!["validFrom"], (string?)item["validTo"]))
            .ShouldBe([("2026-01-05", "2026-12-01"), ("2026-12-01", null)]);
        ((string?)(await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}")).Body["status"]).ShouldBe("Active", "a transfer is not a termination");

        // Within the same employer it is a change of adscription: the relation stays, and its members would be ignored, so they are refused.
        var (misplaced, misplacedProblem, _) = await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2027-01-01", beta, centro, keepSeniority: false));
        misplaced.ShouldBe(HttpStatusCode.BadRequest);
        misplacedProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["keepSeniority"]);
        var (_, beforeSite, _) = await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}");
        (await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2026-12-01", beta, centro))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");
        var (site, siteChange, _) = await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2027-01-01", beta, centro));
        site.ShouldBe(HttpStatusCode.OK, siteChange.ToJsonString());
        ((string?)siteChange["employment"]!["id"]).ShouldBe((string?)beforeSite["employment"]!["id"]);
        ((string?)siteChange["assignment"]!["validFrom"]).ShouldBe("2027-01-01");
        (await EmploymentsAsync(identity.Database, id)).Count.ShouldBe(2);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{Guid.CreateVersion7()}/transfer", Transfer("2027-02-01", beta, centro))).Status
            .ShouldBe(HttpStatusCode.NotFound);

        // An inactive employer keeps its workers: a move within it is a change of adscription, as POST /assignments allows; nobody enters it.
        var (_, betaRead, betaEtag) = await SendAsync(admin, HttpMethod.Get, $"{Employers}/{beta}");
        (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{beta}/deactivate", ifMatch: betaEtag)).Status.ShouldBe(HttpStatusCode.OK, betaRead.ToJsonString());
        var (within, withinChange, _) = await SendAsync(hr, HttpMethod.Post, transfer, Transfer("2027-03-01", beta, sur));
        within.ShouldBe(HttpStatusCode.OK, withinChange.ToJsonString());
        ((string?)withinChange["assignment"]!["workSiteId"]).ShouldBe(sur);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{(string)successorWorker["id"]!}/transfer", Transfer("2027-03-01", beta, centro, "B-009", keepSeniority: true)))
            .Body["code"]!.GetValue<string>().ShouldBe("ReferenceInactive");
    }

    [Fact]
    public async Task RF_ADM_015_whom_worked_their_last_day_yesterday_at_their_work_site_is_terminated_there_while_that_day_lasts_elsewhere()
    {
        // 06:30 UTC of 1-dec-2026: 01:30 of the 1st in Cancún (UTC−5), 22:30 of 30-nov in Tijuana (UTC−8). Two workers whose last day is 30-nov: the one of
        // Cancún has left, the one of Tijuana is still on their last day. Today is the one of each work site, in the record and in the filter.
        var instant = Instant.FromUtc(2026, 12, 1, 6, 30);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(instant))));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var cancun = (string)(await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("CUN-01", "23", [alfa]))).Body["id"]!;
        var tijuana = (string)(await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft("TIJ-01", "02", [alfa]))).Body["id"]!;
        List<string> ids = [];
        foreach (var (number, site) in new[] { ("E-001", cancun), ("E-002", tijuana) })
        {
            var (created, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker(number, alfa, site, kioskOnly: true));
            created.ShouldBe(HttpStatusCode.Created, worker.ToJsonString());
            ids.Add((string)worker["id"]!);
            (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{ids[^1]}/terminate", Termination("2026-11-30"))).Status.ShouldBe(HttpStatusCode.OK);
        }

        ((string?)(await SendAsync(hr, HttpMethod.Get, $"{Employees}/{ids[0]}")).Body["status"]).ShouldBe("Terminated");
        ((string?)(await SendAsync(hr, HttpMethod.Get, $"{Employees}/{ids[1]}")).Body["status"]).ShouldBe("Active");
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?status=Terminated")).Body).ShouldBe([ids[0]]);
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?status=Active")).Body).ShouldBe([ids[1]]);
        (await SendAsync(hr, HttpMethod.Get, Employees)).Body["items"]!.AsArray()
            .Select(static item => ((string)item!["id"]!, (string?)item["status"]))
            .ShouldBe([(ids[0], "Terminated"), (ids[1], "Active")], ignoreOrder: true);
    }

    [Fact]
    public async Task RF_ADM_015_the_database_holds_that_a_closed_relation_says_why_and_an_open_one_does_not()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (_, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", alfa, centro, kioskOnly: true));
        var id = (string)worker["id"]!;

        // CK_Employment_TerminationReason, past the API: a last day without a reason, a reason outside the catalog, and a reason without a last day.
        foreach (var set in new[]
        {
            "TerminationDate = '2026-06-30', TerminationReasonCode = NULL",
            "TerminationDate = '2026-06-30', TerminationReasonCode = 'Fired'",
            "TerminationDate = NULL, TerminationReasonCode = 'Resignation'",
        })
        {
            var violation = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(identity.Database, $"UPDATE org.Employment SET {set} WHERE EmployeeId = '{id}';"));
            violation.Number.ShouldBe(547, set);
            violation.Message.ShouldContain("CK_Employment_TerminationReason", customMessage: set);
        }

        await ExecuteAsync(identity.Database, $"UPDATE org.Employment SET TerminationDate = '2026-06-30', TerminationReasonCode = 'EmployerTransfer' WHERE EmployeeId = '{id}';");
        (await EmploymentsAsync(identity.Database, id)).Single().Reason.ShouldBe("EmployerTransfer");
    }

    [Fact]
    public async Task RF_ADM_015_two_changes_of_the_same_worker_at_once_run_one_after_the_other()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var beta = await EmployerAsync(admin, "XYZ010101AAA");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", alfa, beta);

        // Two terminations: the lock of the worker (06 §1.4) runs them one after the other, and the second one sees the first.
        var (_, first, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", alfa, centro, kioskOnly: true));
        var once = (string)first["id"]!;
        var terminations = await Task.WhenAll(
            SendAsync(hr, HttpMethod.Post, $"{Employees}/{once}/terminate", Termination("2026-11-15")),
            SendAsync(hr, HttpMethod.Post, $"{Employees}/{once}/terminate", Termination("2026-11-20", "Dismissal")));
        terminations.Select(static result => result.Status).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        terminations.Single(static result => result.Status == HttpStatusCode.Conflict).Body["code"]!.GetValue<string>().ShouldBe("InvalidStateTransition");
        (await EmploymentsAsync(identity.Database, once)).Single().Last.ShouldNotBeNull();

        // A termination and a transfer to another employer: whichever goes second refuses, so the reason of the close is never overwritten and nobody
        // terminated stays active under another employer.
        var (_, second, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-002", alfa, centro, kioskOnly: true));
        var raced = (string)second["id"]!;
        var changes = await Task.WhenAll(
            SendAsync(hr, HttpMethod.Post, $"{Employees}/{raced}/terminate", Termination("2026-11-15")),
            SendAsync(hr, HttpMethod.Post, $"{Employees}/{raced}/transfer", Transfer("2026-12-01", beta, centro, "B-002", keepSeniority: true)));
        changes.Select(static result => result.Status).Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        var relations = await EmploymentsAsync(identity.Database, raced);
        if (changes[0].Status == HttpStatusCode.OK)
        {
            relations.ShouldBe([(alfa, "2026-01-05", "2026-01-05", "2026-11-15", "Resignation")]);
        }
        else
        {
            relations.ShouldBe([(alfa, "2026-01-05", "2026-01-05", "2026-11-30", "EmployerTransfer"), (beta, "2026-12-01", "2026-01-05", null, null)]);
        }
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>The worker with another hire date (the rest of <see cref="Worker"/> as it is).</summary>
    private protected static JsonObject HiredOn(JsonObject worker, string hireDate)
    {
        worker["employment"]!["hireDate"] = hireDate;
        return worker;
    }

    private protected static JsonObject Termination(string lastDay, string reason = "Resignation") => new() { ["terminationDate"] = lastDay, ["reasonCode"] = reason };

    private protected static JsonObject Rehire(string employerId, string workSiteId, string number, string hireDate, string? seniorityDate = null) => new()
    {
        ["employment"] = new JsonObject
        {
            ["employerId"] = employerId,
            ["employeeNumber"] = number,
            ["hireDate"] = hireDate,
            ["seniorityDate"] = seniorityDate,
            ["payPeriodFrequency"] = "Weekly",
        },
        ["assignment"] = new JsonObject { ["workSiteId"] = workSiteId },
    };

    private protected static JsonObject Transfer(string effectiveDate, string employerId, string workSiteId, string? number = null, bool? keepSeniority = null) => new()
    {
        ["effectiveDate"] = effectiveDate,
        ["employerId"] = employerId,
        ["employeeNumber"] = number,
        ["keepSeniority"] = keepSeniority,
        ["assignment"] = new JsonObject { ["workSiteId"] = workSiteId },
    };

    /// <summary>The labour relations of a worker by hire date, as the database holds them: employer, hire, seniority, last day and reason.</summary>
    private protected static async Task<List<(string Employer, string Hire, string Seniority, string? Last, string? Reason)>> EmploymentsAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT EmployerId, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode FROM org.Employment WHERE EmployeeId = @id ORDER BY HireDate;";
        command.Parameters.AddWithValue("@id", Guid.Parse(employeeId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(string, string, string, string?, string?)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((
                reader.GetGuid(0).ToString(),
                Day(reader.GetDateTime(1)),
                Day(reader.GetDateTime(2)),
                reader.IsDBNull(3) ? null : Day(reader.GetDateTime(3)),
                reader.IsDBNull(4) ? null : reader.GetString(4)));
        }

        return rows;

        static string Day(DateTime value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The employer of the relation in force on a day: the one whose hire date is on or before it and whose last day is on or after it.</summary>
    private protected static async Task<string?> EmployerOnAsync(TestDatabase database, string employeeId, string day)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @id AND HireDate <= @day AND (TerminationDate IS NULL OR TerminationDate >= @day);";
        command.Parameters.AddWithValue("@id", Guid.Parse(employeeId));
        command.Parameters.AddWithValue("@day", DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture));
        return (await command.ExecuteScalarAsync(Token)) is Guid employer ? employer.ToString() : null;
    }
}
