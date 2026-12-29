using System.Net;
using System.Text.Json.Nodes;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel.Authorization;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// What keeps the method alternative to the photo true after it is saved (BLK-F1-023 part 23f; D27, RF-VER-008 CA1; question 16): every check of an
/// assignment runs under the locks of the series and of the rules it names, and a rule that is the alternative of a worker, in force or future, keeps its
/// expression. An assignment and a change of its rule never both win, in any order and in parallel.
/// </summary>
public sealed partial class StructureEndpointsTests
{
    [Fact]
    public async Task RF_VER_008_CA1_a_rule_that_is_the_alternative_of_a_worker_keeps_its_expression_while_the_alternative_is_in_force_or_future()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, admin, ana, ruleKey, _) = await PhotoPlantAsync(identity, api);
        using var _ = hr;
        using var __ = admin;
        var (rule, ruleTag) = await RuleAsync(admin, "Oficina sin foto", OfficeWithoutPhoto);
        var (_, value, valueTag) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", rule));

        // Adding the photo, or any other change of its expression, would change the method of Ana without an assignment: 409, and the rule stays.
        var otherExpression = """{"allowedChannels":["Web"],"default":{"allOf":[{"anyOf":["WebIp","FreeLocation"]}]}}""";
        foreach (var expression in new[] { OfficeWithPhoto, otherExpression })
        {
            var (refused, problem, _) = await SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{rule}", RuleDraft("Oficina sin foto", expression), ruleTag);
            refused.ShouldBe(HttpStatusCode.Conflict, problem.ToJsonString());
            ((string?)problem["code"]).ShouldBe("RuleIsPhotoAlternative");
        }

        var (_, kept, _) = await SendAsync(admin, HttpMethod.Get, $"{VerificationRules}/{rule}");
        ((int)kept["version"]!).ShouldBe(1);

        // Its name may change.
        var (renamed, renamedRule, renamedTag) = await SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{rule}", RuleDraft("Oficina, alternativa", OfficeWithoutPhoto), ruleTag);
        renamed.ShouldBe(HttpStatusCode.OK, renamedRule.ToJsonString());

        // Once another alternative replaces it from a day already past, the first one is neither in force nor future: its rule may change again.
        var (second, _) = await RuleAsync(admin, "Oficina sin foto 2", OfficeWithoutPhoto);
        (await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-04-01", second), valueTag)).Status.ShouldBe(HttpStatusCode.OK);
        var (changed, changedRule, _) = await SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{rule}", RuleDraft("Oficina, alternativa", OfficeWithPhoto), renamedTag);
        changed.ShouldBe(HttpStatusCode.OK, changedRule.ToJsonString());
        ((string?)value["id"]).ShouldNotBeNull();
    }

    [Fact]
    public async Task RF_VER_008_CA1_an_assignment_and_a_change_of_its_rule_in_either_order_never_both_win()
    {
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, admin, ana, ruleKey, _) = await PhotoPlantAsync(identity, api);
        using var _ = hr;
        using var __ = admin;

        // The assignment first: the change that adds the photo is refused.
        var (first, firstTag) = await RuleAsync(admin, "Sin foto 1", OfficeWithoutPhoto);
        var (assigned, value, valueTag) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", first));
        assigned.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
        var (refused, conflict, _) = await SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{first}", RuleDraft("Sin foto 1", OfficeWithPhoto), firstTag);
        (refused, (string?)conflict["code"]).ShouldBe((HttpStatusCode.Conflict, "RuleIsPhotoAlternative"), conflict.ToJsonString());

        // The change first: the rule now asks for the photo, so it is no longer the alternative.
        var (second, secondTag) = await RuleAsync(admin, "Sin foto 2", OfficeWithoutPhoto);
        (await SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{second}", RuleDraft("Sin foto 2", OfficeWithPhoto), secondTag)).Status.ShouldBe(HttpStatusCode.OK);
        var (late, lateProblem, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-04-01", second), valueTag);
        late.ShouldBe(HttpStatusCode.BadRequest, lateProblem.ToJsonString());
        ((string?)lateProblem["errors"]!["value"]![0]).ShouldNotBeNull().ShouldContain("pide la foto de evidencia");
        await ShouldHoldNoAlternativeWithPhotoAsync(identity.Database, ana);
    }

    [Fact]
    public async Task RF_VER_008_CA1_the_assignment_checks_the_rule_as_it_is_once_it_holds_its_lock()
    {
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, admin, ana, ruleKey, _) = await PhotoPlantAsync(identity, api);
        using var _ = hr;
        using var __ = admin;
        var (rule, _) = await RuleAsync(admin, "Sin foto", OfficeWithoutPhoto);

        // Another transaction holds the lock of the rule; the assignment waits for it and, meanwhile, that transaction adds the photo to the rule.
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
        await HoldRuleLockAsync(connection, transaction, Guid.Parse(rule));
        var assignment = SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", rule));
        await WaitForAnApplockWaiterAsync(identity.Database);
        await using (var change = connection.CreateCommand())
        {
            change.Transaction = transaction;
            change.CommandText = "UPDATE org.VerificationRule SET ExpressionJson = @expression, Version = Version + 1 WHERE Id = @id;";
            change.Parameters.AddWithValue("@expression", RuleExpression(OfficeWithPhoto));
            change.Parameters.AddWithValue("@id", Guid.Parse(rule));
            (await change.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        }

        await transaction.CommitAsync(Token);

        // Checked after the lock: the rule asks for the photo, so nothing is saved.
        var (status, problem, _) = await assignment;
        status.ShouldBe(HttpStatusCode.BadRequest, problem.ToJsonString());
        ((string?)problem["errors"]!["value"]![0]).ShouldNotBeNull().ShouldContain("pide la foto de evidencia");
        await ShouldHoldNoAlternativeWithPhotoAsync(identity.Database, ana);
    }

    [Fact]
    public async Task RF_VER_008_CA1_the_change_of_a_rule_checks_the_alternatives_as_they_are_once_it_holds_its_lock()
    {
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, admin, ana, _, _) = await PhotoPlantAsync(identity, api);
        using var _ = hr;
        using var __ = admin;
        var (rule, ruleTag) = await RuleAsync(admin, "Sin foto", OfficeWithoutPhoto);

        // Another transaction holds the lock of the rule; the change waits for it and, meanwhile, that transaction makes the rule Ana's alternative.
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token);
        await HoldRuleLockAsync(connection, transaction, Guid.Parse(rule));
        var change = SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{rule}", RuleDraft("Sin foto", OfficeWithPhoto), ruleTag);
        await WaitForAnApplockWaiterAsync(identity.Database);
        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ChangeReason)
                VALUES (@id, @tenant, 'Verification', 'rule_id', @value, 'Employee', @employee, '2026-03-01', @reason);
                """;
            insert.Parameters.AddWithValue("@id", Guid.CreateVersion7());
            insert.Parameters.AddWithValue("@tenant", TenantA);
            insert.Parameters.AddWithValue("@value", $"\"{rule}\"");
            insert.Parameters.AddWithValue("@employee", Guid.Parse(ana));
            insert.Parameters.AddWithValue("@reason", CatalogueReason);
            await insert.ExecuteNonQueryAsync(Token);
        }

        await transaction.CommitAsync(Token);

        // Checked after the lock: the rule is now an alternative in force, so its expression stays.
        var (status, problem, _) = await change;
        (status, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "RuleIsPhotoAlternative"), problem.ToJsonString());
        await ShouldHoldNoAlternativeWithPhotoAsync(identity.Database, ana);
    }

    [Fact]
    public async Task RF_VER_008_CA1_the_assignment_is_refused_when_the_series_that_gives_the_rule_in_force_changes_while_it_waits()
    {
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, admin, ana, ruleKey, oficina) = await PhotoPlantAsync(identity, api);
        using var _ = hr;
        using var __ = admin;
        var (rule, _) = await RuleAsync(admin, "Sin foto", OfficeWithoutPhoto);
        var (siteRule, _) = await RuleAsync(admin, "Centro con foto", OfficeWithPhoto);

        // The assignment read the rule of the organization and waits for the lock of the alternative; meanwhile her work site gets a rule of its own.
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token))
        {
            await HoldRuleLockAsync(connection, transaction, Guid.Parse(rule));
            var assignment = SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", rule));
            await WaitForAnApplockWaiterAsync(identity.Database);
            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ChangeReason)
                    VALUES (@id, @tenant, 'Verification', 'rule_id', @value, 'WorkSite', @site, '2026-01-01', N'Regla del centro');
                    """;
                insert.Parameters.AddWithValue("@id", Guid.CreateVersion7());
                insert.Parameters.AddWithValue("@tenant", TenantA);
                insert.Parameters.AddWithValue("@value", $"\"{siteRule}\"");
                insert.Parameters.AddWithValue("@site", Guid.Parse(oficina));
                await insert.ExecuteNonQueryAsync(Token);
            }

            await transaction.CommitAsync(Token);

            // Not checked against a rule it did not lock: 409, nothing saved, and the client may send it again.
            var (status, problem, _) = await assignment;
            (status, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "PolicyValuesBusy"), problem.ToJsonString());
        }

        var (_, own, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Verification&key=rule_id&scopeType=Employee&scopeId={ana}");
        own["items"]!.AsArray().ShouldBeEmpty();
        var (retried, value, _) = await SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", rule));
        retried.ShouldBe(HttpStatusCode.OK, value.ToJsonString());
    }

    [Fact]
    public async Task RF_VER_008_CA1_the_assignment_waits_for_a_change_of_the_series_that_gives_the_rule_in_force_and_is_then_refused()
    {
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, admin, ana, ruleKey, _) = await PhotoPlantAsync(identity, api);
        using var _ = hr;
        using var __ = admin;
        var (rule, _) = await RuleAsync(admin, "Sin foto", OfficeWithoutPhoto);
        var (newRule, _) = await RuleAsync(admin, "Organización con foto, nueva", OfficeWithPhoto);

        // Another transaction holds the series of the organization, as a change of its value does, and gives it a new rule from 1-feb.
        await using var connection = await identity.Database.OpenAsync(TestDatabase.TenantA);
        await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Token))
        {
            await HoldLockAsync(connection, transaction, $"org.PolicyValue/{TenantA:N}/Verification.rule_id/Tenant/-");
            var assignment = SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, "2026-03-01", rule));
            await WaitForAnApplockWaiterAsync(identity.Database);
            await using (var change = connection.CreateCommand())
            {
                change.Transaction = transaction;
                change.CommandText = """
                    UPDATE org.PolicyValue SET ValidTo = '2026-02-01'
                    WHERE Policy = 'Verification' AND [Key] = 'rule_id' AND ScopeType = 'Tenant' AND ValidTo IS NULL;
                    INSERT INTO org.PolicyValue (Id, TenantId, Policy, [Key], ValueJson, ScopeType, ScopeId, ValidFrom, ChangeReason)
                    VALUES (@id, @tenant, 'Verification', 'rule_id', @value, 'Tenant', NULL, '2026-02-01', N'Regla nueva');
                    """;
                change.Parameters.AddWithValue("@id", Guid.CreateVersion7());
                change.Parameters.AddWithValue("@tenant", TenantA);
                change.Parameters.AddWithValue("@value", $"\"{newRule}\"");
                await change.ExecuteNonQueryAsync(Token);
            }

            await transaction.CommitAsync(Token);

            // The rule in force is no longer the one it read: 409, nothing saved.
            var (status, problem, _) = await assignment;
            (status, (string?)problem["code"]).ShouldBe((HttpStatusCode.Conflict, "PolicyValuesBusy"), problem.ToJsonString());
        }

        var (_, own, _) = await SendAsync(hr, HttpMethod.Get, $"{Policies}?policy=Verification&key=rule_id&scopeType=Employee&scopeId={ana}");
        own["items"]!.AsArray().ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_VER_008_CA1_assignments_and_changes_of_their_rules_in_parallel_never_leave_an_alternative_that_asks_for_the_photo()
    {
        await using var identity = await IdentityServer.StartAsync(sql, readCommittedSnapshot: true);
        await using var api = await ApiServer.StartAsync(identity);
        var (hr, admin, ana, ruleKey, _) = await PhotoPlantAsync(identity, api);
        using var _ = hr;
        using var __ = admin;
        string? valueTag = null;
        var outcomes = new List<string>();
        for (var round = 0; round < 20; round++)
        {
            var (rule, ruleTag) = await RuleAsync(admin, $"Sin foto {round}", OfficeWithoutPhoto);
            var from = new DateOnly(2026, 2, 1).AddDays(round).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            // The change, with fewer steps, tends to win when both leave together: it leaves up to 80 ms later in some rounds, so both orders happen.
            var assignment = SendAsync(hr, HttpMethod.Put, ruleKey, Alternative(ana, from, rule), valueTag);
            await Task.Delay(round % 5 * 20, Token);
            var change = SendAsync(admin, HttpMethod.Put, $"{VerificationRules}/{rule}", RuleDraft($"Sin foto {round}", OfficeWithPhoto), ruleTag);
            var ((assigned, value, tag), (changed, changedBody, _)) = (await assignment, await change);

            // One wins, the other is refused with its reason; never both, never a 5xx.
            var outcome = (assigned, changed) switch
            {
                (HttpStatusCode.OK, HttpStatusCode.Conflict) when (string?)changedBody["code"] == "RuleIsPhotoAlternative" => "assignment first",
                (HttpStatusCode.BadRequest, HttpStatusCode.OK) when value["errors"]?["value"] is not null => "change first",
                _ => null,
            };
            outcome.ShouldNotBeNull($"round {round}: {assigned} {value.ToJsonString()} / {changed} {changedBody.ToJsonString()}");
            outcomes.Add(outcome);
            if (assigned == HttpStatusCode.OK)
            {
                valueTag = tag;
            }

            await ShouldHoldNoAlternativeWithPhotoAsync(identity.Database, ana);
        }

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"assignment first: {outcomes.Count(static item => item == "assignment first")}, change first: {outcomes.Count(static item => item == "change first")}");
    }

    /// <summary>
    /// A plant where, from 1-jan-2026, the organization asks for the network of the office and the photo, and Ana works there since 5-jan; the clients of
    /// human resources and of the administrator, Ana, the route of the values of the rule and her work site.
    /// </summary>
    private static async Task<(HttpClient Hr, HttpClient Admin, string Ana, string RuleKey, string Office)> PhotoPlantAsync(IdentityServer identity, ApiServer api)
    {
        var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var admin = await PersonAsync(identity, api, Roles.TenantAdmin);
        var (alfa, oficina) = await StructureAsync(admin, "CPR990101AB1", "CDMX-01");
        var ana = await WorkerIdAsync(hr, Worker("E-001", alfa, oficina, kioskOnly: true));
        var ruleKey = $"{Policies}/Verification/rule_id";
        var (withPhoto, _) = await RuleAsync(admin, "Oficina con foto", OfficeWithPhoto);
        (await SendAsync(admin, HttpMethod.Put, ruleKey, Value("Tenant", null, "2026-01-01", withPhoto))).Status.ShouldBe(HttpStatusCode.OK);
        return (hr, admin, ana, ruleKey, oficina);
    }

    /// <summary>A rule with <paramref name="onSite"/> on site and the rest as the rule by default, with its ETag.</summary>
    private static async Task<(string Id, string Etag)> RuleAsync(HttpClient admin, string name, string onSite)
    {
        var (status, rule, etag) = await SendAsync(admin, HttpMethod.Post, VerificationRules, RuleDraft(name, onSite));
        status.ShouldBe(HttpStatusCode.Created, rule.ToJsonString());
        return ((string)rule["id"]!, etag.ShouldNotBeNull());
    }

    private static JsonObject RuleDraft(string name, string onSite) => new() { ["name"] = name, ["expression"] = JsonNode.Parse(RuleExpression(onSite)) };

    /// <summary>The expression of <see cref="ChannelRuleIdAsync"/>: <paramref name="onSite"/> on site, remote and in the field as the rule by default.</summary>
    private static string RuleExpression(string onSite) =>
        """{"byWorkMode":{"OnSite":""" + onSite
        + ""","Remote":{"allowedChannels":["Web","App"],"default":{"allOf":[]}},"Field":{"allowedChannels":["App"],"default":{"allOf":[{"anyOf":["FreeLocation"]}]}}}}""";

    /// <summary>Takes, in <paramref name="transaction"/>, the lock that an assignment and a change of the rule take.</summary>
    private static Task HoldRuleLockAsync(SqlConnection connection, SqlTransaction transaction, Guid rule) =>
        HoldLockAsync(connection, transaction, $"org.VerificationRule/{TenantA:N}/{rule:N}");

    /// <summary>Takes, in <paramref name="transaction"/>, the application lock <paramref name="resource"/>, as the API takes it.</summary>
    private static async Task HoldLockAsync(SqlConnection connection, SqlTransaction transaction, string resource)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            SELECT @result;
            """;
        command.Parameters.AddWithValue("@resource", resource);
        ((int)(await command.ExecuteScalarAsync(Token))!).ShouldBeGreaterThanOrEqualTo(0);
    }

    /// <summary>Waits until a request waits for an application lock of the database (at most five seconds, within the ten of the lock of the API).</summary>
    private static async Task WaitForAnApplockWaiterAsync(TestDatabase database)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.OpenAsync(Token);
        for (var attempt = 0; attempt < 100; attempt++)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT COUNT(*) FROM sys.dm_tran_locks
                WHERE resource_type = 'APPLICATION' AND request_status = 'WAIT' AND resource_database_id = DB_ID();
                """;
            if ((int)(await command.ExecuteScalarAsync(Token))! > 0)
            {
                return;
            }

            await Task.Delay(50, Token);
        }

        throw new TimeoutException("No request waited for the lock of the rule.");
    }

    /// <summary>Every value of the alternative of the worker without an end names a rule that asks for no photo, and there is one at most.</summary>
    private static async Task ShouldHoldNoAlternativeWithPhotoAsync(TestDatabase database, string employee)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var rules = new List<Guid>();
        await using (var values = connection.CreateCommand())
        {
            values.CommandText = """
                SELECT ValueJson FROM org.PolicyValue
                WHERE Policy = 'Verification' AND [Key] = 'rule_id' AND ScopeType = 'Employee' AND ScopeId = @employee AND ChangeReason = @reason AND ValidTo IS NULL;
                """;
            values.Parameters.AddWithValue("@employee", Guid.Parse(employee));
            values.Parameters.AddWithValue("@reason", CatalogueReason);
            await using var reader = await values.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                rules.Add(Guid.Parse(JsonNode.Parse(reader.GetString(0))!.GetValue<string>()));
            }
        }

        rules.Count.ShouldBeLessThanOrEqualTo(1);
        foreach (var rule in rules)
        {
            await using var expression = connection.CreateCommand();
            expression.CommandText = "SELECT ExpressionJson FROM org.VerificationRule WHERE Id = @id;";
            expression.Parameters.AddWithValue("@id", rule);
            var json = (string)(await expression.ExecuteScalarAsync(Token))!;
            json.ShouldNotContain("SelfieEvidence", Case.Sensitive);
            json.ShouldNotContain("FaceVerification", Case.Sensitive);
        }
    }
}
