using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Domain.Approvals;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table of the delegations of the approvals (BLK-F2-004 part 4b; 06 ENT-ApprovalDelegation, RN-202): its check constraints keep a delegation to
/// another person, between two dates in order, with a status of its vocabulary and its kinds as an array of names, whoever writes it; it is mutable, so the
/// application ends it early (part 4c) and its row version changes; and row-level security and the filter of EF Core keep it in its tenant.
/// </summary>
public sealed class ApprovalDelegationSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Delegator = Guid.Parse("0199c000-0000-7000-8000-000000000001");

    private static readonly Guid Delegate = Guid.Parse("0199c000-0000-7000-8000-000000000002");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_202_the_table_takes_a_delegation_of_each_shape_and_refuses_the_same_person_dates_out_of_order_another_status_and_kinds_that_are_not_names()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var taken = new (string What, (string Column, string Value)[] Change)[]
        {
            ("a delegation of some days", []),
            ("a delegation of one day: both dates are included", [("EndDate", "'2027-05-10'")]),
            ("ended before its last day", [("Status", "'Ended'"), ("UpdatedAtUtc", "SYSUTCDATETIME()"), ("UpdatedByUserId", "NEWID()")]),
            ("the default delegate, with the pending steps", [("IsDefault", "1"), ("ReassignPending", "1")]),
            ("every kind", [("SubjectKindsJson", $"N'{SubjectKindsJson.Write(Enum.GetValues<RouteSubjectKind>())}'")]),
        };
        foreach (var (what, change) in taken)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, DelegationOf(change))).ShouldBe(1, what);
        }

        // Anything else is refused by a check constraint (547).
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("06: the delegate is another person", [("DelegateEmployeeId", $"'{Delegator}'")]),
            ("the last day before the first", [("EndDate", "'2027-05-09'")]),
            ("a status outside its vocabulary", [("Status", "'Inactive'")]),
            ("a status the dates say", [("Status", "'Scheduled'")]),
            ("another case: case-sensitive although the database collation is not (EF could not read it back)", [("Status", "'active'")]),
            ("the kinds are not JSON", [("SubjectKindsJson", "N'Vacation'")]),
            ("JSON ends that the LIKE lets through, but not JSON: only ISJSON stops it", [("SubjectKindsJson", "N'[\"Vacation\"x\"]'")]),
            ("no kind", [("SubjectKindsJson", "N'[]'")]),
            ("the kinds are not an array", [("SubjectKindsJson", "N'{\"kinds\":[\"Vacation\"]}'")]),
            ("a kind that is not a name", [("SubjectKindsJson", "N'[10]'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, DelegationOf(change)))).Number.ShouldBe(547, why);
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalDelegation;")).ShouldBe(taken.Length, "only the shapes of 06 were written");
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'req.ApprovalDelegation');")).ShouldBe(
            ["CK_ApprovalDelegation_NotSelf", "CK_ApprovalDelegation_Dates", "CK_ApprovalDelegation_Status", "CK_ApprovalDelegation_SubjectKindsJson"],
            ignoreOrder: true);
        (await NamesAsync(connection, "SELECT name FROM sys.indexes WHERE object_id = OBJECT_ID(N'req.ApprovalDelegation') AND name IS NOT NULL;")).ShouldBe(
            ["PK_ApprovalDelegation", "IX_ApprovalDelegation_Delegator", "IX_ApprovalDelegation_Delegate"],
            ignoreOrder: true,
            "by its id, and by date for the delegator and for the delegate");
        (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'req.ApprovalDelegation');"))
            .ShouldBeEmpty("a mutable table carries no trigger of protection (db/security/table-classes.json)");
        TableClassification.Embedded.Rules["req.ApprovalDelegation"].ShouldBe(
            new TableRule("req.ApprovalDelegation", TableClass.Mutable), "06 §5.1: the class the product deploys (db/security/table-classes.json)");
        TestDatabase.Classification.Rules["req.ApprovalDelegation"].ShouldBe(
            TableClassification.Embedded.Rules["req.ApprovalDelegation"], "the tests build the database with the class of the product");
    }

    [Fact]
    public async Task RN_202_the_application_role_records_a_delegation_and_ends_it_early_and_its_row_version_changes()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var id = Guid.CreateVersion7();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, DelegationOf([("Id", $"'{id}'")]))).ShouldBe(1, "control: the application records it");
            var before = (byte[])(await ScalarAsync(connection, $"SELECT RowVersion FROM req.ApprovalDelegation WHERE Id = '{id}';"))!;

            (await AppendOnlyTests.ExecuteAsync(
                connection,
                $"UPDATE req.ApprovalDelegation SET Status = 'Ended', UpdatedAtUtc = SYSUTCDATETIME(), UpdatedByUserId = NEWID() WHERE Id = '{id}';"))
                .ShouldBe(1, "07: POST /approval-delegations/{id}/end");
            ((byte[])(await ScalarAsync(connection, $"SELECT RowVersion FROM req.ApprovalDelegation WHERE Id = '{id}';"))!).ShouldNotBe(before);
            (await ScalarAsync(connection, $"SELECT Status FROM req.ApprovalDelegation WHERE Id = '{id}';")).ShouldBe("Ended");
        }
    }

    [Fact]
    public async Task SEC_002_a_delegation_of_another_tenant_fails_with_error_33504_is_not_seen_nor_changed_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, DelegationOf([("Id", $"'{id}'")]))).ShouldBe(1, "control: A writes its delegation");
        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalDelegation;")).ShouldBe(1, "control: A sees it");

        var tenantB = ("TenantId", $"'{TestDatabase.TenantB.Value}'");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, DelegationOf([tenantB])))).Number
            .ShouldBe(33504, "A does not write a delegation of B");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection,
            $"UPDATE req.ApprovalDelegation SET TenantId = '{TestDatabase.TenantB.Value}' WHERE Id = '{id}';"))).Number
            .ShouldBe(33504, "A does not move its delegation to B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, "SELECT COUNT(*) FROM req.ApprovalDelegation;")).ShouldBe(0, "B does not see the delegation of A");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, DelegationOf()))).Number
                .ShouldBe(33504, "B does not write a delegation of A");
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE req.ApprovalDelegation SET Status = 'Ended' WHERE Id = '{id}';"))
                .ShouldBe(0, "B does not end the delegation of A");
            (await AppendOnlyTests.ExecuteAsync(other, $"DELETE FROM req.ApprovalDelegation WHERE Id = '{id}';")).ShouldBe(0, "B does not delete it");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM req.ApprovalDelegation;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        (await ScalarAsync(connection, $"SELECT Status FROM req.ApprovalDelegation WHERE Id = '{id}';")).ShouldBe("Active", "the delegation of A is as it was");
    }

    [Fact]
    public async Task EF_Core_keeps_a_delegation_with_its_canonical_kinds_for_the_tenant_of_the_scope_ends_it_and_another_tenant_does_not_read_it()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withRequests: true, configure: static services => services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema));
        var kinds = new[] { RouteSubjectKind.Vacation, RouteSubjectKind.LateArrivalPermission };
        var delegation = new ApprovalDelegationRecord
        {
            Id = Guid.CreateVersion7(),
            DelegatorEmployeeId = EmployeeId.From(Delegator),
            DelegateEmployeeId = EmployeeId.From(Delegate),
            StartDate = new DateOnly(2027, 5, 10),
            EndDate = new DateOnly(2027, 5, 20),
            SubjectKindsJson = SubjectKindsJson.Write(kinds),
            ReassignPending = true,
            Status = RequestsVocabulary.DelegationActive,
            CreatedByUserId = UserId.From(Guid.CreateVersion7()),
        };

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            context.ApprovalDelegations.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            context.ApprovalDelegations.Add(delegation);
            await context.SaveChangesAsync(Token);
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            var stored = await context.ApprovalDelegations.SingleAsync(Token);
            (stored.TenantId, stored.DelegatorEmployeeId, stored.DelegateEmployeeId, stored.StartDate, stored.EndDate, stored.ReassignPending, stored.IsDefault)
                .ShouldBe((TestDatabase.TenantA, delegation.DelegatorEmployeeId, delegation.DelegateEmployeeId, delegation.StartDate, delegation.EndDate, true, false));
            stored.SubjectKindsJson.ShouldBe("""["LateArrivalPermission","Vacation"]""");
            SubjectKindsJson.Read(stored.SubjectKindsJson).ShouldBe(kinds, ignoreOrder: true);

            var version = stored.RowVersion;
            stored.Status = RequestsVocabulary.DelegationEnded;
            stored.UpdatedAtUtc = new DateTime(2027, 5, 14, 16, 0, 0, DateTimeKind.Utc);
            await context.SaveChangesAsync(Token);
            stored.RowVersion.ShouldNotBe(version, "its row version changes with its status (07: ETag)");
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            (await context.ApprovalDelegations.CountAsync(Token)).ShouldBe(0, "B does not read the delegation of A");
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            (await context.ApprovalDelegations.SingleAsync(Token)).Status.ShouldBe(RequestsVocabulary.DelegationEnded);
        }
    }

    /// <summary>An insert of a delegation of tenant A (from <c>@tenant</c>): Delegator to Delegate for permissions, 10 to 20 May, changed by <paramref name="overrides"/>.</summary>
    private static string DelegationOf(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["DelegatorEmployeeId"] = $"'{Delegator}'",
            ["DelegateEmployeeId"] = $"'{Delegate}'",
            ["StartDate"] = "'2027-05-10'",
            ["EndDate"] = "'2027-05-20'",
            ["SubjectKindsJson"] = "N'[\"EarlyDeparture\",\"LateArrivalPermission\"]'",
            ["ReassignPending"] = "0",
            ["IsDefault"] = "0",
            ["Status"] = "'Active'",
            ["CreatedByUserId"] = "NEWID()",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO req.ApprovalDelegation ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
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
