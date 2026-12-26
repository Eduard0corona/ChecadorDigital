using System.Net;
using System.Text.Json.Nodes;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.PunchPipelineTests;

namespace Jornada.IntegrationTests;

/// <summary>
/// Whether the routes of approval of a tenant are ready (BLK-F2-004 part 4h-2b-3b; resolution of the owner on <c>PA-F2-004-58</c>): the readiness is read
/// from <c>req.ApprovalRoute</c> itself, every kind with a route of the scope <c>Tenant</c> in force on a date; <c>approval-preview</c> never seeds and
/// says when a tenant is not ready; the API refuses a version 1 of the scope <c>Tenant</c> that would leave days without a route before the seed; and the
/// hourly seed reports, without repairing it, a gap that already exists.
/// </summary>
public sealed class ApprovalRoutesReadinessTests(SqlServerFixture sql)
{
    // 05:30 UTC of 1 March 2026: still 28 February in Mexico City, the date of creation of the tenant in its zone.
    private static readonly DateTime CreatedAtUtc = new(2026, 3, 1, 5, 30, 0, DateTimeKind.Utc);

    private static readonly LocalDate CreatedOn = new(2026, 2, 28);

    private static readonly Guid Employer = Guid.Parse("0199c200-0000-7000-8000-000000000002");

    // 09:00 of 15 January 2027 in Mexico City: the first day of a new version is the 16th.
    private static readonly Instant Nine = Instant.FromUtc(2027, 1, 15, 15, 0);

