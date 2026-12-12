using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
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
/// The administrative actions of the organization in the audit log (BLK-F1-003 parts 3c-3a and 3c-3b; RF-ADM-017, SEC-045, 06 ENT-AuditEntry) through the real API
/// and the real tokens of Jornada.Identity: each command that changes the structure or the roles records one entry, in its own transaction, with the
/// person of the token and the role its permission was granted with; a personal field only as a digest of the tenant; nothing when the command changed
/// nothing or failed; and the entries rebuild the bytes that verify against the head of the tenant.
/// </summary>
public sealed partial class AuditedAdminActionsTests(SqlServerFixture sql)
{
    private const string Employers = "/api/v1/employers";

    private const string Departments = "/api/v1/departments";

    private const string WorkSites = "/api/v1/work-sites";

    private const string Teams = "/api/v1/teams";

    private const string RoleAssignments = "/api/v1/role-assignments";

    private const string Workers = "/api/v1/employees";

    // A CURP of RENAPO (its sample) and another with its check digit, an RFC of a natural person and an NSS.
    private const string WorkerCurp = "HEGG560427MVZRRL04";
    private const string WorkerPhone = "+525512345678";

    private const string OtherCurp = "HEGG560427MVZRRL12";

    private const string WorkerRfc = "HEGG560427AB1";

    private const string WorkerNss = "12345678901";

    private const string PersonRfc = "GOMR800229XY2";

    private const string Representative = "Rosa Gómez Martínez";

    private static readonly Guid TenantA = TestDatabase.TenantA.Value;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_017_a_change_of_an_employer_a_department_or_a_role_is_recorded_once_with_its_person_and_role_masked_and_chained()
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
            rows.ShouldAllBe(row => row.ChangesJson == null || !WithoutRandomHex(row.ChangesJson).Contains(clear, StringComparison.Ordinal), clear);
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

