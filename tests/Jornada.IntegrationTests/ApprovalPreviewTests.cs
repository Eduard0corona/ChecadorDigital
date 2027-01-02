using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// "¿A quién llegaría?" and the date of the tenant (BLK-F2-004 part 4h-2b-1; 07 API-Approvals <c>GET /employees/{employeeId}/approval-preview</c>; 06
/// ENT-ApprovalRoute «Versiones y vigencias»; resolution of the owner on <c>PA-F2-004-54</c>; RN-200, RN-201, A-1, A-2): the version in force today in
/// <c>Tenant.DefaultTimeZone</c>, the most specific that reaches the worker, each level with who would decide it; a new version starts tomorrow in that
/// zone; a zone that is absent or not valid fails closed. Real tokens, roles of <c>org.RoleAssignment</c> and RLS.
/// </summary>
public sealed class ApprovalPreviewTests(SqlServerFixture sql)
{
    private const string Hr48 = """{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"],"leadBeforeStart":null}""";

    // 23:30 of 15 January 2027 in Mexico City, already 00:30 of the 16th in Cancún and in UTC.
    private static readonly Instant LateOnThe15th = Instant.FromUtc(2027, 1, 16, 5, 30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_009_the_preview_gives_the_route_in_force_today_in_the_zone_of_the_tenant_and_who_would_decide_each_level()
    {
        var clock = new FieldEncryptionTests.MutableClock(LateOnThe15th);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        var (employee, worker) = await WorkerAsync(identity, api);
        var (bossUser, boss, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        var bigBossUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(bigBossUser, TestDatabase.TenantA.Value);
        var bigBoss = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, bigBossUser);
        await ExecuteAsync(identity.Database, $"INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom) VALUES (NEWID(), @tenant, '{boss}', '{bigBoss}', '2026-01-01');");

        // Each approver with a name of their own (MINOR 5057023497 of #536): a name taken from another level, or from the worker, turns this red.
        await ExecuteAsync(identity.Database, $"UPDATE org.Employee SET DisplayName = N'Julia Jefa Directa' WHERE Id = '{boss}';");
        await ExecuteAsync(identity.Database, $"UPDATE org.Employee SET DisplayName = N'Mario Jefe Del Jefe' WHERE Id = '{bigBoss}';");
        var specialistUser = await identity.CreateUserAsync(displayName: "Nora Especialista");
        await identity.AddMembershipAsync(specialistUser, TestDatabase.TenantA.Value);
        var employer = (Guid)(await RowAsync(identity.Database, "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @id;", employee))["EmployerId"]!;
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        // Vacation: the tenant's, and the employer's in two versions; the second one starts on the 16th, still tomorrow in Mexico City.
        await RouteAsync(identity.Database, "Vacation", null, """[{"level":1,"assignee":"DirectManager"}]""", 1, "2027-01-01", null);
        var first = await RouteAsync(identity.Database, "Vacation", employer, """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]""", 1, "2027-01-10", "2027-01-16");
        var second = await RouteAsync(identity.Database, "Vacation", employer, """[{"level":1,"assignee":"DirectManager"}]""", 2, "2027-01-16", null);

        // Overtime with the manager of the manager, OvertimeRatification with a specific user, and PunchCorrection with its reference, all of the tenant.
        await RouteAsync(identity.Database, "Overtime", null, """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"ManagerOfManager","when":{"minutes":{"gt":120}}}]""", 1, "2027-01-01", null);
        await RouteAsync(identity.Database, "OvertimeRatification", null,
            """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"SpecificUser","userId":"{user}","when":{"minutes":{"gt":60}}}]"""
                .Replace("{user}", bossUser.ToString("D"), StringComparison.Ordinal), 1, "2027-01-01", null);
        await RouteAsync(identity.Database, "PunchCorrection", null, """[{"level":1,"assignee":"PolicyReference","policy":"Correction.employee_request_approver"}]""", 1, "2027-01-01", null);
        var before = await EffectsAsync(identity.Database);

        var preview = await PreviewAsync(admin, employee, "Vacation");
        ((string?)preview["date"], (string?)preview["timeZone"], (Guid?)preview["route"]!["id"], (string?)preview["route"]!["scopeType"])
            .ShouldBe(("2027-01-15", "America/Mexico_City", (Guid?)first, "Employer"), "the 15th in the tenant, not the 16th of UTC: the scheduled version is not in force yet");
        ((string?)preview["route"]!["validTo"], (bool)preview["route"]!["appliesAfterCutover"]!).ShouldBe(("2027-01-16", true));
        Level(preview, 0).ShouldBe(("DirectManager", "DirectManager", (Guid?)boss, null, "Julia Jefa Directa"));
        Level(preview, 1).ShouldBe(("HrOfScope", "HrOfScope", null, null, null), "HR of the scope is a pool");
        preview["levels"]![1]!["configured"]!["when"]!.ToJsonString().ShouldBe("""{"days":{"gt":10}}""", "a conditional level, shown with its threshold");

        // A potential view, not a prediction (PA-F2-004-56 (a)): the conditional level is assumed to apply, and the answer says what it assumes. The worker
        // is placed today, so require_distinct_approvers is the value of their policy and nothing provisional is said about it (part 4i-2b).
        Assumed(preview).ShouldBe([false, true], "only the conditional level is assumed to apply");
        ((bool?)preview["potential"]).ShouldBe(true);
        // Only four kinds have their route of the tenant: the routes are not provisioned, and the answer says so first (part 4h-2b-3b).
        Codes(preview).ShouldBe(["RoutesNotProvisioned", "ConditionalLevelsAssumedToApply", "DelegationsNotApplied", "CutoverNotAsserted"]);
        preview["assumptions"]!.AsArray().ShouldAllBe(static assumption => ((string?)assumption!["text"])!.Length > 0, "each one with its text in Spanish");
        preview["escalation"]!.ToJsonString().ShouldBe("""{"mode":"Escalation","window":"PT48H","clock":"Business","destinations":["HrOfScope"]}""");

        // Across midnight of the tenant the scheduled version is in force; a tenant in Cancún is already on the 16th.
        clock.Now = Instant.FromUtc(2027, 1, 16, 6, 0);
        preview = await PreviewAsync(admin, employee, "Vacation");
        ((string?)preview["date"], (Guid?)preview["route"]!["id"], preview["levels"]!.AsArray().Count).ShouldBe(("2027-01-16", (Guid?)second, 1));
        Assumed(preview).ShouldBe([false]);
        Codes(preview).ShouldBe(["RoutesNotProvisioned", "DelegationsNotApplied"], "nothing conditional, no optional level");
        clock.Now = LateOnThe15th;
        await ZoneAsync(identity.Database, "America/Cancun");
        preview = await PreviewAsync(admin, employee, "Vacation");
        ((string?)preview["date"], (string?)preview["timeZone"], (Guid?)preview["route"]!["id"]).ShouldBe(("2027-01-16", "America/Cancun", (Guid?)second));
        await ZoneAsync(identity.Database, "America/Mexico_City");

        // The manager of the manager, and a specific user who already decides an earlier level goes to HR (RN-201 (3)).
        preview = await PreviewAsync(admin, employee, "Overtime");
        Level(preview, 0).ShouldBe(("DirectManager", "DirectManager", (Guid?)boss, null, "Julia Jefa Directa"));
        Level(preview, 1).ShouldBe(("ManagerOfManager", "ManagerOfManager", (Guid?)bigBoss, null, "Mario Jefe Del Jefe"), "the name of the manager of the manager, not the one of level 1");
        Assumed(preview).ShouldBe([false, true]);
        preview["levels"]![1]!["configured"]!["when"]!.ToJsonString().ShouldBe("""{"minutes":{"gt":120}}""", "the fact with its unit, the comparator and the value");
        preview = await PreviewAsync(admin, employee, "OvertimeRatification");
        Level(preview, 1).ShouldBe(("SpecificUser", "HrOfScope", null, null, null), "the boss already decides level 1");
        ((Guid?)preview["levels"]![1]!["configured"]!["userId"]).ShouldBe(bossUser);

        // Every preview so far was read only: no version, closing, audit entry nor outbox message.
        (await EffectsAsync(identity.Database)).ShouldBe(before);

        // A specific user who decides no earlier level: the route of the employer names a member without an employee record, who keeps the level, with
        // their user and their name.
        await RouteAsync(identity.Database, "OvertimeRatification", employer,
            """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"SpecificUser","userId":"{user}","when":{"minutes":{"gt":60}}}]"""
                .Replace("{user}", specialistUser.ToString("D"), StringComparison.Ordinal), 1, "2027-01-01", null);
        before = await EffectsAsync(identity.Database);
        preview = await PreviewAsync(admin, employee, "OvertimeRatification");
        ((string?)preview["route"]!["scopeType"]).ShouldBe("Employer");
        Level(preview, 0).ShouldBe(("DirectManager", "DirectManager", (Guid?)boss, null, "Julia Jefa Directa"));
        Level(preview, 1).ShouldBe(("SpecificUser", "SpecificUser", null, (Guid?)specialistUser, "Nora Especialista"), "the specific user, with their user and their own name");

        // The reference of PunchCorrection resolves with Correction.employee_request_approver, as 19h; a kind without a route has none.
        Level(await PreviewAsync(admin, employee, "PunchCorrection"), 0).ShouldBe(("PolicyReference", "DirectManager", (Guid?)boss, null, "Julia Jefa Directa"));
        var none = await PreviewAsync(admin, employee, "Leave");
        (none["route"], none["levels"]!.AsArray().Count, none["escalation"]).ShouldBe((null, 0, null));
        ((bool?)none["potential"]).ShouldBe(true);
        Codes(none).ShouldBe(["RoutesNotProvisioned"], "no version in force is not an error of configuration; the tenant is not ready");

        // 400 without a kind; 404 for an id that is no worker here, of another tenant, the empty UUID, or out of the scope of HR; 403 for the worker.
        (await PunchReadTests.GetAsync(admin, $"/api/v1/employees/{employee}/approval-preview")).Status.ShouldBe(HttpStatusCode.BadRequest);
        (await PunchReadTests.GetAsync(admin, $"/api/v1/employees/{employee}/approval-preview?subjectKind=vacation")).Status.ShouldBe(HttpStatusCode.BadRequest);
        var foreignUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(foreignUser, TestDatabase.TenantB.Value);
        var foreign = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantB.Value, foreignUser);
        foreach (var id in new[] { Guid.CreateVersion7(), foreign, Guid.Empty })
        {
            (await PunchReadTests.GetAsync(admin, $"/api/v1/employees/{id}/approval-preview?subjectKind=Vacation")).Status.ShouldBe(HttpStatusCode.NotFound);
        }

        var site = await ReviewPunchTests.SiteAsync(identity.Database, employee);
        using var hrHere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", site);
        using var hrElsewhere = await PunchReadTests.PersonAsync(identity, api, "HrGeneralist", "WorkSite", await ReviewPunchTests.SiteAsync(identity.Database, bigBoss));
        (await PunchReadTests.GetAsync(hrHere, $"/api/v1/employees/{employee}/approval-preview?subjectKind=Vacation")).Status.ShouldBe(HttpStatusCode.OK);
        (await PunchReadTests.GetAsync(hrElsewhere, $"/api/v1/employees/{employee}/approval-preview?subjectKind=Vacation")).Status
            .ShouldBe(HttpStatusCode.NotFound, "out of the scope of HR the worker does not exist (SEC-028)");
        (await PunchReadTests.GetAsync(worker, $"/api/v1/employees/{employee}/approval-preview?subjectKind=Vacation")).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The preview only reads: all of the above left no version, entry of the audit log or message of the outbox.
        (await EffectsAsync(identity.Database)).ShouldBe(before);
    }

