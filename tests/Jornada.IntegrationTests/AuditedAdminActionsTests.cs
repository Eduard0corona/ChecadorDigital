using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The administrative actions of the organization in the audit log (BLK-F1-003 part 3c-3a; RF-ADM-017, SEC-045, 06 ENT-AuditEntry) through the real API
/// and the real tokens of Jornada.Identity: each command that changes the structure or the roles records one entry, in its own transaction, with the
/// person of the token and the role its permission was granted with; a personal field only as a digest of the tenant; nothing when the command changed
/// nothing or failed; and the entries rebuild the bytes that verify against the head of the tenant.
/// </summary>
public sealed class AuditedAdminActionsTests(SqlServerFixture sql)
{
    private const string Employers = "/api/v1/employers";

    private const string Departments = "/api/v1/departments";

    private const string RoleAssignments = "/api/v1/role-assignments";

    private const string PersonRfc = "GOMR800229XY2";

    private const string Representative = "Rosa Gómez Martínez";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_017_each_change_of_the_structure_and_the_roles_is_recorded_once_with_its_person_and_role_masked_and_chained()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (hr, hrId) = await PersonAsync(identity, api, Roles.HrGeneralist);

        // An employer that is a natural person: its name, RFC, fiscal address and representative are personal (06 ENT-Employer).
        var (created, employer, etag) = await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft(PersonRfc, "Physical", "601"));
        created.ShouldBe(HttpStatusCode.Created, employer.ToJsonString());
        var employerId = (string)employer["id"]!;

        // The same data writes nothing, and a refused command records nothing: its transaction rolls back.
        var (same, _, sameEtag) = await SendAsync(admin, HttpMethod.Put, $"{Employers}/{employerId}", EmployerDraft(PersonRfc, "Physical", "601"), etag);
        same.ShouldBe(HttpStatusCode.OK);
        sameEtag.ShouldBe(etag, "nothing changed");
        (await SendAsync(admin, HttpMethod.Post, Employers, EmployerDraft(PersonRfc, "Physical", "601"))).Status.ShouldBe(HttpStatusCode.Conflict);
        (await SendAsync(hr, HttpMethod.Post, Employers, EmployerDraft("XYZ010101AAA", "Moral", "601"))).Status.ShouldBe(HttpStatusCode.Forbidden);

        var (updated, _, updatedEtag) = await SendAsync(admin, HttpMethod.Put, $"{Employers}/{employerId}", EmployerDraft(PersonRfc, "Physical", "612"), etag);
        updated.ShouldBe(HttpStatusCode.OK);

        // Human resources create a department with their own role (Organization.Manage: O(HR), A(ADM)).
        var (department, departmentBody, _) = await SendAsync(hr, HttpMethod.Post, Departments, new JsonObject { ["code"] = "VENTAS", ["name"] = "Ventas" });
        department.ShouldBe(HttpStatusCode.Created, departmentBody.ToJsonString());

        (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{employerId}/deactivate", ifMatch: updatedEtag)).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{employerId}/deactivate", ifMatch: updatedEtag)).Status.ShouldBe(HttpStatusCode.OK, "already applied");

        var member = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(member, TenantA);
        var (granted, assignment, _) = await SendAsync(admin, HttpMethod.Post, RoleAssignments, new JsonObject { ["userId"] = member, ["role"] = "Payroll", ["scopeType"] = "Tenant" });
        granted.ShouldBe(HttpStatusCode.Created, assignment.ToJsonString());
        var assignmentId = (string)assignment["id"]!;
        (await SendAsync(admin, HttpMethod.Post, $"{RoleAssignments}/{assignmentId}/revoke")).Status.ShouldBe(HttpStatusCode.OK);

        var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        rows.Select(static row => (row.Seq, row.Action, row.EntityType, row.ActorKind, row.ActorRole)).ShouldBe(
        [
            (1L, "EmployerCreated", "Employer", "User", "TenantAdmin"),
            (2L, "EmployerUpdated", "Employer", "User", "TenantAdmin"),
            (3L, "DepartmentCreated", "Department", "User", "HrGeneralist"),
            (4L, "EmployerDeactivated", "Employer", "User", "TenantAdmin"),
            (5L, "RoleGranted", "RoleAssignment", "User", "TenantAdmin"),
            (6L, "RoleRevoked", "RoleAssignment", "User", "TenantAdmin"),
        ]);
        rows.Select(static row => row.ActorUserId).ShouldBe([adminId, adminId, hrId, adminId, adminId, adminId]);
        rows.Select(static row => row.EntityId).ShouldBe([employerId, employerId, (string)departmentBody["id"]!, employerId, assignmentId, assignmentId]);
        rows.ShouldAllBe(static row => row.ScopeJson == null && row.Reason == null && row.SupportGrantId == null);

        // The personal fields go as the digest of the tenant of field|value, never in clear.
        var digests = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (field, value) in new[]
        {
            ("legalName", "Comercializadora del Pacífico"), ("rfc", PersonRfc), ("fiscalAddress", Address().ToJsonString()), ("legalRepresentativeName", Representative),
        })
        {
            digests[field] = await DigestAsync(api, $"{field}|{value}");
        }

        var createdChanges = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
        createdChanges.Select(static change => (string)change!["field"]!).ShouldBe(
            ["legalName", "rfc", "personType", "taxRegime", "fiscalAddress", "legalRepresentativeName", "jurisdiction", "status"]);
        foreach (var change in createdChanges.Where(change => digests.ContainsKey((string)change!["field"]!)))
        {
            var field = (string)change!["field"]!;
            change.ToJsonString().ShouldBe($$"""{"changed":true,"digest":"{{digests[field]}}","field":"{{field}}"}""", field);
        }

        createdChanges.Single(static change => (string)change!["field"]! == "taxRegime")!.ToJsonString().ShouldBe("""{"after":"601","before":null,"field":"taxRegime"}""");
        foreach (var clear in new[] { PersonRfc, Representative, "Pacífico", "Pac\\u00edfico", "Insurgentes", "06600" })
        {
            rows.ShouldAllBe(row => row.ChangesJson == null || !row.ChangesJson.Contains(clear, StringComparison.Ordinal), clear);
        }

        rows[1].ChangesJson.ShouldBe("""[{"after":"612","before":"601","field":"taxRegime"}]""", "only what changed");
        rows[3].ChangesJson.ShouldBe("""[{"after":"Inactive","before":"Active","field":"status"}]""");
        JsonNode.Parse(rows[2].ChangesJson!)!.AsArray().Select(static change => (string)change!["field"]!).ShouldBe(["code", "name", "status"]);
        var grant = JsonNode.Parse(rows[4].ChangesJson!)!.AsArray();
        grant.Select(static change => (string)change!["field"]!).ShouldBe(["userId", "role", "scopeType", "validFrom"]);
        ((string?)grant.Single(static change => (string)change!["field"]! == "userId")!["after"]).ShouldBe(member.ToString("D"));
        var revoked = JsonNode.Parse(rows[5].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)revoked["field"]).ShouldBe("revokedAtUtc");
        ((string?)revoked["before"]).ShouldBeNull();

        // The entries are the chain of the tenant: their rows rebuild the bytes that verify against its head.
        var verification = AuditChainVerifier.Verify(TenantA, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.ToString());
    }

    /// <summary>The digest a personal field of the audit log keeps: the blind index of tenant A with the keys of the API host (Development).</summary>
    private static async Task<string> DigestAsync(ApiServer api, string message)
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        using var tenant = TenantScope.Begin(TestDatabase.TenantA);
        var digest = await scope.ServiceProvider.GetRequiredService<IFieldEncryptor>()
            .BlindIndexAsync(new EncryptedColumn("compl", "AuditEntry", "ChangesJson"), message, Token);
        return Convert.ToHexStringLower(digest);
    }

    private static async Task<(HttpClient Client, Guid Person)> PersonAsync(IdentityServer identity, ApiServer api, Role role)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, role.Code, "Tenant", null);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        return (api.CreateClient(tokens.AccessToken!), user);
    }

    /// <summary>Sends a request (a POST with a fresh <c>Idempotency-Key</c>) and returns its status, body and <c>ETag</c>.</summary>
    private static async Task<(HttpStatusCode Status, JsonObject Body, string? Etag)> SendAsync(
        HttpClient client, HttpMethod method, string path, JsonObject? body = null, string? ifMatch = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        var parsed = text.Length == 0 ? new JsonObject() : JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        return (response.StatusCode, parsed, response.Headers.ETag?.ToString());
    }

    private static JsonObject EmployerDraft(string rfc, string personType, string taxRegime) => new()
    {
        ["legalName"] = "Comercializadora del Pacífico",
        ["rfc"] = rfc,
        ["personType"] = personType,
        ["taxRegime"] = taxRegime,
        ["fiscalAddress"] = Address(),
        ["legalRepresentativeName"] = Representative,
        ["jurisdiction"] = "Federal",
    };

    private static JsonObject Address() => new()
    {
        ["street"] = "Avenida Insurgentes Sur",
        ["exteriorNumber"] = "1602",
        ["neighborhood"] = "Crédito Constructor",
        ["postalCode"] = "06600",
        ["municipality"] = "Benito Juárez",
        ["stateCode"] = "09",
    };
}