    private static readonly RouteSubjectKind[] AllKinds = [.. RouteDefaults.All.Select(static route => route.Kind)];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_routes_are_ready_only_when_every_kind_has_its_route_of_the_tenant_and_the_seed_reports_a_gap_it_does_not_repair()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withOutbox: true, withPlatform: true, withRequests: true, configure: static services =>
        {
            services.AddLogging();
            services.AddMetrics();
            services.TryAddSingleton(TimeProvider.System);
            services.AddPlatformModule();
            services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema);
            services.AddScoped<ApprovalRouteCatalog>();
            services.AddScoped<TenantCalendar>();
            services.AddScoped<IApprovalRoutesReadiness, ApprovalRoutesReadiness>();
            services.AddUnusedHangfire();
        });
        await TenantAsync(database.ConnectionString, TestDatabase.TenantA);
        await TenantAsync(database.ConnectionString, TestDatabase.TenantB);

        // Nothing seeded: not ready on any day, every kind missing.
        (await CoverageAsync(database, TestDatabase.TenantA, CreatedOn)).Missing.ShouldBe(AllKinds);
        (await GapsAsync(database, TestDatabase.TenantA)).ShouldBeEmpty("no series of the tenant: pending, not a gap");

        // A route of vacations of the tenant written before this part, from 10 January 2027 (after the date of creation), and a route of an employer for
        // overtime: neither makes the tenant ready, and the route of the employer is no route of the tenant.
        var vacation = await RouteAsync(database.ConnectionString, TestDatabase.TenantA, "Vacation", null, "2027-01-10");
        await RouteAsync(database.ConnectionString, TestDatabase.TenantA, "Overtime", Employer, "2026-02-28");
        (await CoverageAsync(database, TestDatabase.TenantA, new LocalDate(2027, 1, 10))).Missing.ShouldBe(AllKinds.Where(static kind => kind != RouteSubjectKind.Vacation));

        // The seed inserts the eleven that are missing from the 28th and reports the gap of vacations, with only the kind; the route of vacations is not
        // rewritten, closed or completed with a version before it.
        var logger = new FakeLogger<SeedApprovalRoutesJob>();
        (await SeedAsync(database, TestDatabase.TenantA, logger)).ShouldBe(11);
        var gap = logger.Collector.GetSnapshot().Where(static record => record.Id.Id == 1916).ShouldHaveSingleItem();
        gap.Level.ShouldBe(LogLevel.Warning);
        gap.StructuredState!.Where(static pair => pair.Key != "{OriginalFormat}").Select(static pair => (pair.Key, pair.Value))
            .ShouldBe([("SubjectKind", (string?)"Vacation")], "only the kind (D26)");
        gap.Message.ShouldNotContain(TestDatabase.TenantA.Value.ToString());
        (await VacationRowsAsync(database, TestDatabase.TenantA)).ShouldBe([(vacation, 1, new DateOnly(2027, 1, 10), (DateOnly?)null)], "never repaired by the seed");
        (await GapsAsync(database, TestDatabase.TenantA)).ShouldBe([RouteSubjectKind.Vacation]);

        // Ready from the 10th; on the days of the gap, vacations is missing, and before the date of creation nothing is covered.
        (await CoverageAsync(database, TestDatabase.TenantA, new LocalDate(2027, 1, 10))).Ready.ShouldBeTrue();
        (await CoverageAsync(database, TestDatabase.TenantA, CreatedOn)).Missing.ShouldBe([RouteSubjectKind.Vacation]);
        (await CoverageAsync(database, TestDatabase.TenantA, new LocalDate(2027, 1, 9))).Missing.ShouldBe([RouteSubjectKind.Vacation]);
        (await CoverageAsync(database, TestDatabase.TenantA, CreatedOn.PlusDays(-1))).Missing.ShouldBe(AllKinds);

        // Every run reports it again, and inserts nothing.
        var again = new FakeLogger<SeedApprovalRoutesJob>();
        (await SeedAsync(database, TestDatabase.TenantA, again)).ShouldBe(0);
        again.Collector.GetSnapshot().Count(static record => record.Id.Id == 1916).ShouldBe(1);

        // B sees none of the routes of A: still not ready, no gap. Seeded, it is ready from its date of creation and the seed reports nothing.
        (await CoverageAsync(database, TestDatabase.TenantB, new LocalDate(2027, 1, 10))).Missing.ShouldBe(AllKinds);
        var quiet = new FakeLogger<SeedApprovalRoutesJob>();
        (await SeedAsync(database, TestDatabase.TenantB, quiet)).ShouldBe(12);
        quiet.Collector.GetSnapshot().ShouldNotContain(static record => record.Id.Id == 1916);
        (await CoverageAsync(database, TestDatabase.TenantB, CreatedOn)).Ready.ShouldBeTrue();
        (await GapsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty();

        // A series with a second version (the seeded version 1 closed and a version 2 from the 16th, as a PUT leaves it) is no gap: what counts is the
        // first version of the series, never the last one, and another run reports nothing.
        await CloseAsync(database.ConnectionString, TestDatabase.TenantB, "Justification", "2027-01-16");
        await RouteAsync(database.ConnectionString, TestDatabase.TenantB, "Justification", null, "2027-01-16", version: 2);
        (await GapsAsync(database, TestDatabase.TenantB)).ShouldBeEmpty("the version 1 of the series starts on the date of creation");
        (await CoverageAsync(database, TestDatabase.TenantB, new LocalDate(2027, 1, 16))).Ready.ShouldBeTrue();
        var versioned = new FakeLogger<SeedApprovalRoutesJob>();
        (await SeedAsync(database, TestDatabase.TenantB, versioned)).ShouldBe(0);
        versioned.Collector.GetSnapshot().ShouldNotContain(static record => record.Id.Id == 1916);
    }

    [Fact]
    public async Task Before_the_seed_the_preview_says_the_routes_are_not_ready_writes_nothing_and_the_api_refuses_a_version_1_of_the_tenant_that_would_leave_a_gap()
    {
        await using var identity = await IdentityServer.StartAsync(sql);
        await using var api = await ApiServer.StartAsync(identity, static services => services.Replace(ServiceDescriptor.Singleton<IClock>(new FieldEncryptionTests.MutableClock(Nine))));
        await TestDatabase.AddTenantAsync(identity.Database.ConnectionString, TestDatabase.TenantA.Value, "Tenant A");
        await CreatedAtAsync(identity.Database.ConnectionString, TestDatabase.TenantA);
        var (employee, _) = await WorkerAsync(identity, api);
        var employer = (Guid)(await RowAsync(identity.Database, "SELECT EmployerId FROM org.Employment WHERE EmployeeId = @id;", employee))["EmployerId"]!;
        using var admin = await PunchReadTests.PersonAsync(identity, api, "TenantAdmin", "Tenant");
        var before = await EffectsAsync(identity.Database);

        // Not provisioned: without a route the preview says so (and only that); it never seeds.
        var preview = await PreviewAsync(admin, employee, "Vacation");
        (preview["route"], preview["levels"]!.AsArray().Count).ShouldBe((null, 0));
        Codes(preview).ShouldBe(["RoutesNotProvisioned"]);
        ((string?)preview["assumptions"]![0]!["text"])!.ShouldContain("aprovisionamiento pendiente");
        (await EffectsAsync(identity.Database)).ShouldBe(before, "the preview neither seeds nor writes");

        // With a route of the employer, the route is shown, and still the tenant is not presented as configured.
        await RouteAsync(identity.Database.ConnectionString, TestDatabase.TenantA, "Vacation", employer, "2027-01-01");
        before = await EffectsAsync(identity.Database);
        preview = await PreviewAsync(admin, employee, "Vacation");
        ((string?)preview["route"]!["scopeType"]).ShouldBe("Employer");
        Codes(preview).ShouldBe(["RoutesNotProvisioned", "DelegationsNotApplied", "DistinctApproversProvisional"]);
        (await EffectsAsync(identity.Database)).ShouldBe(before);

        // A version 1 of the tenant from tomorrow would start after the 28 February 2026 of the seed: 409, nothing written. A route of an employer is not
        // affected: it never takes the place of the route of the tenant.
        var refused = await PostAsync(admin, Draft("Justification", "Tenant", null, "2027-01-16"));
        (refused.Status, (string?)refused.Body["code"]).ShouldBe((HttpStatusCode.Conflict, "ApprovalRoutesNotProvisioned"), refused.Body.ToJsonString());
        (await EffectsAsync(identity.Database)).ShouldBe(before, "no version and no entry of the audit log");
        (await PostAsync(admin, Draft("Leave", "Employer", employer, "2027-02-01", "HrOfScope"))).Status.ShouldBe(HttpStatusCode.Created);

        // The race with the seed: the administrator and the seed at once. The administrator never writes the version 1 of the tenant: whichever comes first,
        // the answer is a 409, and the series is the seed's, from the date of creation.
        var seed = SeedAsync(api);
        var racing = PostAsync(admin, Draft("Justification", "Tenant", null, "2027-01-16"));
        (await seed).ShouldBe(12);
        var raced = await racing;
        raced.Status.ShouldBe(HttpStatusCode.Conflict, raced.Body.ToJsonString());
        ((string?)raced.Body["code"]).ShouldBeOneOf("ApprovalRoutesNotProvisioned", "ApprovalRouteExists");
        var justification = await RowAsync(identity.Database, "SELECT COUNT(*) AS Versions, MIN(ValidFrom) AS ValidFrom, SUM(CASE WHEN CreatedByUserId IS NULL THEN 0 ELSE 1 END) AS Authored FROM req.ApprovalRoute WHERE SubjectKind = 'Justification' AND ScopeType = 'Tenant';", Guid.Empty);
        ((int)justification["Versions"]!, (DateTime)justification["ValidFrom"]!, (int)justification["Authored"]!).ShouldBe((1, new DateTime(2026, 2, 28), 0));

        // Ready: the preview no longer says it; a version 1 of the tenant is now a version of the seeded one (409 ApprovalRouteExists, then PUT).
        preview = await PreviewAsync(admin, employee, "Vacation");
        Codes(preview).ShouldNotContain("RoutesNotProvisioned");
        (await PostAsync(admin, Draft("Justification", "Tenant", null, "2027-01-16"))).Body["code"]!.ToString().ShouldBe("ApprovalRouteExists");
    }

    // A tenant in Mexico City created at CreatedAtUtc.
    private static async Task TenantAsync(string connectionString, TenantId tenant)
    {
        await TestDatabase.AddTenantAsync(connectionString, tenant.Value, "Tenant " + tenant.Value.ToString("N")[^4..]);
        await CreatedAtAsync(connectionString, tenant);
    }

    // Also used by ApprovalRouteEndpointsTests: the rule of the version 1 of scope Tenant compares with the date of creation, never the real clock.
    internal static async Task CreatedAtAsync(string connectionString, TenantId tenant)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE plat.Tenant SET DefaultTimeZone = N'America/Mexico_City', CreatedAtUtc = @created WHERE Id = @id;";
        command.Parameters.AddWithValue("@created", CreatedAtUtc);
        command.Parameters.AddWithValue("@id", tenant.Value);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task<ApprovalRoutesCoverage> CoverageAsync(TestDatabase database, TenantId tenant, LocalDate date)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IApprovalRoutesReadiness>().CoverageAsync(date, Token);
        }
    }

    private static async Task<IReadOnlyList<RouteSubjectKind>> GapsAsync(TestDatabase database, TenantId tenant)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IApprovalRoutesReadiness>().GapsAsync(CreatedOn, Token);
        }
    }

    // The hourly seed inside the tenant, as TenantJobFilter runs it, with a logger that keeps what it says.
    private static async Task<int> SeedAsync(TestDatabase database, TenantId tenant, FakeLogger<SeedApprovalRoutesJob> logger)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            return await new SeedApprovalRoutesJob(
                services.GetRequiredService<ApprovalRouteCatalog>(), services.GetRequiredService<IApprovalRoutesReadiness>(), services.GetRequiredService<TenantCalendar>(), logger)
                .SeedAsync(Token);
        }
    }

    // The seed in tenant A with the services of the API host (its SQL login), as the consumer of TenantCreatedV1 does it in the worker.
    private static async Task<int> SeedAsync(ApiServer api)
    {
        await Task.Yield();
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var calendar = scope.ServiceProvider.GetRequiredService<TenantCalendar>();
            return await scope.ServiceProvider.GetRequiredService<ApprovalRouteCatalog>().SeedDefaultsAsync(await calendar.CreatedOnAsync(Token), Token);
        }
    }

    private static async Task<Guid> RouteAsync(string connectionString, TenantId tenant, string kind, Guid? employer, string from, int version = 1)
    {
        var id = Guid.CreateVersion7();
        var route = RouteDefaults.All.Single(route => route.Kind.ToString() == kind);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using (var context = connection.CreateCommand())
        {
            context.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            context.Parameters.AddWithValue("@tenant", tenant.Value);
            await context.ExecuteNonQueryAsync(Token);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO req.ApprovalRoute (Id, TenantId, SubjectKind, ScopeType, ScopeId, LevelsJson, EscalationJson, Version, ValidFrom)
            VALUES (@id, @tenant, @kind, @scope, @scopeId, @levels, @escalation, @version, @from);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@kind", kind);
        command.Parameters.AddWithValue("@scope", employer is null ? "Tenant" : "Employer");
        command.Parameters.AddWithValue("@scopeId", (object?)employer ?? DBNull.Value);
        command.Parameters.AddWithValue("@levels", RouteJson.WriteLevels(route.Levels));
        command.Parameters.AddWithValue("@escalation", RouteJson.WriteEscalation(route.Escalation));
        command.Parameters.AddWithValue("@from", DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@version", version);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
        return id;
    }

    // Closes the open version of a series of the tenant on the given day, as the writer does before its next version.
    private static async Task CloseAsync(string connectionString, TenantId tenant, string kind, string on)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using (var context = connection.CreateCommand())
        {
            context.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            context.Parameters.AddWithValue("@tenant", tenant.Value);
            await context.ExecuteNonQueryAsync(Token);
        }

        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE req.ApprovalRoute SET ValidTo = @on WHERE TenantId = @tenant AND SubjectKind = @kind AND ScopeType = N'Tenant' AND ValidTo IS NULL;";
        command.Parameters.AddWithValue("@on", DateOnly.Parse(on, System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@kind", kind);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }

    private static async Task<List<(Guid Id, int Version, DateOnly ValidFrom, DateOnly? ValidTo)>> VacationRowsAsync(TestDatabase database, TenantId tenant)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Version, ValidFrom, ValidTo FROM req.ApprovalRoute WHERE TenantId = @tenant AND SubjectKind = 'Vacation' AND ScopeType = 'Tenant' ORDER BY Version;";
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<(Guid, int, DateOnly, DateOnly?)> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add((reader.GetGuid(0), reader.GetInt32(1), DateOnly.FromDateTime(reader.GetDateTime(2)), reader.IsDBNull(3) ? null : DateOnly.FromDateTime(reader.GetDateTime(3))));
        }

        return rows;
    }

    // What a write leaves in tenant A: its versions, the entries of its audit log and the messages of its outbox.
    private static async Task<(int Versions, int Audit, int Outbox)> EffectsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM req.ApprovalRoute), (SELECT COUNT(*) FROM compl.AuditEntry), (SELECT COUNT(*) FROM outbox.OutboxMessage WHERE TenantId = @tenant);
            """;
        command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        await using var reader = await command.ExecuteReaderAsync(Token);
        (await reader.ReadAsync(Token)).ShouldBeTrue();
        return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2));
    }

    private static async Task<JsonObject> PreviewAsync(HttpClient client, Guid employee, string kind)
    {
        var (status, body) = await PunchReadTests.GetAsync(client, $"/api/v1/employees/{employee}/approval-preview?subjectKind={kind}");
        status.ShouldBe(HttpStatusCode.OK, body.ToJsonString());
        return body;
    }

    private static string?[] Codes(JsonObject preview) => [.. preview["assumptions"]!.AsArray().Select(static assumption => (string?)assumption!["code"])];

    private static JsonObject Draft(string kind, string scope, Guid? scopeId, string validFrom, string? second = null)
    {
        var levels = new JsonArray(new JsonObject { ["level"] = 1, ["assignee"] = "DirectManager" });
        if (second is not null)
        {
            levels.Add(new JsonObject { ["level"] = 2, ["assignee"] = second });
        }

        var draft = new JsonObject
        {
            ["subjectKind"] = kind,
            ["scopeType"] = scope,
            ["validFrom"] = validFrom,
            ["levels"] = levels,
            ["escalation"] = new JsonObject { ["mode"] = "Escalation", ["window"] = "PT48H", ["clock"] = "Business", ["destinations"] = new JsonArray("HrOfScope") },
        };
        if (scopeId is { } id)
        {
            draft["scopeId"] = id.ToString();
        }

        return draft;
    }

    private static async Task<(HttpStatusCode Status, JsonObject Body)> PostAsync(HttpClient client, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/approval-routes", UriKind.Relative))
        {
            Content = new StringContent(body.ToJsonString(), System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var response = await client.SendAsync(request, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        return (response.StatusCode, text.Length == 0 ? [] : JsonNode.Parse(text)!.AsObject());
    }
}