    [Fact]
    public async Task SUPUESTO_271_a_manager_without_an_adscription_in_force_today_ends_the_chain_of_the_preview_and_the_valid_control_reaches_the_one_above()
    {
        // The preview reads the chain now with GetDirectManagerAsync (SUPUESTO 271): M's adscription ended before today in Mexico City (data the API does not
        // leave, with M→G still open), so nobody above M is accredited and ManagerOfManager would be HR; the control of the same shape reaches G.
        var clock = new FieldEncryptionTests.MutableClock(LateOnThe15th);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        var (ana, _) = await WorkerAsync(identity, api);
        var (bruno, _) = await WorkerAsync(identity, api);
        var (_, anaBoss, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, ana);
        var (_, brunoBoss, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, bruno);
        var anaTop = await TopAsync(identity, anaBoss);
        var brunoTop = await TopAsync(identity, brunoBoss);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        await RouteAsync(identity.Database, "Overtime", null, """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"ManagerOfManager","when":{"minutes":{"gt":120}}}]""", 1, "2027-01-01", null);

        // 23:30 of the 15th in Mexico City: Ana's manager ended on the 15th (exclusive), Bruno's on the 16th.
        await ExecuteAsync(identity.Database, $"UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-15' WHERE EmployeeId = '{anaBoss:D}' AND ValidTo IS NULL;");
        await ExecuteAsync(identity.Database, $"UPDATE org.EmployeeAssignment SET ValidTo = '2027-01-16' WHERE EmployeeId = '{brunoBoss:D}' AND ValidTo IS NULL;");

        var anaPreview = await PreviewAsync(admin, ana, "Overtime");
        (Level(anaPreview, 0).Kind, Level(anaPreview, 0).Employee).ShouldBe(("DirectManager", (Guid?)anaBoss), "Ana is placed: her manager is read");
        (Level(anaPreview, 1).Configured, Level(anaPreview, 1).Kind, Level(anaPreview, 1).Employee).ShouldBe(("ManagerOfManager", "HrOfScope", (Guid?)null));
        anaTop.ShouldNotBe(brunoTop);

        var brunoPreview = await PreviewAsync(admin, bruno, "Overtime");
        (Level(brunoPreview, 1).Configured, Level(brunoPreview, 1).Kind, Level(brunoPreview, 1).Employee).ShouldBe(("ManagerOfManager", "ManagerOfManager", (Guid?)brunoTop));
    }

