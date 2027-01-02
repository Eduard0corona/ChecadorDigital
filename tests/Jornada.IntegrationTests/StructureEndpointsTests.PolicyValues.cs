using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Outbox;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The values of the policies through the API (BLK-F1-005 part 5d-1; RF-ADM-012, RN-221, RN-222, 07 <c>GET /policies</c> and
/// <c>PUT /policies/{policy}/{key}</c>): a value per key, level and target from a day, its history never rewritten, the legal checks of its kind, the
/// scope of whoever reads the values of a worker, the audit log and the event of each new value.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const string Policies = "/api/v1/policies";

    private protected const string Grace = Policies + "/Attendance/grace_in_minutes";
}

public sealed partial class StructureEndpointsPolicyValuesTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_012_an_administrator_versions_a_value_of_a_key_at_a_level_and_its_history_is_never_rewritten()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var tiendas = await PolicyGroupIdAsync(admin, "Tiendas", 10);

        // The shape: a level, its target, a first day, a value and the reason; the value of the kind of the key.
        var (invalid, problem, _) = await SendAsync(admin, HttpMethod.Put, Grace, new JsonObject { ["validFrom"] = "01/10/2026" });
        invalid.ShouldBe(HttpStatusCode.BadRequest);
        problem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["scopeType", "validFrom", "changeReason", "value"], ignoreOrder: true);
        (await SendAsync(admin, HttpMethod.Put, Grace, new JsonObject { ["scopeType"] = "Tenant", ["scopeId"] = tiendas })).Body["errors"]!.AsObject()
            .Select(static error => error.Key).ShouldContain("scopeId", "the level of the whole organization has no target");
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", null, "2026-10-01", "diez"))).Body["errors"]!.AsObject()
            .Select(static error => error.Key).ShouldBe(["scopeId", "value"], ignoreOrder: true);

        // What does not exist is 404: a key outside the catalogue, a policy that is not one, a target of the level that is not of the tenant.
        (await SendAsync(admin, HttpMethod.Put, $"{Policies}/Attendance/no_such_key", Value("Tenant", null, "2026-10-01", 10))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, $"{Policies}/Payroll/grace_in_minutes", Value("Tenant", null, "2026-10-01", 10))).Status.ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", Guid.CreateVersion7().ToString(), "2026-10-01", 10))).Status
            .ShouldBe(HttpStatusCode.NotFound);
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("Team", tiendas, "2026-10-01", 10))).Status.ShouldBe(HttpStatusCode.NotFound, "a group is no team");

        // The administrator writes the values (Policy.Configure); human resources do not.
        (await SendAsync(hr, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2026-10-01", 10))).Status.ShouldBe(HttpStatusCode.Forbidden);
        var (saved, first, firstTag) = await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2026-10-01", 10, "Tolerancia de tiendas"));
        saved.ShouldBe(HttpStatusCode.OK, first.ToJsonString());
        firstTag.ShouldBe((string?)first["etag"]);
        ((string?)first["policy"]).ShouldBe("Attendance");
        ((string?)first["key"]).ShouldBe("grace_in_minutes");
        ((string?)first["scopeType"]).ShouldBe("PolicyGroup");
        ((string?)first["scopeId"]).ShouldBe(tiendas);
        ((int)first["value"]!).ShouldBe(10);
        ((string?)first["validFrom"]).ShouldBe("2026-10-01");
        first["validTo"].ShouldBeNull();
        ((string?)first["changeReason"]).ShouldBe("Tolerancia de tiendas");
        ((bool)first["legalWarningAccepted"]!).ShouldBeFalse();

        // The first value of a series takes no If-Match: there is nothing to have read, so a tag names nothing (412).
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("Tenant", null, "2026-01-01", 5), firstTag)).Status.ShouldBe(HttpStatusCode.PreconditionFailed);
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("Tenant", null, "2026-01-01", 5))).Status.ShouldBe(HttpStatusCode.OK, "another level is another series");

        // The same value sent again (a retry after a lost answer) changes nothing and answers the value it made, without If-Match.
        var (repeated, again, againTag) = await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2026-10-01", 10, "Tolerancia de tiendas"));
        repeated.ShouldBe(HttpStatusCode.OK, again.ToJsonString());
        ((string?)again["id"]).ShouldBe((string?)first["id"]);
        againTag.ShouldBe(firstTag);

        // A new value of the series needs the ETag of the last one (428 without it) and starts after it; the last one ends on its first day.
        var (required, missing, _) = await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2026-12-01", 15));
        required.ShouldBe((HttpStatusCode)428, missing.ToJsonString());
        ((string?)missing["code"]).ShouldBe("PreconditionRequired");
        var (changed, second, secondTag) = await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2026-12-01", 15), firstTag);
        changed.ShouldBe(HttpStatusCode.OK, second.ToJsonString());
        ((string?)second["validFrom"]).ShouldBe("2026-12-01");
        second["validTo"].ShouldBeNull();
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2027-01-01", 20), firstTag)).Status
            .ShouldBe(HttpStatusCode.PreconditionFailed, "the first value is no longer the last one");
        foreach (var day in new[] { "2026-11-01", "2026-12-01" })
        {
            (await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, day, 20), secondTag)).Body["code"]!.GetValue<string>()
                .ShouldBe("EffectiveDateConflict", $"{day}: history is never rewritten");
        }

        // The list: by policy, key and id, the history of each level; RH read it (Policy.View); with date, only the values in force that day.
        var (_, groupValues, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Attendance&key=grace_in_minutes&scopeType=PolicyGroup");
        ValuePeriods(groupValues).ShouldBe([(10, "2026-10-01", "2026-12-01"), (15, "2026-12-01", null)]);
        var (_, november, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?date=2026-11-15");
        Levels(november).ShouldBe([("PolicyGroup", 10), ("Tenant", 5)], ignoreOrder: true);
        var (_, december, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?date=2026-12-01");
        Levels(december).ShouldBe([("PolicyGroup", 15), ("Tenant", 5)], ignoreOrder: true);
        var (_, ofTheGroup, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?scopeId={tiendas}");
        ValuePeriods(ofTheGroup).Count.ShouldBe(2, "a target without its level is looked for at every level");
        (await SendAsync(hr, HttpMethod.Get, $"{Policies}?scopeId={Guid.CreateVersion7()}")).Status.ShouldBe(HttpStatusCode.NotFound);
        var (badFilters, filtersProblem, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Nope&scopeType=Planta&date=15/11/2026");
        badFilters.ShouldBe(HttpStatusCode.BadRequest);
        filtersProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["policy", "scopeType", "date"], ignoreOrder: true);
        (await SendAsync(hr, HttpMethod.Get, $"{Policies}?key=grace_in_minutes")).Body["errors"]!.AsObject().Select(static error => error.Key)
            .ShouldBe(["key"], "a key goes with its policy");

        var (_, page1, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Attendance&limit=2");
        page1["items"]!.AsArray().Count.ShouldBe(2);
        var cursor = Uri.EscapeDataString((string)page1["nextCursor"]!);
        var (_, page2, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Attendance&limit=2&cursor={cursor}");
        page2["items"]!.AsArray().Count.ShouldBe(1);
        page2["nextCursor"].ShouldBeNull();
        page1["items"]!.AsArray().Concat(page2["items"]!.AsArray()).Select(static item => ((string)item!["scopeType"]!, (string)item["validFrom"]!))
            .ShouldBe([("Tenant", "2026-01-01"), ("PolicyGroup", "2026-10-01"), ("PolicyGroup", "2026-12-01")], "by policy, key and first day, across pages");
        (await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Vacation&limit=2&cursor={cursor}")).Status.ShouldBe(HttpStatusCode.BadRequest);

        // The audit log: each new value, and the end of the one it closes; the reason only as whether it changed and its digest.
        var rows = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).Where(static row => row.EntityType == "PolicyValue").ToList();
        rows.Select(static row => (row.Action, row.ActorRole)).ShouldBe(
        [
            ("PolicyChanged", "TenantAdmin"),
            ("PolicyChanged", "TenantAdmin"),
            ("PolicyValueEnded", "TenantAdmin"),
            ("PolicyChanged", "TenantAdmin"),
        ]);
        rows[0].EntityId.ShouldBe((string)first["id"]!);
        rows[2].EntityId.ShouldBe((string)first["id"]!);
        rows[3].EntityId.ShouldBe((string)second["id"]!);
        var created = JsonNode.Parse(rows[0].ChangesJson!)!.AsArray();
        created.Select(static change => (string)change!["field"]!).ShouldBe(["policy", "key", "scopeType", "scopeId", "value", "validFrom", "changeReason"]);
        ((int)created.Single(static change => (string)change!["field"]! == "value")!["after"]!).ShouldBe(10);
        var reason = created.Single(static change => (string)change!["field"]! == "changeReason")!;
        reason["after"].ShouldBeNull();
        reason["digest"].ShouldNotBeNull();
        rows[0].ChangesJson!.ShouldNotContain("Tolerancia", Case.Insensitive, "free text never goes in clear");
        var ended = JsonNode.Parse(rows[2].ChangesJson!)!.AsArray().ShouldHaveSingleItem()!;
        ((string?)ended["field"]).ShouldBe("validTo");
        ended["before"].ShouldBeNull();
        ((string?)ended["after"]).ShouldBe("2026-12-01");

        // Each new value publishes the first day the effective policy of its level may change, by ids and enums only (rule 7).
        var events = await PolicyEventsAsync(identity.Database);
        events.Count.ShouldBe(3);
        var payload = JsonNode.Parse(events[0].PayloadJson)!;
        ((string?)payload["policyValueId"]).ShouldBe((string)first["id"]!);
        ((int)payload["policy"]!).ShouldBe(0, "Attendance");
        ((string?)payload["validFrom"]).ShouldBe("2026-10-01");
        ((int)payload["scopeType"]!).ShouldBe(4, "PolicyGroup");
        ((string?)payload["scopeId"]).ShouldBe(tiendas);
        events[0].TenantId.ShouldBe(TenantA);
    }

    [Fact]
    public async Task RF_ADM_012_the_values_of_a_worker_are_only_for_whoever_reaches_the_worker()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, centro) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, centro, kioskOnly: true));
        var bruno = await WorkerIdAsync(hr, Worker("E-002", alfa, centro, kioskOnly: true));
        var tiendas = await PolicyGroupIdAsync(admin, "Tiendas", 10);
        var cierre = await TeamIdAsync(admin, "Cierre de mes");
        (await SendAsync(hr, HttpMethod.Post, $"{Teams}/{cierre}/members", Member(bruno, "2026-09-01"))).Status.ShouldBe(HttpStatusCode.Created);

        (await SendAsync(admin, HttpMethod.Put, Grace, Value("Employee", ana, "2026-10-01", 0))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("Employee", bruno, "2026-10-01", 3))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2026-10-01", 10))).Status.ShouldBe(HttpStatusCode.OK);
        (await SendAsync(admin, HttpMethod.Put, Grace, Value("Employee", Guid.CreateVersion7().ToString(), "2026-10-01", 1))).Status
            .ShouldBe(HttpStatusCode.NotFound);

        // Whoever reads the whole tenant sees every value; human resources of one team see the values of the other levels and of their workers only.
        var (_, all, _) = await SendAsync(hr, HttpMethod.Get, Policies);
        Levels(all).ShouldBe([("Employee", 0), ("Employee", 3), ("PolicyGroup", 10)], ignoreOrder: true);
        using var scoped = await PersonAsync(identity, api, Roles.HrGeneralist, "Team", Guid.Parse(cierre));
        var (_, inScope, _) = await SendAsync(scoped, HttpMethod.Get, Policies);
        Levels(inScope).ShouldBe([("Employee", 3), ("PolicyGroup", 10)], ignoreOrder: true);
        var (_, ofBruno, _) = await SendAsync(scoped, HttpMethod.Get, $"{Policies}?scopeId={bruno}");
        Levels(ofBruno).ShouldBe([("Employee", 3)]);
        foreach (var filter in new[] { $"scopeType=Employee&scopeId={ana}", $"scopeId={ana}" })
        {
            (await SendAsync(scoped, HttpMethod.Get, $"{Policies}?{filter}")).Status
                .ShouldBe(HttpStatusCode.NotFound, $"{filter}: a worker out of the scope is as absent as one of another tenant (07 §2.2)");
        }

        // An administrator of one team writes the values of their workers and of no other level: those are of whoever administers the whole tenant.
        using var teamAdmin = await PersonAsync(identity, api, Roles.TenantAdmin, "Team", Guid.Parse(cierre));
        (await SendAsync(teamAdmin, HttpMethod.Put, Grace, Value("Employee", bruno, "2026-11-01", 4))).Status
            .ShouldBe((HttpStatusCode)428, "in scope: only the precondition is missing");
        (await SendAsync(teamAdmin, HttpMethod.Put, Grace, Value("Employee", ana, "2026-11-01", 4))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(teamAdmin, HttpMethod.Put, Grace, Value("PolicyGroup", tiendas, "2026-11-01", 4))).Status.ShouldBe(HttpStatusCode.Forbidden);
        (await SendAsync(teamAdmin, HttpMethod.Put, Grace, Value("Tenant", null, "2026-11-01", 4))).Status.ShouldBe(HttpStatusCode.Forbidden);

        // The value of a worker is theirs as an id in the audit log, never as a name.
        var entry = (await AuditLogRows.ReadEntriesAsync(identity.Database, TestDatabase.TenantA)).First(static row => row.Action == "PolicyChanged");
        var target = JsonNode.Parse(entry.ChangesJson!)!.AsArray().Single(static change => (string)change!["field"]! == "scopeId")!;
        ((string?)target["after"]).ShouldBe(ana);
    }

    [Fact]
    [Trait("TST", "TST-079")]
    public async Task RN_221_a_value_that_names_a_rule_or_improves_a_legal_parameter_is_checked_when_it_is_saved()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, _) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");

        // RN-071: not counting the early arrival needs the legal warning accepted, and the value keeps that it was; counting it needs nothing.
        var early = $"{Policies}/Attendance/early_arrival_counts";
        var (unwarned, warning, _) = await SendAsync(admin, HttpMethod.Put, early, Value("Tenant", null, "2026-10-01", false));
        unwarned.ShouldBe(HttpStatusCode.BadRequest);
        warning["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["acceptLegalWarning"]);
        var accepted = Value("Tenant", null, "2026-10-01", false);
        accepted["acceptLegalWarning"] = true;
        var (warned, withWarning, warnedTag) = await SendAsync(admin, HttpMethod.Put, early, accepted);
        warned.ShouldBe(HttpStatusCode.OK, withWarning.ToJsonString());
        ((bool)withWarning["legalWarningAccepted"]!).ShouldBeTrue();
        var counting = Value("Tenant", null, "2026-11-01", true);
        counting["acceptLegalWarning"] = true;
        var (_, counted, _) = await SendAsync(admin, HttpMethod.Put, early, counting, warnedTag);
        ((bool)counted["legalWarningAccepted"]!).ShouldBeFalse("a value without a warning accepts none");

        // Verification.rule_id names a rule of the tenant that exists and is active.
        var ruleKey = $"{Policies}/Verification/rule_id";
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-10-01", "planta"))).Body["errors"]!.AsObject().Select(static error => error.Key)
            .ShouldBe(["value"]);
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-10-01", Guid.CreateVersion7().ToString()))).Status.ShouldBe(HttpStatusCode.NotFound);
        var rule = await VerificationRuleIdAsync(admin);
        var (assigned, assignment, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-10-01", rule));
        assigned.ShouldBe(HttpStatusCode.OK, assignment.ToJsonString());
        ((string?)assignment["value"]).ShouldBe(rule);
        await DeactivateRuleAsync(identity.Database, rule);
        var (inactive, inactiveProblem, _) = await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Employer", alfa, "2026-10-01", rule));
        inactive.ShouldBe(HttpStatusCode.BadRequest);
        inactiveProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["value"]);

        // RN-221 by the legal version in force on the first day of the value: 44 hours improve the 48 of 2026 and worsen the 40 of 2030.
        var weekly = $"{Policies}/Attendance/weekly_max_ordinary_hours";
        (await SendAsync(admin, HttpMethod.Put, weekly, Value("Tenant", null, "2026-06-15", 44))).Status.ShouldBe(HttpStatusCode.OK);
        var (worse, worseProblem, _) = await SendAsync(admin, HttpMethod.Put, weekly, Value("Employer", alfa, "2030-06-15", 44));
        worse.ShouldBe(HttpStatusCode.UnprocessableEntity, worseProblem.ToJsonString());
        ((string?)worseProblem["code"]).ShouldBe("LegalMinimumViolation");
        foreach (var nonsense in new JsonNode?[] { 0, -5, 0.001 })
        {
            // Lower than the law and still no weekly maximum: the domain of the key comes before the comparison (MINOR of #140).
            var (shape, shapeProblem, _) = await SendAsync(admin, HttpMethod.Put, weekly, Value("Employer", alfa, "2026-06-15", nonsense));
            shape.ShouldBe(HttpStatusCode.BadRequest, shapeProblem.ToJsonString());
            shapeProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["value"]);
        }

        var vacation = $"{Policies}/Vacation/vacation_days_by_seniority";
        var table = JsonNode.Parse("""{"1":10,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":5,"addDays":2}}""");
        var (fewer, fewerProblem, _) = await SendAsync(admin, HttpMethod.Put, vacation, Value("Tenant", null, "2026-10-01", table));
        fewer.ShouldBe(HttpStatusCode.UnprocessableEntity, fewerProblem.ToJsonString());
        ((string?)fewerProblem["code"]).ShouldBe("LegalMinimumViolation");

        // Before the first legal version of the key (the weekly hours from 2026-01-01, the table of vacations from 2023-01-01) there is nothing to compare
        // with: 60 hours or a table that would stay open into the years with law are never accepted unchecked.
        foreach (var (path, draft) in new[]
        {
            (weekly, Value("Employer", alfa, "2025-12-31", 60)),
            (vacation, Value("Employer", alfa, "2022-12-31", JsonNode.Parse("""{"1":12,"2":14,"3":16,"4":18,"5":20,"6-10":22,"11-15":24,"16-20":26,"21-25":28,"26-30":30,"31-35":32,"thereafter":{"everyYears":5,"addDays":2}}"""))),
        })
        {
            var (beforeLaw, beforeLawProblem, _) = await SendAsync(admin, HttpMethod.Put, path, draft);
            beforeLaw.ShouldBe(HttpStatusCode.BadRequest, beforeLawProblem.ToJsonString());
            beforeLawProblem["errors"]!.AsObject().Select(static error => error.Key).ShouldBe(["validFrom"], path);
        }

        (await PolicyEventsAsync(identity.Database)).Count.ShouldBe(4, "a refused value publishes nothing");
    }

    [Fact]
    public async Task A_value_of_a_policy_is_content_immutable_only_its_end_changes_and_it_is_never_deleted()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        using var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (saved, value, _) = await SendAsync(admin, HttpMethod.Put, Grace, Value("Tenant", null, "2026-10-01", 10));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        // The application only moves the end of a value (a new one closes the last): no permission on another column and none to delete.
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE org.PolicyValue SET ValidTo = '2027-01-01';")).ShouldBe(1, "closing a value");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE org.PolicyValue SET ValueJson = N'99';")))
                .Number.ShouldBe(230, "no permission on a column outside the list");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM org.PolicyValue;"))).Number.ShouldBe(229);
        }

        // Content-immutable (06 §5.1): not even the owner of the database rewrites the history of a value (RN-222); only its end moves.
        foreach (var change in new[]
        {
            "ValueJson = N'99'", "ValidFrom = '2026-01-01'", "[Key] = 'tolerance_in_minutes'", "Policy = 'Overtime'",
            $"ScopeType = 'Team', ScopeId = '{Guid.CreateVersion7()}'", "ChangeReason = N'Otro motivo'", $"LegalWarningAcceptedByUserId = '{Guid.CreateVersion7()}'",
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE org.PolicyValue SET {change};"))).Number.ShouldBe(51001, change);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE org.PolicyValue SET ValidTo = '2027-02-01';")).ShouldBe(1);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ValueJson FROM org.PolicyValue;";
        (await command.ExecuteScalarAsync(Token)).ShouldBe("10");
    }

    [Fact]
    public async Task SEC_024_writing_a_value_of_a_policy_needs_an_authentication_of_the_last_ten_minutes_and_reading_it_does_not()
    {
        // 07 §2.2 asks for a recent authentication to change the rules of verification: a value of Verification.rule_id changes which one applies.
        var now = SystemClock.Instance.GetCurrentInstant();
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(now))));
        var user = await identity.CreateUserAsync();
        await identity.AddMembershipAsync(user, TenantA);
        await ApiServer.GrantAsync(identity.Database, TenantA, user, Roles.TenantAdmin.Code);
        using var browser = identity.CreateBrowser();
        var tokens = await IdentityServer.SignInAndGetTokensAsync(browser, IdentityServer.Mobile(), user, new Dictionary<string, string?> { ["tenant_hint"] = TenantA.ToString() });
        using var fresh = api.CreateClient(tokens.AccessToken!);
        var rule = await VerificationRuleIdAsync(fresh);
        var (saved, value, etag) = await SendAsync(fresh, HttpMethod.Put, $"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-10-01", rule));
        saved.ShouldBe(HttpStatusCode.OK, value.ToJsonString());

        await using var later = await ApiServer.StartAsync(identity, services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FixedClock(now + Duration.FromMinutes(11)))));
        using var stale = later.CreateClient(tokens.AccessToken!);
        foreach (var (path, draft, tag) in new[]
        {
            ($"{Policies}/Verification/rule_id", Value("Tenant", null, "2026-11-01", rule, "Otra regla"), etag),
            (Grace, Value("Tenant", null, "2026-11-01", 5), null),
        })
        {
            var (refused, problem, _) = await SendAsync(stale, HttpMethod.Put, path, draft, tag);
            refused.ShouldBe(HttpStatusCode.Unauthorized, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("ReauthenticationRequired");
        }

        (await SendAsync(stale, HttpMethod.Get, Policies)).Status.ShouldBe(HttpStatusCode.OK);
        (await PolicyEventsAsync(identity.Database)).Count.ShouldBe(1, "a refused change saves nothing");
    }
}

