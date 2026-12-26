using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Approvals;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table of the routes of approval (BLK-F2-004 part 4h-1; 06 ENT-ApprovalRoute, RN-200, RN-203): its check constraints and unique indexes keep each row
/// one version of a known kind at a known scope; it is content-immutable as <c>org.PolicyValue</c>, so only its end changes; row-level security and the
/// filter of EF Core keep it in its tenant; the seed writes the twelve routes once and never over a route of the tenant; and the route of a worker is the
/// most specific one in force.
/// </summary>
public sealed class ApprovalRouteSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Employer = Guid.Parse("0199c100-0000-7000-8000-000000000001");

    private static readonly Guid Group = Guid.Parse("0199c100-0000-7000-8000-000000000002");

    private static readonly LocalDate Created = new(2027, 1, 4);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_200_the_table_takes_a_version_at_each_scope_and_refuses_another_kind_scope_or_validity_levels_that_are_not_an_array_and_a_second_open_version()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var taken = new (string What, (string Column, string Value)[] Change)[]
        {
            ("the route of the tenant", []),
            ("of an employer", [("ScopeType", "'Employer'"), ("ScopeId", $"'{Employer}'")]),
            ("of a group of policies", [("ScopeType", "'PolicyGroup'"), ("ScopeId", $"'{Group}'")]),
            ("a closed version of another kind", [("SubjectKind", "'Leave'"), ("ValidTo", "'2027-02-01'"), ("UpdatedAtUtc", "SYSUTCDATETIME()")]),
            ("the next version of that kind", [("SubjectKind", "'Leave'"), ("Version", "2"), ("ValidFrom", "'2027-02-01'")]),
        };
        foreach (var (what, change) in taken)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, RouteOf(change))).ShouldBe(1, what);
        }

        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a kind outside 06", [("SubjectKind", "'LateArrival'")]),
            ("another case", [("SubjectKind", "'vacation'")]),
            ("a scope outside 06", [("ScopeType", "'WorkSite'"), ("ScopeId", $"'{Employer}'")]),
            ("the tenant with an id", [("ScopeId", $"'{Employer}'")]),
            ("an employer without its id", [("ScopeType", "'Employer'")]),
            ("version 0", [("Version", "0")]),
            ("a validity that ends on its first day", [("ValidTo", "'2027-06-01'")]),
            ("no level", [("LevelsJson", "N'[]'")]),
            ("levels that are not JSON", [("LevelsJson", "N'[{DirectManager}]'")]),
            ("levels that are not an array", [("LevelsJson", "N'{\"level\":1,\"assignee\":\"DirectManager\"}'")]),
            ("an escalation that is not an object", [("EscalationJson", "N'[\"HrOfScope\"]'")]),
        };
        foreach (var (why, change) in refused)
        {
            // A closed version of its own, so no unique index answers before the check constraint.
            (string, string)[] apart = [("Version", "9"), ("ValidFrom", "'2027-06-01'"), ("ValidTo", "'2027-07-01'"), .. change];
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RouteOf(apart)))).Number.ShouldBe(547, why);
        }

        // The unique indexes (2601): one version per number, one start per day and one open version, for each kind and scope, the tenant included.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RouteOf([("ValidFrom", "'2027-03-01'"), ("ValidTo", "'2027-04-01'")]))))
            .Number.ShouldBe(2601, "a second version 1 of the route of the tenant");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RouteOf([("Version", "2"), ("ValidTo", "'2027-04-01'")]))))
            .Number.ShouldBe(2601, "two versions from the same day");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RouteOf([("Version", "2"), ("ValidFrom", "'2027-03-01'")]))))
            .Number.ShouldBe(2601, "two open versions");

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalRoute;")).ShouldBe(taken.Length);
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'req.ApprovalRoute');")).ShouldBe(
            ["CK_ApprovalRoute_SubjectKind", "CK_ApprovalRoute_ScopeType", "CK_ApprovalRoute_ScopeId", "CK_ApprovalRoute_Version", "CK_ApprovalRoute_Validity",
                "CK_ApprovalRoute_LevelsJson", "CK_ApprovalRoute_EscalationJson"],
            ignoreOrder: true);

        using var design = new RequestsDesignTimeFactory().CreateDbContext([]);
        var declared = design.Model.FindEntityType(typeof(ApprovalRouteRecord)).ShouldNotBeNull().GetDeclaredTriggers().Select(static trigger => trigger.GetDatabaseName()!).ToList();
        (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'req.ApprovalRoute') AND is_disabled = 0;")).ShouldBe(declared);
        declared.ShouldBe(["TR_ApprovalRoute_ContentImmutable"]);
        var deployed = TableClassification.Embedded.Rules["req.ApprovalRoute"];
        deployed.Class.ShouldBe(TableClass.ContentImmutable, "06 §5.1, as org.PolicyValue");
        (deployed.MutableColumns ?? []).ShouldBe(["ValidTo", "UpdatedAtUtc", "UpdatedByUserId"], "only its end, and who closed it and when");
        TestDatabase.Classification.Rules["req.ApprovalRoute"].Class.ShouldBe(deployed.Class, "the tests build the database with the class of the product");
    }

    [Fact]
    public async Task RN_200_the_application_closes_a_version_and_nothing_else_of_it_ever_changes_nor_is_deleted()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RouteOf([("Id", $"'{id}'")]))).ShouldBe(1);

        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(
                connection,
                $"UPDATE req.ApprovalRoute SET ValidTo = '2027-02-01', UpdatedAtUtc = SYSUTCDATETIME(), UpdatedByUserId = NEWID() WHERE Id = '{id}';"))
                .ShouldBe(1, "06: a new version closes the one before it");
            foreach (var column in new[] { "LevelsJson = N'[{\"level\":1,\"assignee\":\"HrOfScope\"}]'", "EscalationJson = N'{}'", "ValidFrom = '2027-01-05'", "Version = 3" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE req.ApprovalRoute SET {column} WHERE Id = '{id}';")))
                    .Number.ShouldBe(230, "never what a version said: " + column);
            }

            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM req.ApprovalRoute WHERE Id = '{id}';"))).Number
                .ShouldBe(229, "a version is never deleted");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, $"UPDATE req.ApprovalRoute SET LevelsJson = N'[{{\"level\":1,\"assignee\":\"HrOfScope\"}}]' WHERE Id = '{id}';"))).Number
            .ShouldBe(51001, "the trigger of a content-immutable table stops even the owner of the database");
        (await ScalarAsync(connection, $"SELECT LevelsJson FROM req.ApprovalRoute WHERE Id = '{id}';")).ShouldBe("""[{"level":1,"assignee":"DirectManager"}]""");
    }

    [Fact]
    public async Task SEC_002_a_route_of_another_tenant_fails_with_error_33504_is_not_seen_nor_closed_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, RouteOf([("Id", $"'{id}'")]))).ShouldBe(1, "control: A writes its route");

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, RouteOf([("TenantId", $"'{TestDatabase.TenantB.Value}'"), ("Version", "2")]))))
            .Number.ShouldBe(33504, "A does not write a route of B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, "SELECT COUNT(*) FROM req.ApprovalRoute;")).ShouldBe(0, "B does not see the route of A");
            // Another version, so the unique index of the version of A does not answer first.
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, RouteOf([("Version", "2"), ("ValidFrom", "'2027-03-01'"), ("ValidTo", "'2027-04-01'")]))))
                .Number.ShouldBe(33504, "B does not write a route of A");
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE req.ApprovalRoute SET ValidTo = '2027-02-01' WHERE Id = '{id}';")).ShouldBe(0, "B does not close it");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM req.ApprovalRoute;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        (await ScalarAsync(connection, $"SELECT ValidTo FROM req.ApprovalRoute WHERE Id = '{id}';")).ShouldBe(DBNull.Value, "the route of A is still open");
    }

    [Fact]
    public async Task PA_F2_004_44_the_seed_writes_the_twelve_routes_once_keeps_a_route_of_the_tenant_and_the_route_of_a_worker_is_the_most_specific_in_force()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withRequests: true, configure: static services => services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema));
        var custom = """[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]""";

        // A tenant that already configured its vacation before the seed reached it.
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, RouteOf([("SubjectKind", "'Vacation'"), ("LevelsJson", $"N'{custom}'")]))).ShouldBe(1);
        }

        (await SeedAsync(database, TestDatabase.TenantA)).ShouldBe(11, "every kind but the one the tenant has");
        (await SeedAsync(database, TestDatabase.TenantA)).ShouldBe(0, "running it again changes nothing");
        (await SeedAsync(database, TestDatabase.TenantB)).ShouldBe(12, "the seed of A is not the seed of B");

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            context.ApprovalRoutes.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            var rows = await context.ApprovalRoutes.AsNoTracking().ToListAsync(Token);
            rows.Count.ShouldBe(12);
            rows.ShouldAllBe(static row => row.ScopeType == "Tenant" && row.ScopeId == null && row.Version == 1 && row.ValidTo == null);
            rows.Single(static row => row.SubjectKind == "Vacation").LevelsJson.ShouldBe(custom, "the seed never overwrites a route of the tenant");
            rows.Where(static row => row.SubjectKind != "Vacation").ShouldAllBe(static row => row.ValidFrom == new DateOnly(2027, 1, 4) && row.CreatedByUserId == null);
            foreach (var row in rows.Where(static row => row.SubjectKind != "Vacation"))
            {
                var seeded = RouteDefaults.All.Single(route => route.Kind.ToString() == row.SubjectKind);
                (row.LevelsJson, row.EscalationJson).ShouldBe((RouteJson.WriteLevels(seeded.Levels), RouteJson.WriteEscalation(seeded.Escalation)), row.SubjectKind);
            }

            rows.Single(static row => row.SubjectKind == "MedicalLeave").EscalationJson.ShouldBe("""{"mode":"NoticeOnly","notify":"HrOfScope"}""");
            rows.Single(static row => row.SubjectKind == "LateArrivalPermission").EscalationJson.ShouldBe(
                """{"mode":"Escalation","window":"PT2H","clock":"Natural","destinations":["ManagerOfManager","HrOfScope"],"leadBeforeStart":"PT60M"}""",
                "the lead of RN-203 as 06 ENT-ApprovalRoute writes it");
        }

        // A route of the employer and one of the group, and a later version of the group not yet in force.
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, RouteOf([("SubjectKind", "'Overtime'"), ("ScopeType", "'Employer'"), ("ScopeId", $"'{Employer}'")]))).ShouldBe(1);
            (await AppendOnlyTests.ExecuteAsync(connection, RouteOf([("SubjectKind", "'Overtime'"), ("ScopeType", "'PolicyGroup'"), ("ScopeId", $"'{Group}'"),
                ("ValidFrom", "'2027-02-01'")]))).ShouldBe(1);
        }

        var worker = EmployeeId.From(Guid.CreateVersion7());
        var inGroup = new EmployeePlacements(worker, [new EmploymentPeriod(Guid.CreateVersion7(), Employer, Created, null)], [], [],
            [new PolicyGroupPeriod(Group, 1, Created, null)], []);
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var catalog = new ApprovalRouteCatalog(scope.ServiceProvider.GetRequiredService<RequestsDbContext>(), TimeProvider.System);
            (await catalog.FindAsync(RouteSubjectKind.Overtime, inGroup, new LocalDate(2027, 1, 20), Token)).ShouldNotBeNull().Scope
                .ShouldBe(RouteScopeType.Employer, "the version of the group starts on 1 February");
            var ofGroup = (await catalog.FindAsync(RouteSubjectKind.Overtime, inGroup, new LocalDate(2027, 2, 1), Token)).ShouldNotBeNull();
            (ofGroup.Scope, ofGroup.ScopeId).ShouldBe((RouteScopeType.PolicyGroup, (Guid?)Group));
            var elsewhere = inGroup with { Employments = [new EmploymentPeriod(Guid.CreateVersion7(), Guid.CreateVersion7(), Created, null)], PolicyGroups = [] };
            var ofTenant = (await catalog.FindAsync(RouteSubjectKind.Overtime, elsewhere, new LocalDate(2027, 2, 1), Token)).ShouldNotBeNull();
            (ofTenant.Scope, ofTenant.Version).ShouldBe((RouteScopeType.Tenant, 1));
            RouteRules.Validate(ofTenant.Route).ShouldBeEmpty();
            (await catalog.FindAsync(RouteSubjectKind.Vacation, elsewhere, new LocalDate(2027, 1, 3), Token)).ShouldBeNull("no version is in force before the seed's day");
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var catalog = new ApprovalRouteCatalog(scope.ServiceProvider.GetRequiredService<RequestsDbContext>(), TimeProvider.System);
            (await catalog.FindAsync(RouteSubjectKind.Overtime, inGroup, new LocalDate(2027, 2, 1), Token)).ShouldNotBeNull().Scope
                .ShouldBe(RouteScopeType.Tenant, "the routes of the employer and the group of A never reach B");
        }
    }

    private static async Task<int> SeedAsync(TestDatabase database, TenantId tenant)
    {
        using (TenantScope.Begin(tenant))
        {
            await using var scope = database.Services.CreateAsyncScope();
            return await new ApprovalRouteCatalog(scope.ServiceProvider.GetRequiredService<RequestsDbContext>(), TimeProvider.System).SeedDefaultsAsync(Created, Token);
        }
    }

    /// <summary>An insert of version 1 of the route of vacation of the tenant from <c>@tenant</c>, from 4 January 2027, changed by <paramref name="overrides"/>.</summary>
    private static string RouteOf(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["SubjectKind"] = "'Vacation'",
            ["ScopeType"] = "'Tenant'",
            ["ScopeId"] = "NULL",
            ["LevelsJson"] = "N'[{\"level\":1,\"assignee\":\"DirectManager\"}]'",
            ["EscalationJson"] = "N'{\"mode\":\"Escalation\",\"window\":\"PT48H\",\"clock\":\"Business\",\"destinations\":[\"HrOfScope\"],\"leadBeforeStart\":null}'",
            ["Version"] = "1",
            ["ValidFrom"] = "'2027-01-04'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO req.ApprovalRoute ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query) => (int)(await ScalarAsync(connection, query))!;

    private static async Task<object?> ScalarAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return await command.ExecuteScalarAsync(Token);
    }

    private static async Task<List<string>> NamesAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
