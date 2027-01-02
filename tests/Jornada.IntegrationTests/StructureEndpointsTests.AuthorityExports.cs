using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The request of an authority export (07 <c>POST /exports/authority</c>; RF-AUT-001, RF-AUT-002 CA2, RF-AUT-005 CA1, RN-242, SEC-054; BLK-F1-029 part
/// 29e): the rules of 29b answered with the codes of 07, the scope of the caller over the whole request, the template in force or an earlier one, the row
/// of <c>rep.ExportJob</c> in <c>Queued</c> and its audit entry with who, what, why and the free texts only as their digest.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string AuthorityExports = "/api/v1/exports/authority";

    private protected const string ExportReference = "Orden de inspección STPS/123/2027";

    private protected const string ExportJustification = "La inspección pide verificar en qué centro marcó cada trabajador";
}

public sealed partial class StructureEndpointsAuthorityExportsTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_AUT_005_CA1_without_a_reason_nothing_is_queued_and_an_export_is_queued_with_its_reason_its_scope_and_its_template_and_who_asked_why()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var auditor = await PersonAsync(identity, api, Roles.Auditor);
        using var payroll = await PersonAsync(identity, api, Roles.Payroll);
        var (employer, site) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var (otherSite, _) = await WorkSiteAsync(admin, "CDMX-02", employer);
        var (_, otherEmployerSite) = await StructureAsync(admin, "OTR990101AB1", "MTY-01");
        var first = await HiredAsync(hr, Worker("E-001", employer, site, email: "uno@example.com"));
        var second = await HiredAsync(hr, Worker("E-002", employer, otherSite, email: "dos@example.com"));
        using var siteHr = await PersonAsync(identity, api, Roles.HrGeneralist, "WorkSite", Guid.Parse(otherSite));
        var today = SystemClock.Instance.GetCurrentInstant().InZone(DateTimeZoneProviders.Tzdb["America/Mexico_City"]).Date;
        var from = Iso(today.PlusDays(-30));
        var to = Iso(today);

        // The shape of the body: the employer and the dates, ISO.
        var (empty, emptyProblem, _) = await SendAsync(hr, HttpMethod.Post, AuthorityExports, new JsonObject());
        empty.ShouldBe(HttpStatusCode.BadRequest, emptyProblem.ToJsonString());
        ((string?)emptyProblem["code"]).ShouldBe("ValidationFailed");
        emptyProblem["errors"]!.AsObject().Select(static error => error.Key).Order(StringComparer.Ordinal).ShouldBe(["employerId", "from", "to"]);

        // RF-AUT-005 CA1: without a reason or a reference nothing is generated (422); RF-AUT-002 CA2: nothing sensitive without its justification (422).
        var noReason = ExportDraft(employer, from, to);
        noReason.Remove("reasonCode");
        await ShouldRefuseAsync(hr, noReason, HttpStatusCode.UnprocessableEntity, "ExportReasonRequired");
        var noReference = ExportDraft(employer, from, to);
        noReference["reference"] = "   ";
        await ShouldRefuseAsync(hr, noReference, HttpStatusCode.UnprocessableEntity, "ExportReasonRequired");
        var coordinates = ExportDraft(employer, from, to);
        coordinates["includeSensitive"] = new JsonObject { ["coordinates"] = true, ["selfies"] = false };
        await ShouldRefuseAsync(hr, coordinates, HttpStatusCode.UnprocessableEntity, "SensitiveExportJustificationRequired");

        // The period ends today at the latest, in the zone of reference.
        var (future, futureProblem, _) = await SendAsync(hr, HttpMethod.Post, AuthorityExports, ExportDraft(employer, from, Iso(today.PlusDays(2))));
        future.ShouldBe(HttpStatusCode.BadRequest, futureProblem.ToJsonString());
        futureProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["to"]);

        // Who may: HR and the administrator; payroll does not hold the permission (403), and the auditor holds it only "si se otorga", a grant with no
        // storage yet, so their scope reaches nobody and finds no employer (404, fails closed).
        await ShouldRefuseAsync(payroll, ExportDraft(employer, from, to), HttpStatusCode.Forbidden, "Forbidden");
        await ShouldRefuseAsync(auditor, ExportDraft(employer, from, to), HttpStatusCode.NotFound, "NotFound");

        // The own scope of a worker (S, "constancia propia") is their certificate, not a package for an authority, not even of their own record: it
        // reaches no unit of the organization, so it finds no employer (404, as one that does not exist).
        using var worker = await LinkedPersonAsync(identity, api, first, Roles.Employee);
        await ShouldRefuseAsync(worker, ExportDraft(employer, from, to, employees: [first]), HttpStatusCode.NotFound, "NotFound");

        // What it names exists: the employer, its work sites and its workers (404, SEC-003); a work site where the employer did not operate in the period
        // is a 400.
        await ShouldRefuseAsync(admin, ExportDraft(Guid.NewGuid().ToString(), from, to), HttpStatusCode.NotFound, "NotFound");
        await ShouldRefuseAsync(admin, ExportDraft(employer, from, to, workSites: [Guid.NewGuid().ToString()]), HttpStatusCode.NotFound, "NotFound");
        var (foreignSite, foreignSiteProblem, _) =
            await SendAsync(admin, HttpMethod.Post, AuthorityExports, ExportDraft(employer, from, to, workSites: [otherEmployerSite]));
        foreignSite.ShouldBe(HttpStatusCode.BadRequest, "the employer does not operate at that work site");
        foreignSiteProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["workSiteIds"]);
        await ShouldRefuseAsync(admin, ExportDraft(employer, from, to, employees: [first, Guid.NewGuid().ToString()]), HttpStatusCode.NotFound, "NotFound");

        // The template: the one in force or an earlier one; one the catalogue does not offer today is refused.
        var unknownTemplate = ExportDraft(employer, from, to);
        unknownTemplate["template"] = new JsonObject { ["code"] = "NO-EXISTE", ["version"] = 1 };
        var (template, templateProblem, _) = await SendAsync(admin, HttpMethod.Post, AuthorityExports, unknownTemplate);
        template.ShouldBe(HttpStatusCode.BadRequest, templateProblem.ToJsonString());
        templateProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["template"]);

        // The scope covers the whole request: HR of a work site exports its work site or its workers, never the whole employer or another work site.
        await ShouldRefuseAsync(siteHr, ExportDraft(employer, from, to), HttpStatusCode.Forbidden, "Forbidden");
        await ShouldRefuseAsync(siteHr, ExportDraft(employer, from, to, workSites: [site]), HttpStatusCode.Forbidden, "Forbidden");
        await ShouldRefuseAsync(siteHr, ExportDraft(employer, from, to, employees: [first]), HttpStatusCode.Forbidden, "Forbidden");
        (await RequestExportAsync(siteHr, ExportDraft(employer, from, to, workSites: [otherSite]), Guid.NewGuid().ToString())).Status
            .ShouldBe(HttpStatusCode.Accepted);
        (await RequestExportAsync(siteHr, ExportDraft(employer, from, to, employees: [second]), Guid.NewGuid().ToString())).Status
            .ShouldBe(HttpStatusCode.Accepted);

        // HR of the tenant asks with coordinates and their justification: 202 with Location; the same Idempotency-Key answers the same export.
        var draft = ExportDraft(employer, from, to, workSites: [site, site], employees: [first]);
        draft["reference"] = $"  {ExportReference} ";
        draft["template"] = new JsonObject { ["code"] = "JORNADA-PROPIA", ["version"] = 1 };
        draft["includeSensitive"] = new JsonObject { ["coordinates"] = true, ["selfies"] = false };
        draft["sensitiveJustification"] = ExportJustification;
        var key = Guid.NewGuid().ToString();
        var accepted = await RequestExportAsync(hr, draft, key);
        accepted.Status.ShouldBe(HttpStatusCode.Accepted, accepted.Body.ToJsonString());
        var exportId = Guid.Parse((string)accepted.Body["exportId"]!);
        ((string?)accepted.Body["status"]).ShouldBe("Queued");
        accepted.Location.ShouldBe($"/api/v1/exports/{exportId:D}");
        var replay = await RequestExportAsync(hr, draft, key);
        replay.Status.ShouldBe(HttpStatusCode.Accepted);
        ((string?)replay.Body["exportId"]).ShouldBe(exportId.ToString("D"));

        // The row waits in the queue for the job of 29g, with the request normalised and the file alive 7 days from the request.
        var row = await ExportRowAsync(identity.Database, exportId);
        ((string)row["Kind"]!, (string)row["Status"]!, (string)row["ReasonCode"]!, (string)row["Reference"]!).ShouldBe(("Authority", "Queued", "Inspection", ExportReference));
        ((bool)row["IncludeSensitive"]!, (string)row["SensitiveJustification"]!).ShouldBe((true, ExportJustification));
        row["TemplateId"].ShouldBe(await OwnFormatIdAsync(identity.Database));
        ((DateTime)row["ExpiresAtUtc"]! - (DateTime)row["RequestedAtUtc"]!).ShouldBe(TimeSpan.FromDays(7));
        row["StartedAtUtc"].ShouldBeNull();
        ((string)row["CutoffJson"]!).ShouldBe("{}");
        var filters = JsonNode.Parse((string)row["FiltersJson"]!)!.AsObject();
        ((string?)filters["employerId"], (string?)filters["from"], (string?)filters["to"]).ShouldBe((employer, from, to));
        filters["workSiteIds"]!.AsArray().Select(static id => (string?)id).ShouldBe([site], "without repeats");
        filters["employeeIds"]!.AsArray().Select(static id => (string?)id).ShouldBe([first]);
        ((bool)filters["includeSensitive"]!["coordinates"]!, (bool)filters["includeSensitive"]!["selfies"]!).ShouldBe((true, false));
        (await ExportCountAsync(identity.Database)).ShouldBe(3, "two of HR of the work site and one of HR, its replay included");

        // PRV-035, SEC-054: the audit log keeps who asked, with which role, what for and why, and the free texts only as their digest.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA))
            .Single(entry => entry.EntityType == "ExportJob" && entry.EntityId == exportId.ToString("D"));
        (entry.Action, entry.ActorRole, entry.Reason).ShouldBe(("ExportRequested", Roles.HrGeneralist.Code, "Inspection"));
        entry.ActorUserId.ShouldBe((Guid)row["RequestedByUserId"]!);
        var scope = JsonNode.Parse(entry.ScopeJson.ShouldNotBeNull())!.AsObject();
        ((string?)scope["employerId"]).ShouldBe(employer);
        scope["employeeIds"]!.AsArray().Select(static id => (string?)id).ShouldBe([first]);
        var changes = entry.ChangesJson.ShouldNotBeNull();
        changes.ShouldContain("sensitiveJustification");
        changes.ShouldContain("JORNADA-PROPIA");
        changes.ShouldNotContain(ExportReference, Case.Sensitive, "the reference may name someone: only its digest");
        changes.ShouldNotContain(ExportJustification, Case.Sensitive, "the justification may name someone: only its digest");

        // Without template, the one in force today; the administrator reaches every employer.
        var plain = await RequestExportAsync(admin, ExportDraft(employer, from, to), Guid.NewGuid().ToString());
        plain.Status.ShouldBe(HttpStatusCode.Accepted, plain.Body.ToJsonString());
        (await ExportRowAsync(identity.Database, Guid.Parse((string)plain.Body["exportId"]!)))["TemplateId"].ShouldBe(await OwnFormatIdAsync(identity.Database));

        // The employer is of tenant A: HR of tenant B does not find it.
        using var otherHr = await PersonInAsync(identity, api, Roles.HrGeneralist, TestDatabase.TenantB.Value);
        await ShouldRefuseAsync(otherHr, ExportDraft(employer, from, to), HttpStatusCode.NotFound, "NotFound");

        // A work site or a worker of tenant B next to an employer of tenant A is not found either (404, as one that does not exist, SEC-003): the ids
        // of another tenant never reach the export, and nothing tells that they exist there.
        var (tenantBEmployee, tenantBSite) = await TenantBWorkerAsync(identity);
        var exportsBefore = await ExportCountAsync(identity.Database);
        await ShouldRefuseAsync(admin, ExportDraft(employer, from, to, workSites: [site, tenantBSite]), HttpStatusCode.NotFound, "NotFound");
        await ShouldRefuseAsync(admin, ExportDraft(employer, from, to, employees: [first, tenantBEmployee]), HttpStatusCode.NotFound, "NotFound");
        (await ExportCountAsync(identity.Database)).ShouldBe(exportsBefore, "nothing is queued");
    }
}