    // A person hired and named direct manager of the manager given from 2026.
    private static async Task<Guid> TopAsync(IdentityServer identity, Guid manager)
    {
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TestDatabase.TenantA.Value);
        var top = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantA.Value, user);
        await ExecuteAsync(identity.Database, $"INSERT INTO org.ManagerAssignment (Id, TenantId, EmployeeId, ManagerEmployeeId, ValidFrom) VALUES (NEWID(), @tenant, '{manager}', '{top}', '2026-01-01');");
        return top;
    }

    [Fact]
    public async Task PA_F2_004_54_a_new_version_starts_tomorrow_in_the_zone_of_the_tenant_and_without_one_nothing_is_written()
    {
        var clock = new FieldEncryptionTests.MutableClock(LateOnThe15th);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        // The seeded routes of the tenant (since part 4h-2b-3b a version 1 of the tenant is the seed's, ApprovalRoutesNotProvisioned): a new version of them.
        await RouteAsync(identity.Database, "Vacation", null, """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]""", 1, "2027-01-01", null);
        await RouteAsync(identity.Database, "Justification", null, """[{"level":1,"assignee":"DirectManager"}]""", 1, "2027-01-01", null);

        // In Mexico City it is still the 15th, so the 15th is not a first day and the 16th is, though the 16th has started in UTC and in Cancún.
        (await NextAsync(admin, "Vacation", "2027-01-15")).ShouldBe(HttpStatusCode.BadRequest, "today in the tenant");
        (await NextAsync(admin, "Vacation", "2027-01-16")).ShouldBe(HttpStatusCode.OK, "tomorrow in the tenant");

        // In Cancún the 16th is today; the 17th is tomorrow.
        await ZoneAsync(identity.Database, "America/Cancun");
        (await NextAsync(admin, "Justification", "2027-01-16")).ShouldBe(HttpStatusCode.BadRequest);
        (await NextAsync(admin, "Justification", "2027-01-17")).ShouldBe(HttpStatusCode.OK);

        // Two versions of one route at once: the lock of the series lets one through; the other one meets its new version (409), never a 500.
        var (_, list) = await PunchReadTests.GetAsync(admin, "/api/v1/approval-routes?subjectKind=Justification");
        var route = list["items"]!.AsArray()[^1]!;
        var body = new JsonObject
        {
            ["validFrom"] = "2027-02-01",
            ["levels"] = new JsonArray(new JsonObject { ["level"] = 1, ["assignee"] = "DirectManager" }),
            ["escalation"] = new JsonObject { ["mode"] = "Escalation", ["window"] = "PT24H", ["clock"] = "Business", ["destinations"] = new JsonArray("HrOfScope") },
        };
        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => PutAsync(admin, (string)route["id"]!, body, (string)route["etag"]!)));
        both.Order().ToArray().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict], "the second one finds the version of the first one as the last (409)");
    }

    [Fact]
    public async Task PA_F2_004_57_without_a_valid_zone_of_the_tenant_a_write_or_a_preview_is_a_500_without_effects_and_a_worker_out_of_scope_is_still_a_404()
    {
        var clock = new FieldEncryptionTests.MutableClock(LateOnThe15th);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        var (employee, _) = await WorkerAsync(identity, api);
        var foreignUser = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(foreignUser, TestDatabase.TenantB.Value);
        var foreign = await ApiServer.HireAsync(identity.Database, TestDatabase.TenantB.Value, foreignUser);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");

        // A version in force, as the seed writes it, that a PUT would close.
        await RouteAsync(identity.Database, "Vacation", null, """[{"level":1,"assignee":"DirectManager"}]""", 1, "2027-01-01", null);
        var (_, list) = await PunchReadTests.GetAsync(admin, "/api/v1/approval-routes?subjectKind=Vacation");
        var route = list["items"]![0]!;
        var next = new JsonObject
        {
            ["validFrom"] = "2027-02-01",
            ["levels"] = new JsonArray(new JsonObject { ["level"] = 1, ["assignee"] = "DirectManager" }),
            ["escalation"] = new JsonObject { ["mode"] = "Escalation", ["window"] = "PT24H", ["clock"] = "Business", ["destinations"] = new JsonArray("HrOfScope") },
        };
        var before = await EffectsAsync(identity.Database);

        // Absent (no row of the tenant), empty, a fixed offset, a zone that is not of Mexico and one that does not exist.
        foreach (var zone in new string?[] { null, string.Empty, "Etc/GMT+6", "America/Chicago", "Mars/Olympus" })
        {
            await ZoneAsync(identity.Database, zone);
            var label = zone ?? "(sin fila)";
            ShouldBeInternalError(await SendAsync(admin, HttpMethod.Post, "/api/v1/approval-routes", Draft("Overtime", "2027-03-01"), etag: null), label);
            ShouldBeInternalError(await SendAsync(admin, HttpMethod.Put, $"/api/v1/approval-routes/{route["id"]}", next, (string)route["etag"]!), label);
            ShouldBeInternalError(await SendAsync(admin, HttpMethod.Get, $"/api/v1/employees/{employee}/approval-preview?subjectKind=Vacation", body: null, etag: null), label);

            // The scope is checked before the zone is read: a worker that does not exist for the caller is a 404, never a 500 that reveals it.
            foreach (var id in new[] { Guid.CreateVersion7(), foreign })
            {
                (await PunchReadTests.GetAsync(admin, $"/api/v1/employees/{id}/approval-preview?subjectKind=Vacation")).Status.ShouldBe(HttpStatusCode.NotFound, label);
            }
        }

        // No new version, the one in force not closed, no entry of the audit log and no message of the outbox.
        (await EffectsAsync(identity.Database)).ShouldBe(before);
    }

    // A zone of the tenant; null takes its row away (the column is NOT NULL, so an absent zone is a tenant without a row) and the next zone puts it back.
    [Fact]
    public async Task RN_201_require_distinct_approvers_of_the_tenant_decides_whether_the_approver_of_an_earlier_level_keeps_a_later_one()
    {
        // BLK-F2-004 part 4i-2b: the preview reads Approval.require_distinct_approvers of the worker today from Organization.Contracts (RN-220).
        var clock = new FieldEncryptionTests.MutableClock(LateOnThe15th);
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(clock)));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        var (employee, _) = await WorkerAsync(identity, api);
        var (bossUser, boss, _) = await ApprovalDecisionTests.ManagerAsync(identity, api, employee);
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        await RouteAsync(identity.Database, "OvertimeRatification", null,
            """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"SpecificUser","userId":"{user}","when":{"minutes":{"gt":60}}}]"""
                .Replace("{user}", bossUser.ToString("D"), StringComparison.Ordinal), 1, "2027-01-01", null);

        // Control, with the default of the catalogue (true): the boss already decides level 1, so the specific user who is the boss passes level 2 to HR.
        var preview = await PreviewAsync(admin, employee, "OvertimeRatification");
        Who(preview, 0).ShouldBe(("DirectManager", "DirectManager", (Guid?)boss, null));
        Who(preview, 1).ShouldBe(("SpecificUser", "HrOfScope", null, null));
        Codes(preview).ShouldNotContain("DistinctApproversProvisional", "the value is the one of the worker, the default of the catalogue");

        // False for the tenant from the 1st: the same person keeps both levels. A value that starts tomorrow would not apply yet (RN-222).
        await ExecuteAsync(identity.Database, """
            INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ValidTo, ChangeReason, CreatedByUserId)
            VALUES (NEWID(), @tenant, 'Approval', 'require_distinct_approvers', N'false', 'Tenant', NULL, '2027-01-01', NULL, N'Prueba', NEWID());
            """);
        preview = await PreviewAsync(admin, employee, "OvertimeRatification");
        Who(preview, 0).ShouldBe(("DirectManager", "DirectManager", (Guid?)boss, null));
        Who(preview, 1).ShouldBe(("SpecificUser", "SpecificUser", (Guid?)boss, (Guid?)bossUser));
        Codes(preview).ShouldNotContain("DistinctApproversProvisional");

        // Without a placement today (review 5097135311): the labour relation ended on the 10th, so Organization does not place the worker
        // (PolicyPlacements.LoadAsync needs a relation and an adscription in force) and the value of the worker is unknown. The adscription stays, so the
        // direct manager still resolves through it (GetDirectManagerAsync) and the boss still decides level 1: only then does the strictest reading, true
        // (RN-201 (3)), show, passing level 2 to HR even with the false of the tenant, and the preview says it is provisional (SUPUESTO 207).
        await ExecuteAsync(identity.Database, $"UPDATE org.Employment SET TerminationDate = '2027-01-10', TerminationReasonCode = 'Resignation' WHERE EmployeeId = '{employee:D}';");
        preview = await PreviewAsync(admin, employee, "OvertimeRatification");
        Who(preview, 0).ShouldBe(("DirectManager", "DirectManager", (Guid?)boss, null), "the boss still decides level 1");
        Who(preview, 1).ShouldBe(("SpecificUser", "HrOfScope", null, null));
        Codes(preview).ShouldContain("DistinctApproversProvisional");

        static (string?, string?, Guid?, Guid?) Who(JsonObject preview, int index)
        {
            var (configured, kind, employee, user, _) = Level(preview, index);
            return (configured, kind, employee, user);
        }
    }

    private static async Task ZoneAsync(TestDatabase database, string? zone)
    {
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var command = connection.CreateCommand();
            command.CommandText = zone is null ? "DELETE FROM plat.Tenant WHERE Id = @id;" : "UPDATE plat.Tenant SET DefaultTimeZone = @zone WHERE Id = @id;";
            command.Parameters.AddWithValue("@id", TestDatabase.TenantA.Value);
            command.Parameters.AddWithValue("@zone", (object?)zone ?? DBNull.Value);
            if (await command.ExecuteNonQueryAsync(Token) == 1 || zone is null)
            {
                return;
            }
        }

        await TestDatabase.AddTenantAsync(database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await ZoneAsync(database, zone);
    }

    // What a write leaves: the versions and how many are closed, the entries of the audit log and the messages of the outbox of the tenant.
    private static async Task<(int Versions, int Closed, int Audit, int Outbox)> EffectsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM req.ApprovalRoute), (SELECT COUNT(*) FROM req.ApprovalRoute WHERE ValidTo IS NOT NULL),
                   (SELECT COUNT(*) FROM compl.AuditEntry), (SELECT COUNT(*) FROM outbox.OutboxMessage WHERE TenantId = @tenant);
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue();
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
    }

    private static bool[] Assumed(JsonObject preview) => [.. preview["levels"]!.AsArray().Select(static level => (bool)level!["assumedToApply"]!)];

    private static string?[] Codes(JsonObject preview) => [.. preview["assumptions"]!.AsArray().Select(static assumption => (string?)assumption!["code"])];

    private static void ShouldBeInternalError((HttpStatusCode Status, string? MediaType, JsonObject Body) response, string label) =>
        (response.Status, response.MediaType, (string?)response.Body["code"]).ShouldBe((HttpStatusCode.InternalServerError, "application/problem+json", "InternalError"), label);

    private static async Task<(HttpStatusCode Status, string? MediaType, JsonObject Body)> SendAsync(HttpClient client, HttpMethod method, string path, JsonObject? body, string? etag)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        }

        if (method == HttpMethod.Post)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, response.Content.Headers.ContentType?.MediaType, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }

    private static async Task ExecuteAsync(TestDatabase database, string text)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task<Guid> RouteAsync(TestDatabase database, string kind, Guid? employer, string levels, int version, string from, string? to)
    {
        var id = Guid.CreateVersion7();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, ScopeId, LevelsJson, EscalationJson, Version, ValidFrom, ValidTo)
            VALUES (@id, @tenant, @kind, @scope, @scopeId, @levels, @escalation, @version, @from, @to);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@scope", employer is null ? "Tenant" : "Employer");
        command.Parameters.AddWithValue("@scopeId", (object?)employer ?? DBNull.Value);
        command.Parameters.AddWithValue("@levels", levels);
        command.Parameters.AddWithValue("@escalation", Hr48);
        command.Parameters.AddWithValue("@version", version);
        command.Parameters.AddWithValue("@from", DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@to", to is null ? DBNull.Value : DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture));
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return id;
    }

    private static async Task<JsonObject> PreviewAsync(HttpClient client, Guid employee, string kind)
    {
        var (status, body) = await PunchReadTests.GetAsync(client, $"/api/v1/employees/{employee}/approval-preview?subjectKind={kind}");
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        ((Guid?)body["employeeId"], (string?)body["subjectKind"]).ShouldBe((employee, kind));
        return body;
    }

    private static (string? Configured, string? Kind, Guid? Employee, Guid? User, string? Name) Level(JsonObject preview, int index)
    {
        var level = preview["levels"]![index]!;
        var approver = level["approver"]!;
        return ((string?)level["configured"]!["assignee"], (string?)approver["kind"], (Guid?)approver["employeeId"], (Guid?)approver["userId"], (string?)approver["displayName"]);
    }

    private static JsonObject Draft(string kind, string validFrom) => new()
    {
        ["subjectKind"] = kind,
        ["scopeType"] = "Tenant",
        ["validFrom"] = validFrom,
        ["levels"] = new JsonArray(new JsonObject { ["level"] = 1, ["assignee"] = "DirectManager" }),
        ["escalation"] = new JsonObject { ["mode"] = "Escalation", ["window"] = "PT48H", ["clock"] = "Business", ["destinations"] = new JsonArray("HrOfScope") },
    };

    // The next version of the last version of the route of the tenant of a kind, with its etag.
    private static async Task<HttpStatusCode> NextAsync(HttpClient client, string kind, string validFrom)
    {
        var (_, list) = await PunchReadTests.GetAsync(client, $"/api/v1/approval-routes?subjectKind={kind}&scopeType=Tenant");
        var last = list["items"]!.AsArray()[^1]!;
        var body = new JsonObject
        {
            ["validFrom"] = validFrom,
            ["levels"] = last["levels"]!.DeepClone(),
            ["escalation"] = new JsonObject { ["mode"] = "Escalation", ["window"] = "PT24H", ["clock"] = "Business", ["destinations"] = new JsonArray("HrOfScope") },
        };
        return await PutAsync(client, (string)last["id"]!, body, (string)last["etag"]!);
    }

    private static async Task<HttpStatusCode> PutAsync(HttpClient client, string id, JsonObject body, string etag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri($"/api/v1/approval-routes/{id}", UriKind.Relative))
        {
            Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        using var response = await client.SendAsync(request, Token);
        return response.StatusCode;
    }
}