public abstract partial class StructureEndpointsTests
{
    private protected static JsonObject Value(string scopeType, string? scopeId, string validFrom, JsonNode? value, string reason = "Acuerdo con el comité")
    {
        var draft = new JsonObject { ["scopeType"] = scopeType, ["validFrom"] = validFrom, ["value"] = value, ["changeReason"] = reason };
        if (scopeId is not null)
        {
            draft["scopeId"] = scopeId;
        }

        return draft;
    }

    /// <summary>The values of a page as their number, first day and first day out.</summary>
    private protected static List<(int Value, string From, string? To)> ValuePeriods(JsonObject page) =>
        [.. page["items"]!.AsArray().Select(static item => ((int)item!["value"]!, (string)item["validFrom"]!, (string?)item["validTo"]))];

    /// <summary>The values of a page as their level and number.</summary>
    private protected static List<(string Level, int Value)> Levels(JsonObject page) =>
        [.. page["items"]!.AsArray().Select(static item => ((string)item!["scopeType"]!, (int)item["value"]!))];

    private protected static async Task<string> VerificationRuleIdAsync(HttpClient admin)
    {
        var draft = new JsonObject
        {
            ["name"] = "Planta",
            ["expression"] = JsonNode.Parse("""
                {"byWorkMode":{
                  "OnSite":{"allowedChannels":["Kiosk"],"default":{"allOf":[]}},
                  "Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},
                  "Field":{"allowedChannels":["App"],"default":{"allOf":[]}}}}
                """),
        };
        var (status, rule, _) = await SendAsync(admin, HttpMethod.Post, "/api/v1/verification-rules", draft);
        status.ShouldBe(HttpStatusCode.Created, rule.ToJsonString());
        return (string)rule["id"]!;
    }

    /// <summary>5b does not deactivate a rule through the API yet: the test does it in the table.</summary>
    private protected static async Task DeactivateRuleAsync(TestDatabase database, string rule)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE org.VerificationRule SET Status = 'Inactive' WHERE Id = @id;";
        command.Parameters.AddWithValue("@id", Guid.Parse(rule));
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private protected static async Task<List<OutboxMessageRow>> PolicyEventsAsync(TestDatabase database)
    {
        var options = new DbContextOptionsBuilder<OutboxDbContext>().UseSqlServer(database.ConnectionString).Options;
        await using var context = new OutboxDbContext(options);
        return await context.Messages.AsNoTracking().Where(static message => message.Type == "PolicyChangedV1").OrderBy(static message => message.Id).ToListAsync(Token);
    }
}