public abstract partial class StructureEndpointsTests
{
    /// <summary>A worker of tenant B, with the work site of their assignment (a structure of their own in that tenant).</summary>
    private protected static async Task<(string Employee, string WorkSite)> TenantBWorkerAsync(IdentityServer identity)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantB.Value);
        var employee = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantB.Value, user);
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantB);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT WorkSiteId FROM org.EmployeeAssignment WHERE EmployeeId = @employee;";
        command.Parameters.Add(new SqlParameter("@employee", employee));
        return (employee.ToString("D"), ((Guid)(await command.ExecuteScalarAsync(Token))!).ToString("D"));
    }

    private protected static JsonObject ExportDraft(string employer, string from, string to, string[]? workSites = null, string[]? employees = null) => new()
    {
        ["employerId"] = employer,
        ["workSiteIds"] = workSites is null ? null : new JsonArray([.. workSites.Select(static id => JsonValue.Create(id))]),
        ["employeeIds"] = employees is null ? null : new JsonArray([.. employees.Select(static id => JsonValue.Create(id))]),
        ["from"] = from,
        ["to"] = to,
        ["reasonCode"] = "Inspection",
        ["reference"] = ExportReference,
        ["includeSensitive"] = new JsonObject { ["coordinates"] = false, ["selfies"] = false },
        ["sensitiveJustification"] = null,
        ["zipPassword"] = null,
    };

    private protected static string Iso(LocalDate date) => LocalDatePattern.Iso.Format(date);

    private protected static async Task ShouldRefuseAsync(HttpClient client, JsonObject draft, HttpStatusCode status, string code)
    {
        var (actual, problem, _) = await SendAsync(client, HttpMethod.Post, AuthorityExports, draft);
        actual.ShouldBe(status, problem.ToJsonString());
        ((string?)problem["code"]).ShouldBe(code, problem.ToJsonString());
    }

    /// <summary>Requests an export with the given <c>Idempotency-Key</c> and returns its status, body and <c>Location</c>.</summary>
    private protected static async Task<(HttpStatusCode Status, JsonObject Body, string? Location)> RequestExportAsync(HttpClient client, JsonObject draft, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AuthorityExports) { Content = JsonContent.Create(draft) };
        request.Headers.Add("Idempotency-Key", key);
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject(), response.Headers.Location?.ToString());
    }

    private protected static async Task<Dictionary<string, object?>> ExportRowAsync(TestDatabase database, Guid id)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT * FROM rep.ExportJob WHERE Id = @id;";
        command.Parameters.Add(new SqlParameter("@id", id));
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue();
        return Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, index => reader.IsDBNull(index) ? null : reader.GetValue(index), StringComparer.Ordinal);
    }

    private protected static async Task<int> ExportCountAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM rep.ExportJob;";
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private protected static async Task<Guid> OwnFormatIdAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id FROM plat.AuthorityExportTemplate WHERE Code = 'JORNADA-PROPIA' AND Version = 1;";
        return (Guid)(await command.ExecuteScalarAsync(Token))!;
    }
}
