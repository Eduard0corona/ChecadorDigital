using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The workers through the API (BLK-F1-002 part 2d; RF-ADM-006, RF-ADM-005, SEC-034): the personal data with CURP, RFC and NSS encrypted, the labour
/// relation with its number unique in the employer, and the adscription with its validity.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Employees = "/api/v1/employees";

    // A CURP of RENAPO (its sample, with its check digit), an RFC of a natural person and an NSS.
    private protected const string Curp = "HEGG560427MVZRRL04";
    private protected const string PersonRfc = "HEGG560427AB1";
    private protected const string Nss = "12345678901";
}

public sealed partial class StructureEndpointsEmployeesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_006_CA1_a_worker_without_email_nor_phone_is_registered_for_the_kiosk_only_and_warned()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");

        // Without email nor phone the request must say the worker uses the kiosk only: the warning, made explicit.
        var (warned, warning, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", employer, site));
        warned.ShouldBe(HttpStatusCode.BadRequest, warning.ToJsonString());
        Fields(warning).ShouldBe(["person.usesKioskOnly"]);
        ((string)warning["errors"]!["person.usesKioskOnly"]![0]!).ShouldContain("kiosco");

        var (created, kiosk, etag) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", employer, site, kioskOnly: true));
        created.ShouldBe(HttpStatusCode.Created, kiosk.ToJsonString());
        ((bool?)kiosk["usesKioskOnly"]).ShouldBe(true);
        ((string?)kiosk["email"]).ShouldBeNull();
        ((string?)kiosk["displayName"]).ShouldBe("Gloria Hernández", "the given names and the family name when the draft has no short name");
        ((string?)kiosk["employment"]!["employeeNumber"]).ShouldBe("E-001");
        ((string?)kiosk["employment"]!["seniorityDate"]).ShouldBe("2026-01-05", "the hire date when absent");
        ((string?)kiosk["assignment"]!["workSiteId"]).ShouldBe(site);
        ((string?)kiosk["assignment"]!["validFrom"]).ShouldBe("2026-01-05", "the first adscription starts on the hire date");
        ((string?)kiosk["etag"]).ShouldBe(etag);

        // A registration of POST /employees carries no provenance of an import in any of its three rows (06 ENT-ImportJob, Procedencia de los efectos):
        // the reconciliation would otherwise count it as an effect of a job (MINOR 5070479243 of #566).
        foreach (var table in new[] { "Employee", "Employment", "EmployeeAssignment" })
        {
            (await ProvenanceAsync(identity.Database, (string)kiosk["id"]!, table)).ShouldBe(1, table);
        }

        // Only the kiosk is for whom has neither; with a phone the worker can activate the app.
        var (refused, contradiction, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-002", employer, site, email: "gloria@example.com", kioskOnly: true));
        refused.ShouldBe(HttpStatusCode.BadRequest);
        Fields(contradiction).ShouldBe(["person.usesKioskOnly"]);
        var (withPhone, reachable, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-002", employer, site, phone: "+525512345678"));
        withPhone.ShouldBe(HttpStatusCode.Created, reachable.ToJsonString());
        ((bool?)reachable["usesKioskOnly"]).ShouldBe(false);

        // RN-051, D36: never a date of birth, only the days of 16 and 18 of whom has not turned them yet.
        var minor = Worker("E-003", employer, site, kioskOnly: true);
        minor["person"]!["age16Date"] = "2040-05-01";
        minor["person"]!["majorityDate"] = "2042-05-01";
        var (young, minorView, _) = await SendAsync(hr, HttpMethod.Post, Employees, minor);
        young.ShouldBe(HttpStatusCode.Created, minorView.ToJsonString());
        ((string?)minorView["majorityDate"]).ShouldBe("2042-05-01");
        foreach (var (field, sixteen, eighteen) in new[] { ("person.age16Date", "2020-05-01", "2042-05-01"), ("person.majorityDate", (string?)null, "2020-05-01") })
        {
            var adult = Worker("E-004", employer, site, kioskOnly: true);
            adult["person"]!["age16Date"] = sixteen;
            adult["person"]!["majorityDate"] = eighteen;
            var (refusedAdult, adultProblem, _) = await SendAsync(hr, HttpMethod.Post, Employees, adult);
            refusedAdult.ShouldBe(HttpStatusCode.BadRequest, field);
            Fields(adultProblem).ShouldBe([field]);
        }

        // The database holds the rule too: a worker for the kiosk only with neither email nor phone stays so.
        var violation = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(
            identity.Database, $"UPDATE org.Employee SET UsesKioskOnly = 0 WHERE Id = '{(string)kiosk["id"]!}';"));
        violation.Number.ShouldBe(547);
        violation.Message.ShouldContain("CK_Employee_Channel");

        // Every error of the shape at once, by field, never with the value (personal data).
        var wrong = Worker("e 1", employer, site, phone: "5512345678");
        wrong["person"]!["curp"] = "HEGG560427MVZRRL05";
        wrong["person"]!["rfc"] = "CPR990101AB1";
        wrong["person"]!["nss"] = "1234567890";
        wrong["person"]!["age16Date"] = "2027-02-30";
        wrong["employment"]!["seniorityDate"] = "2026-02-01";
        wrong["employment"]!["payPeriodFrequency"] = "Daily";
        wrong["assignment"]!["position"] = " Cajero";
        var (invalid, errors, _) = await SendAsync(hr, HttpMethod.Post, Employees, wrong);
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        Fields(errors).ShouldBe(
            [
                "person.phone", "person.curp", "person.rfc", "person.nss", "person.age16Date", "person.majorityDate", "employment.employeeNumber",
                "employment.seniorityDate", "employment.payPeriodFrequency", "assignment.position",
            ],
            ignoreOrder: true);
        errors.ToJsonString().ShouldNotContain("HEGG560427MVZRRL05");

        static List<string> Fields(JsonObject problem) => [.. problem["errors"]!.AsObject().Select(static error => error.Key)];
    }

    [Fact]
    public async Task RF_ADM_006_CA2_an_employee_number_repeated_in_the_same_employer_is_refused()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var beta = await EmployerAsync(admin, "XYZ010101AAA");
        var (site, _) = await WorkSiteAsync(admin, "CDMX-01", alfa, beta);

        var (first, worker, _) = await SendAsync(admin, HttpMethod.Post, Employees, Worker("E-001", alfa, site, kioskOnly: true));
        first.ShouldBe(HttpStatusCode.Created, worker.ToJsonString());
        var (repeated, conflict, _) = await SendAsync(admin, HttpMethod.Post, Employees, Worker("E-001", alfa, site, kioskOnly: true));
        repeated.ShouldBe(HttpStatusCode.Conflict);
        ((string?)conflict["code"]).ShouldBe("DuplicateEmployeeNumber");
        (await SendAsync(admin, HttpMethod.Post, Employees, Worker("E-001", beta, site, kioskOnly: true))).Status
            .ShouldBe(HttpStatusCode.Created, "the number is unique in its employer, not in the tenant");

        // Unique while the relation lasts: the number of a relation that ended on 30-jun is free for one that starts after it, never for a day it covered.
        await ExecuteAsync(
            identity.Database,
            $"UPDATE org.Employment SET TerminationDate = '2026-06-30', TerminationReasonCode = 'Resignation' WHERE EmployeeId = '{(string)worker["id"]!}';");
        (await SendAsync(admin, HttpMethod.Post, Employees, HiredOn(Worker("E-001", alfa, site, kioskOnly: true), "2026-06-30"))).Body["code"]!
            .GetValue<string>().ShouldBe("DuplicateEmployeeNumber", "hired on 30-jun, the last day of the first relation");
        (await SendAsync(admin, HttpMethod.Post, Employees, HiredOn(Worker("E-001", alfa, site, kioskOnly: true), "2026-07-01"))).Status
            .ShouldBe(HttpStatusCode.Created);

        // The same person is not registered twice in the tenant: a person who comes back is rehired (RF-ADM-015).
        var withCurp = Worker("E-010", alfa, site, kioskOnly: true);
        withCurp["person"]!["curp"] = Curp;
        (await SendAsync(admin, HttpMethod.Post, Employees, withCurp)).Status.ShouldBe(HttpStatusCode.Created);
        var again = Worker("E-011", beta, site, kioskOnly: true);
        again["person"]!["curp"] = Curp;
        var (twice, curpConflict, _) = await SendAsync(admin, HttpMethod.Post, Employees, again);
        twice.ShouldBe(HttpStatusCode.Conflict);
        ((string?)curpConflict["code"]).ShouldBe("DuplicateEmployeeCurp");
        curpConflict.ToJsonString().ShouldNotContain(Curp);
    }

    [Fact]
    public async Task SEC_034_a_dba_with_select_sees_only_the_ciphertext_of_curp_rfc_and_nss()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var draft = Worker("E-001", employer, site, email: "gloria@example.com");
        draft["person"]!["curp"] = Curp;
        draft["person"]!["rfc"] = PersonRfc;
        draft["person"]!["nss"] = Nss;
        var (created, worker, etag) = await SendAsync(hr, HttpMethod.Post, Employees, draft);
        created.ShouldBe(HttpStatusCode.Created, worker.ToJsonString());
        var id = (string)worker["id"]!;

        // Human resources read them in the clear, and a list never carries them.
        var (read, record, readEtag) = await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}");
        read.ShouldBe(HttpStatusCode.OK);
        ((string?)record["curp"]).ShouldBe(Curp);
        ((string?)record["rfc"]).ShouldBe(PersonRfc);
        ((string?)record["nss"]).ShouldBe(Nss);
        readEtag.ShouldBe(etag);
        var (_, list, _) = await SendAsync(hr, HttpMethod.Get, Employees);
        list.ToJsonString().ShouldNotContain(Curp);
        list.ToJsonString().ShouldNotContain(Nss);

        // The database holds no column with them in the clear: every value of the row, as text or as bytes, in UTF-8 and in UTF-16.
        var row = await RowAsync(identity.Database, id);
        foreach (var secret in new[] { Curp, PersonRfc, Nss })
        {
            foreach (var (column, value) in row)
            {
                Contains(value, secret).ShouldBeFalse($"{column} holds a value in the clear");
            }
        }

        Bytes(row, "CurpCipher").Length.ShouldBeGreaterThan(Curp.Length);
        Bytes(row, "CurpBlindIndex").Length.ShouldBe(32);

        // The same RFC in another worker: another ciphertext (its own row in the authenticated data, a fresh nonce), the same blind index.
        var other = Worker("E-002", employer, site, kioskOnly: true);
        other["person"]!["rfc"] = PersonRfc;
        var (_, second, _) = await SendAsync(hr, HttpMethod.Post, Employees, other);
        var otherRow = await RowAsync(identity.Database, (string)second["id"]!);
        Bytes(otherRow, "RfcCipher").SequenceEqual(Bytes(row, "RfcCipher")).ShouldBeFalse();
        Bytes(otherRow, "RfcBlindIndex").ShouldBe(Bytes(row, "RfcBlindIndex"));

        // A PUT that repeats the data writes nothing (the version stays); a new NSS encrypts only the NSS.
        var person = draft["person"]!.DeepClone().AsObject();
        var (same, unchanged, sameEtag) = await SendAsync(hr, HttpMethod.Put, $"{Employees}/{id}", person, etag);
        same.ShouldBe(HttpStatusCode.OK, unchanged.ToJsonString());
        sameEtag.ShouldBe(etag);
        Bytes(await RowAsync(identity.Database, id), "CurpCipher").ShouldBe(Bytes(row, "CurpCipher"));
        person["nss"] = "10987654321";
        var (changed, renewed, newEtag) = await SendAsync(hr, HttpMethod.Put, $"{Employees}/{id}", person, etag);
        changed.ShouldBe(HttpStatusCode.OK, renewed.ToJsonString());
        ((string?)renewed["nss"]).ShouldBe("10987654321");
        newEtag.ShouldNotBe(etag);
        var after = await RowAsync(identity.Database, id);
        Bytes(after, "CurpCipher").ShouldBe(Bytes(row, "CurpCipher"));
        Bytes(after, "NssCipher").SequenceEqual(Bytes(row, "NssCipher")).ShouldBeFalse();
        (await SendAsync(hr, HttpMethod.Put, $"{Employees}/{id}", person, etag)).Status.ShouldBe(HttpStatusCode.PreconditionFailed, "the version read is gone");

        // Removing an identifier removes its value and its index together.
        person.Remove("rfc");
        (await SendAsync(hr, HttpMethod.Put, $"{Employees}/{id}", person, newEtag)).Status.ShouldBe(HttpStatusCode.OK);
        var removed = await RowAsync(identity.Database, id);
        removed["RfcCipher"].ShouldBeNull();
        removed["RfcBlindIndex"].ShouldBeNull();
    }

    [Fact]
    public async Task RF_ADM_005_a_change_of_adscription_closes_the_one_in_force_and_never_rewrites_history()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var alfa = await EmployerAsync(admin, "CPR990101AB1");
        var beta = await EmployerAsync(admin, "XYZ010101AAA");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", alfa);
        var (norte, _) = await WorkSiteAsync(admin, "MTY-01", alfa);
        var (other, _) = await WorkSiteAsync(admin, "GDL-01", beta);
        var (ventas, ventasEtag) = await DepartmentAsync(hr, "VENTAS", "Ventas");
        var (_, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, Worker("E-001", alfa, centro, kioskOnly: true));
        var id = (string)worker["id"]!;
        var assignments = $"{Employees}/{id}/assignments";

        foreach (var day in new[] { "2026-01-05", "2026-01-04" })
        {
            var (refused, conflict, _) = await SendAsync(hr, HttpMethod.Post, assignments, Assignment(day, norte));
            refused.ShouldBe(HttpStatusCode.Conflict, day);
            ((string?)conflict["code"]).ShouldBe("EffectiveDateConflict", day);
        }

        var (moved, assignment, _) = await SendAsync(hr, HttpMethod.Post, assignments, Assignment("2026-03-01", norte, ventas, "Vendedora"));
        moved.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        ((string?)assignment["validTo"]).ShouldBeNull();
        var (_, history, _) = await SendAsync(hr, HttpMethod.Get, assignments);
        history["items"]!.AsArray().Select(static item => ((string?)item!["workSiteId"], (string?)item["validFrom"], (string?)item["validTo"]))
            .ShouldBe([(centro, "2026-01-05", "2026-03-01"), (norte, "2026-03-01", null)], "the first one ends the day the second one starts: [validFrom, validTo)");

        // Before the start of the one in force, or at a work site where the employer does not operate, or in an inactive department: nothing changes.
        (await SendAsync(hr, HttpMethod.Post, assignments, Assignment("2026-02-01", centro))).Body["code"]!.GetValue<string>().ShouldBe("EffectiveDateConflict");
        (await SendAsync(hr, HttpMethod.Post, assignments, Assignment("2026-04-01", other))).Body["code"]!.GetValue<string>().ShouldBe("EmployerNotAtWorkSite");
        (await SendAsync(hr, HttpMethod.Post, $"/api/v1/departments/{ventas}/deactivate", ifMatch: ventasEtag)).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(hr, HttpMethod.Post, assignments, Assignment("2026-04-01", norte, ventas))).Body["code"]!.GetValue<string>().ShouldBe("ReferenceInactive");
        (await SendAsync(hr, HttpMethod.Get, assignments)).Body["items"]!.AsArray().Count.ShouldBe(2);

        // The record shows the adscription of today, and the filter by work site the people adscribed there today.
        var (_, record, _) = await SendAsync(hr, HttpMethod.Get, $"{Employees}/{id}");
        ((string?)record["assignment"]!["workSiteId"]).ShouldBe(norte);
        ((string?)record["assignment"]!["position"]).ShouldBe("Vendedora");
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?workSiteId={norte}")).Body).ShouldBe([id]);
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?workSiteId={centro}")).Body).ShouldBeEmpty();
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}?workSiteId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(hr, HttpMethod.Post, $"{Employees}/{Guid.CreateVersion7()}/assignments", Assignment("2026-04-01", norte))).Status
            .ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task RF_ADM_006_workers_are_listed_by_family_name_and_found_by_the_start_of_a_name_or_by_their_whole_number()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (number, given, family) in new[] { ("E-003", "Carlos", "Zamora"), ("E-001", "Ana", "López"), ("E-002", "Beatriz", "López") })
        {
            var draft = Worker(number, employer, site, kioskOnly: true);
            draft["person"]!["givenNames"] = given;
            draft["person"]!["familyName"] = family;
            var (_, worker, _) = await SendAsync(hr, HttpMethod.Post, Employees, draft);
            ids[number] = (string)worker["id"]!;
        }

        var (_, firstPage, _) = await SendAsync(hr, HttpMethod.Get, $"{Employees}?limit=2");
        Ids(firstPage).ShouldBe([ids["E-001"], ids["E-002"]], "by family name, then given names");
        firstPage.ToJsonString().ShouldNotContain("curp");
        var (_, secondPage, _) = await SendAsync(hr, HttpMethod.Get, $"{Employees}?limit=2&cursor={Uri.EscapeDataString((string)firstPage["nextCursor"]!)}");
        Ids(secondPage).ShouldBe([ids["E-003"]]);
        ((string?)secondPage["nextCursor"]).ShouldBeNull();

        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?search=L%C3%B3p")).Body).ShouldBe([ids["E-001"], ids["E-002"]]);
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?search=Carl")).Body).ShouldBe([ids["E-003"]]);
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?search=E-002")).Body).ShouldBe([ids["E-002"]]);
        Ids((await SendAsync(hr, HttpMethod.Get, $"{Employees}?search=E-00")).Body).ShouldBeEmpty("a number is found whole, never by its start");
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}?search=%20Ana")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await SendAsync(hr, HttpMethod.Get, $"{Employees}?search=Carl&cursor={Uri.EscapeDataString((string)firstPage["nextCursor"]!)}")).Status
            .ShouldBe(HttpStatusCode.BadRequest, "a cursor of a query with other filters");
    }

    [Fact]
    public async Task RF_ADM_006_the_scope_of_human_resources_bounds_where_they_register_a_worker()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var employer = await EmployerAsync(admin, "CPR990101AB1");
        var (centro, _) = await WorkSiteAsync(admin, "CDMX-01", employer);
        var (norte, _) = await WorkSiteAsync(admin, "MTY-01", employer);
        using var hrCentro = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(centro));

        (await SendAsync(hrCentro, HttpMethod.Post, Employees, Worker("E-001", employer, norte, kioskOnly: true))).Status.ShouldBe(HttpStatusCode.Forbidden);
        var (created, worker, _) = await SendAsync(hrCentro, HttpMethod.Post, Employees, Worker("E-001", employer, centro, kioskOnly: true));
        created.ShouldBe(HttpStatusCode.Created, worker.ToJsonString());

        // The worker is adscribed to its work site: human resources of the site reaches them to read and change (part 2e-3).
        (await SendAsync(hrCentro, HttpMethod.Get, $"{Employees}/{(string)worker["id"]!}")).Status.ShouldBe(HttpStatusCode.OK);
        Ids((await SendAsync(hrCentro, HttpMethod.Get, Employees)).Body).ShouldBe([(string)worker["id"]!]);

        // An employer with workers is never deleted, only deactivated (RF-ADM-002 CA2), and nobody new starts working in it.
        (await SendAsync(admin, HttpMethod.Delete, $"{Employers}/{employer}")).Status.ShouldBe(HttpStatusCode.MethodNotAllowed);
        var (_, current, employerEtag) = await SendAsync(admin, HttpMethod.Get, $"{Employers}/{employer}");
        (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{employer}/deactivate", ifMatch: employerEtag)).Status.ShouldBe(HttpStatusCode.OK, current.ToJsonString());
        var (inactive, refusal, _) = await SendAsync(admin, HttpMethod.Post, Employees, Worker("E-002", employer, centro, kioskOnly: true));
        inactive.ShouldBe(HttpStatusCode.Conflict);
        ((string?)refusal["code"]).ShouldBe("ReferenceInactive");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>A worker hired on 5-jan-2026 at the employer and the work site, with only the contact given.</summary>
    private protected static JsonObject Worker(string number, string employerId, string workSiteId, string? email = null, string? phone = null, bool? kioskOnly = null) => new()
    {
        ["person"] = new JsonObject
        {
            ["givenNames"] = "Gloria",
            ["familyName"] = "Hernández",
            ["secondFamilyName"] = "García",
            ["email"] = email,
            ["phone"] = phone,
            ["usesKioskOnly"] = kioskOnly,
        },
        ["employment"] = new JsonObject
        {
            ["employerId"] = employerId,
            ["employeeNumber"] = number,
            ["hireDate"] = "2026-01-05",
            ["payPeriodFrequency"] = "Weekly",
        },
        ["assignment"] = new JsonObject { ["workSiteId"] = workSiteId },
    };

    private protected static JsonObject Assignment(string validFrom, string workSiteId, string? departmentId = null, string? position = null) => new()
    {
        ["validFrom"] = validFrom,
        ["workSiteId"] = workSiteId,
        ["departmentId"] = departmentId,
        ["position"] = position,
    };

    private protected static List<string> Ids(JsonObject page) => [.. page["items"]!.AsArray().Select(static item => (string)item!["id"]!)];

    /// <summary>An employer and a work site where it operates, through the API.</summary>
    private protected static async Task<(string Employer, string WorkSite)> StructureAsync(HttpClient admin, string rfc, string code)
    {
        var employer = await EmployerAsync(admin, rfc);
        var (site, _) = await WorkSiteAsync(admin, code, employer);
        return (employer, site);
    }

    private protected static async Task<string> EmployerAsync(HttpClient admin, string rfc)
    {
        var (status, employer, _) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft(rfc, "Moral", $"Razón social {rfc}"));
        status.ShouldBe(HttpStatusCode.Created, employer.ToJsonString());
        return (string)employer["id"]!;
    }

    private protected static async Task<(string Id, string Etag)> WorkSiteAsync(HttpClient admin, string code, params string[] employerIds)
    {
        var (status, site, etag) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft(code, "09", employerIds));
        status.ShouldBe(HttpStatusCode.Created, site.ToJsonString());
        return ((string)site["id"]!, etag!);
    }

    /// <summary>How many rows of <paramref name="table"/> of the worker carry no <c>SourceImportJobId</c>.</summary>
    private protected static async Task<int> ProvenanceAsync(TestDatabase database, string employeeId, string table)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        var column = table == "Employee" ? "Id" : "EmployeeId";
        command.CommandText = $"SELECT COUNT(*) FROM org.{table} WHERE {column} = @employee AND SourceImportJobId IS NULL;";
        command.Parameters.Add(new SqlParameter("@employee", Guid.Parse(employeeId)));
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>Every column of the row of a worker as the owner of the database reads it (a DBA with <c>SELECT</c>, through RLS in its tenant).</summary>
    private protected static async Task<Dictionary<string, object?>> RowAsync(TestDatabase database, string employeeId)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM org.Employee WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", Guid.Parse(employeeId));
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue();
        return Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, index => reader.IsDBNull(index) ? null : reader.GetValue(index), StringComparer.Ordinal);
    }

    private protected static byte[] Bytes(Dictionary<string, object?> row, string column) => row[column].ShouldBeOfType<byte[]>(column);

    /// <summary>Whether a value of a column holds a text: as text, or as its bytes in UTF-8 or in UTF-16.</summary>
    private protected static bool Contains(object? value, string text) => value switch
    {
        string written => written.Contains(text, StringComparison.OrdinalIgnoreCase),
        byte[] bytes => bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0 || bytes.AsSpan().IndexOf(Encoding.Unicode.GetBytes(text)) >= 0,
        _ => false,
    };
}