    [Fact]
    public async Task RF_ADM_017_each_change_of_a_worker_and_of_their_history_is_recorded_as_theirs_with_their_personal_data_masked_and_chained()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, _) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (hr, hrId) = await PersonAsync(identity, api, Roles.HrGeneralist);
        var first = await CreatedIdAsync(admin, Employers, MoralEmployer("CPR990101AB1"));
        var second = await CreatedIdAsync(admin, Employers, MoralEmployer("SAL010101AB2"));
        var site = await CreatedIdAsync(admin, WorkSites, new JsonObject
        {
            ["code"] = "CDMX-01", ["name"] = "Centro CDMX-01", ["kind"] = "Office", ["address"] = Address(),
            ["employerIds"] = new JsonArray(JsonValue.Create(first), JsonValue.Create(second)),
        });
        var team = await CreatedIdAsync(hr, Teams, new JsonObject { ["name"] = "Turno A" });

        // Gloria, with her official identifiers, and Bruno, for the kiosk only, whose direct manager she becomes.
        var (created, gloria, etag) = await SendAsync(hr, HttpMethod.Post, Workers, Worker("E-001", first, site, WorkerCurp, "gloria@example.com"));
        created.ShouldBe(HttpStatusCode.Created, gloria.ToJsonString());
        var gloriaId = (string)gloria["id"]!;
        var brunoId = await CreatedIdAsync(hr, Workers, Worker("E-002", first, site, curp: null, email: null));

        // The same data writes nothing; a new email and CURP are the change, and the RFC that stayed is not.
        var same = Person(WorkerCurp, "gloria@example.com");
        var (repeated, _, repeatedEtag) = await SendAsync(hr, HttpMethod.Put, $"{Workers}/{gloriaId}", same, etag);
        repeated.ShouldBe(HttpStatusCode.OK);
        repeatedEtag.ShouldBe(etag, "nothing changed");
        (await SendAsync(hr, HttpMethod.Put, $"{Workers}/{gloriaId}", Person(OtherCurp, "gloria.hernandez@example.com"), etag)).Status.ShouldBe(HttpStatusCode.OK);

        await ExpectAsync(hr, $"{Workers}/{gloriaId}/assignments", new JsonObject { ["validFrom"] = "2026-06-01", ["workSiteId"] = site, ["position"] = "Supervisora" });
        await ExpectAsync(hr, $"{Workers}/{brunoId}/manager", new JsonObject { ["managerEmployeeId"] = gloriaId, ["validFrom"] = "2026-02-01" });
        await ExpectAsync(hr, $"{Teams}/{team}/members", new JsonObject { ["employeeId"] = gloriaId, ["validFrom"] = "2026-03-01" });
        await ExpectAsync(hr, $"{Teams}/{team}/members/{gloriaId}/end", new JsonObject { ["validTo"] = "2026-05-01" });
        await ExpectAsync(hr, $"{Teams}/{team}/members", new JsonObject { ["employeeId"] = gloriaId, ["validFrom"] = "2026-06-01" });
        await ExpectAsync(hr, $"{Workers}/{brunoId}/transfer", new JsonObject
        {
            ["effectiveDate"] = "2026-07-01", ["employerId"] = second, ["keepSeniority"] = true, ["assignment"] = new JsonObject { ["workSiteId"] = site },
        });

        // Her termination ends her team and the direct manager of Bruno: that change is his.
        await ExpectAsync(hr, $"{Workers}/{gloriaId}/terminate", new JsonObject { ["terminationDate"] = "2026-11-30", ["reasonCode"] = "Resignation" });
        (await SendAsync(hr, HttpMethod.Post, $"{Workers}/{gloriaId}/terminate", new JsonObject { ["terminationDate"] = "2026-11-30", ["reasonCode"] = "Resignation" }))
            .Status.ShouldBe(HttpStatusCode.Conflict, "a refused command records nothing");
        await ExpectAsync(hr, $"{Workers}/{gloriaId}/rehire", new JsonObject
        {
            ["employment"] = new JsonObject { ["employerId"] = first, ["employeeNumber"] = "E-001", ["hireDate"] = "2026-12-02", ["payPeriodFrequency"] = "Weekly" },
            ["assignment"] = new JsonObject { ["workSiteId"] = site },
        });

        var rows = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static row => row.EntityType == "Employee").ToList();
        rows.Select(static row => (row.Action, row.EntityId)).ShouldBe(
        [
            ("EmployeeCreated", gloriaId), ("EmployeeCreated", brunoId), ("EmployeeUpdated", gloriaId), ("EmployeeReassigned", gloriaId),
            ("ManagerAssigned", brunoId), ("TeamMemberAdded", gloriaId), ("TeamMemberEnded", gloriaId), ("TeamMemberAdded", gloriaId),
            ("EmployeeTransferred", brunoId), ("EmployeeTerminated", gloriaId), ("ManagerAssignmentEnded", brunoId), ("EmployeeRehired", gloriaId),
        ]);
        rows.ShouldAllBe(row => row.ActorUserId == hrId && row.ActorRole == "HrGeneralist" && row.ActorKind == "User");
        foreach (var clear in new[] { "Gloria", "Hern", "García", "gloria", WorkerPhone[3..], "2040-05-01", "2042-05-01", "E-001", "E-002", WorkerCurp, OtherCurp, WorkerRfc, WorkerNss })
        {
            rows.ShouldAllBe(row => !WithoutRandomHex(row.ChangesJson!).Contains(clear, StringComparison.Ordinal), clear);
        }

        // Her identifiers go as the digest of their value, the one before only as whether it changed.
        var createdChanges = Changes(rows[0]);
        createdChanges["curp"].ToJsonString().ShouldBe($$"""{"changed":true,"digest":"{{await DigestAsync(api, $"curp|{WorkerCurp}")}}","field":"curp"}""");
        createdChanges["nss"].ToJsonString().ShouldBe($$"""{"changed":true,"digest":"{{await DigestAsync(api, $"nss|{WorkerNss}")}}","field":"nss"}""");
        createdChanges.Keys.Where(static field => field.Contains('.', StringComparison.Ordinal)).Select(static field => field[..field.IndexOf('.', StringComparison.Ordinal)])
            .ShouldBe(["employment", "employment", "assignment"]); // the relation, its number apart and the adscription

        // Every personal field only as whether it changed and its digest; her number (08 D01) as a field of its own, never inside the relation;
        // the restriction of overtime (DS, a boolean) without a digest, which its frequency would give away (BLOCKERs of #122).
        foreach (var (field, value) in new[] { ("secondFamilyName", "García"), ("phone", WorkerPhone), ("age16Date", "2040-05-01"), ("majorityDate", "2042-05-01") })
        {
            createdChanges[field].ToJsonString().ShouldBe($$"""{"changed":true,"digest":"{{await DigestAsync(api, $"{field}|{value}")}}","field":"{{field}}"}""", field);
        }

        createdChanges["overtimeRestricted"].ToJsonString().ShouldBe("""{"changed":true,"digest":null,"field":"overtimeRestricted"}""");
        var number = createdChanges.Keys.Single(static field => field.EndsWith(".employeeNumber", StringComparison.Ordinal));
        createdChanges[number].ToJsonString().ShouldBe($$"""{"changed":true,"digest":"{{await DigestAsync(api, $"{number}|E-001")}}","field":"{{number}}"}""");
        createdChanges[number[..number.LastIndexOf('.')]]["after"]!.AsObject().ContainsKey("employeeNumber").ShouldBeFalse();
        rows.SelectMany(static row => Changes(row).Values).Where(static change => change.ContainsKey("changed"))
            .ShouldAllBe(static change => change.Count == 3 && change.ContainsKey("digest") && !change.ContainsKey("before") && !change.ContainsKey("after"));
        var updated = Changes(rows[2]);
        updated.Keys.ShouldBe(["email", "curp"]);
        updated["curp"].ToJsonString().ShouldBe($$"""{"changed":true,"digest":"{{await DigestAsync(api, $"curp|{OtherCurp}")}}","field":"curp"}""");

        // Each row of history is one field with what changed in it: the adscription that closed and the one that opened.
        var reassigned = Changes(rows[3]).Values.Select(static change => (change["before"]?.ToJsonString(), change["after"]!.ToJsonString())).ToList();
        reassigned.ShouldContain(("""{"validTo":null}""", """{"validTo":"2026-06-01"}"""));
        reassigned.ShouldContain((null, $$"""{"position":"Supervisora","validFrom":"2026-06-01","workSiteId":"{{site}}"}"""), "the canonical form orders the members");
        Changes(rows[5]).ShouldHaveSingleItem().Key.ShouldBe($"team.{Guid.Parse(team):N}.20260301");
        Changes(rows[8]).Keys.Select(static field => field[..field.IndexOf('.', StringComparison.Ordinal)]).Order(StringComparer.Ordinal)
            .ShouldBe(["assignment", "assignment", "employment", "employment", "employment"]); // what closed, what opened and the number of the new relation
        var terminated = Changes(rows[9]);
        terminated.Keys.Select(static field => field[..field.IndexOf('.', StringComparison.Ordinal)]).Order(StringComparer.Ordinal)
            .ShouldBe(["assignment", "employment", "team"]);
        terminated[$"team.{Guid.Parse(team):N}.20260601"]["after"]!.ToJsonString().ShouldBe("""{"validTo":"2026-12-01"}""");
        Changes(rows[10]).ShouldHaveSingleItem().Value["after"]!.ToJsonString().ShouldBe("""{"validTo":"2026-12-01"}""", "the manager of Bruno ended with her");
        Changes(rows[11]).Keys.Where(static field => field.EndsWith(".employeeNumber", StringComparison.Ordinal)).ShouldHaveSingleItem("the number of the new relation, masked");

        var verification = AuditChainVerifier.Verify(
            TenantA,
            (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Select(AuditLogRows.Rebuild),
            await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.ToString());

        static Dictionary<string, JsonObject> Changes(AuditLogRows.AuditRow row) =>
            JsonNode.Parse(row.ChangesJson!)!.AsArray().Select(static change => change!.AsObject()).ToDictionary(static change => (string)change["field"]!, StringComparer.Ordinal);
    }

    [Fact]
    public async Task RF_ADM_017_the_registrations_work_sites_departments_and_teams_record_each_change_through_their_handlers_with_only_what_changed()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (admin, adminId) = await PersonAsync(identity, api, Roles.TenantAdmin);
        var first = await CreatedIdAsync(admin, Employers, EmployerDraft("CPR990101AB1", "Moral", "601"));
        var second = await CreatedIdAsync(admin, Employers, EmployerDraft("CPR990102AB1", "Moral", "601"));

        var registration = await CreatedIdAsync(admin, $"{Employers}/{first}/registrations", new JsonObject { ["registrationNumber"] = "Y1234567890" });
        (await SendAsync(admin, HttpMethod.Post, $"{Employers}/{first}/registrations/{registration}/deactivate")).Status.ShouldBe(HttpStatusCode.OK);

        // A work site whose only change is its set of employers: the set goes in the order of the ids, and nothing else is written.
        var (siteCreated, site, siteEtag) = await SendAsync(admin, HttpMethod.Post, WorkSites, WorkSiteDraft([first]));
        siteCreated.ShouldBe(HttpStatusCode.Created, site.ToJsonString());
        var siteId = (string)site["id"]!;
        var (siteUpdated, siteBody, siteUpdatedEtag) = await SendAsync(admin, HttpMethod.Put, $"{WorkSites}/{siteId}", WorkSiteDraft([second, first]), siteEtag);
        siteUpdated.ShouldBe(HttpStatusCode.OK, siteBody.ToJsonString());
        (await SendAsync(admin, HttpMethod.Post, $"{WorkSites}/{siteId}/deactivate", ifMatch: siteUpdatedEtag)).Status.ShouldBe(HttpStatusCode.OK);

        // A department renamed, moved under another one and deactivated.
        var (_, direction, _) = await SendAsync(admin, HttpMethod.Post, Departments, new JsonObject { ["code"] = "DIR", ["name"] = "Dirección" });
        var directionId = (string)direction["id"]!;
        var (_, sales, salesEtag) = await SendAsync(admin, HttpMethod.Post, Departments, new JsonObject { ["code"] = "VEN", ["name"] = "Ventas", ["parentId"] = directionId });
        var salesId = (string)sales["id"]!;
        var marketingId = await CreatedIdAsync(admin, Departments, new JsonObject { ["code"] = "MKT", ["name"] = "Mercadotecnia" });
        var (renamed, renamedBody, renamedEtag) = await SendAsync(admin, HttpMethod.Put, $"{Departments}/{salesId}", new JsonObject { ["code"] = "VEN", ["name"] = "Ventas nacionales" }, salesEtag);
        renamed.ShouldBe(HttpStatusCode.OK, renamedBody.ToJsonString());
        var (moved, movedBody, movedEtag) = await SendAsync(admin, HttpMethod.Post, $"{Departments}/{salesId}/move", new JsonObject { ["parentId"] = marketingId }, renamedEtag);
        moved.ShouldBe(HttpStatusCode.OK, movedBody.ToJsonString());
        (await SendAsync(admin, HttpMethod.Post, $"{Departments}/{salesId}/deactivate", ifMatch: movedEtag)).Status.ShouldBe(HttpStatusCode.OK);

        var (teamCreated, team, teamEtag) = await SendAsync(admin, HttpMethod.Post, Teams, new JsonObject { ["name"] = "Cierre de mes" });
        teamCreated.ShouldBe(HttpStatusCode.Created, team.ToJsonString());
        var teamId = (string)team["id"]!;
        (await SendAsync(admin, HttpMethod.Put, $"{Teams}/{teamId}", new JsonObject { ["name"] = "Cierre mensual" }, teamEtag)).Status.ShouldBe(HttpStatusCode.OK);

        var rows = await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA);
        rows.Select(static row => (row.Action, row.EntityType, row.EntityId)).ShouldBe(
        [
            ("EmployerCreated", "Employer", first),
            ("EmployerCreated", "Employer", second),
            ("EmployerRegistrationCreated", "EmployerRegistration", registration),
            ("EmployerRegistrationDeactivated", "EmployerRegistration", registration),
            ("WorkSiteCreated", "WorkSite", siteId),
            ("WorkSiteUpdated", "WorkSite", siteId),
            ("WorkSiteDeactivated", "WorkSite", siteId),
            ("DepartmentCreated", "Department", directionId),
            ("DepartmentCreated", "Department", salesId),
            ("DepartmentCreated", "Department", marketingId),
            ("DepartmentUpdated", "Department", salesId),
            ("DepartmentMoved", "Department", salesId),
            ("DepartmentDeactivated", "Department", salesId),
            ("TeamCreated", "Team", teamId),
            ("TeamUpdated", "Team", teamId),
        ]);
        rows.ShouldAllBe(row => row.ActorUserId == adminId && row.ActorRole == "TenantAdmin");
        rows.Select(static row => row.Seq).ShouldBe([.. Enumerable.Range(1, rows.Count).Select(static seq => (long)seq)]);

        var registered = JsonNode.Parse(rows[2].ChangesJson!)!.AsArray();
        registered.Select(static change => (string)change!["field"]!).ShouldBe(["employerId", "registrationNumber", "status"]);
        rows[3].ChangesJson.ShouldBe("""[{"after":"Inactive","before":"Active","field":"status"}]""");
        var sorted = string.Join(',', new[] { Guid.Parse(first), Guid.Parse(second) }.Order().Select(static id => $"\"{id:D}\""));
        JsonNode.Parse(rows[4].ChangesJson!)!.AsArray().Single(static change => (string)change!["field"]! == "employerIds")!.ToJsonString()
            .ShouldBe($$"""{"after":["{{first}}"],"before":[],"field":"employerIds"}""");
        rows[5].ChangesJson.ShouldBe($$"""[{"after":[{{sorted}}],"before":["{{first}}"],"field":"employerIds"}]""", "only the set of employers changed");
        rows[6].ChangesJson.ShouldBe("""[{"after":"Inactive","before":"Active","field":"status"}]""");
        JsonNode.Parse(rows[8].ChangesJson!)!.AsArray().Select(static change => (string)change!["field"]!).ShouldBe(["parentId", "code", "name", "status"]);
        rows[10].ChangesJson.ShouldBe("""[{"after":"Ventas nacionales","before":"Ventas","field":"name"}]""");
        rows[11].ChangesJson.ShouldBe($$"""[{"after":"{{marketingId}}","before":"{{directionId}}","field":"parentId"}]""");
        rows[12].ChangesJson.ShouldBe("""[{"after":"Inactive","before":"Active","field":"status"}]""");
        JsonNode.Parse(rows[13].ChangesJson!)!.AsArray().Select(static change => (string)change!["field"]!).ShouldBe(["name", "status"]);
        rows[14].ChangesJson.ShouldBe("""[{"after":"Cierre mensual","before":"Cierre de mes","field":"name"}]""");

        var verification = AuditChainVerifier.Verify(TenantA, rows.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(identity.Database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.ToString());
    }

    private static JsonObject WorkSiteDraft(string[] employerIds) => new()
    {
        ["code"] = "CDMX-01",
        ["name"] = "Centro CDMX-01",
        ["kind"] = "Office",
        ["address"] = Address(),
        ["employerIds"] = new JsonArray([.. employerIds.Select(static id => JsonValue.Create(id))]),
    };

    /// <summary>
    /// <paramref name="changesJson"/> with each value drawn at random in the run emptied, to look for values in clear outside them: a digest and a GUID are
    /// hex, and a value of digits can be in them by chance (the postal code 06600 in the digest <c>…4120660046bb…</c>). A digest is the blind index of
    /// <c>field|value</c> and a GUID an id, never a personal value; the instants of the run never have five digits in a row.
    /// </summary>
    private static string WithoutRandomHex(string changesJson) => RandomHex().Replace(changesJson, "\"\"");

    [GeneratedRegex("(?<=\"digest\":)\"[0-9a-f]+\"|\"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\"")]
    private static partial Regex RandomHex();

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

    private static async Task<string> CreatedIdAsync(HttpClient client, string path, JsonObject body)
    {
        var (status, created, _) = await SendAsync(client, HttpMethod.Post, path, body);
        status.ShouldBe(HttpStatusCode.Created, created.ToJsonString());
        return (string)created["id"]!;
    }

    private static async Task ExpectAsync(HttpClient client, string path, JsonObject body)
    {
        var (status, answer, _) = await SendAsync(client, HttpMethod.Post, path, body);
        ((int)status).ShouldBeInRange(200, 201, $"{path}: {answer.ToJsonString()}");
    }

    private static JsonObject MoralEmployer(string rfc) => new()
    {
        ["legalName"] = $"Razón social {rfc}",
        ["rfc"] = rfc,
        ["personType"] = "Moral",
        ["taxRegime"] = "601",
        ["fiscalAddress"] = Address(),
        ["jurisdiction"] = "Federal",
    };

    private static JsonObject Person(string? curp, string? email) => new()
    {
        ["givenNames"] = "Gloria",
        ["familyName"] = "Hernández",
        ["secondFamilyName"] = "García",
        ["email"] = email,
        ["phone"] = email is null ? null : WorkerPhone,
        ["usesKioskOnly"] = email is null,
        ["curp"] = curp,
        ["rfc"] = curp is null ? null : WorkerRfc,
        ["nss"] = curp is null ? null : WorkerNss,
        ["age16Date"] = email is null ? null : "2040-05-01",
        ["majorityDate"] = email is null ? null : "2042-05-01",
        ["overtimeRestricted"] = email is not null,
    };

    private static JsonObject Worker(string number, string employerId, string workSiteId, string? curp, string? email) => new()
    {
        ["person"] = Person(curp, email),
        ["employment"] = new JsonObject
        {
            ["employerId"] = employerId, ["employeeNumber"] = number, ["hireDate"] = "2026-01-05", ["payPeriodFrequency"] = "Weekly",
        },
        ["assignment"] = new JsonObject { ["workSiteId"] = workSiteId },
    };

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
