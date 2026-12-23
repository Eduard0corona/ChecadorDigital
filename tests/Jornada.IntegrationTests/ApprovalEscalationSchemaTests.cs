using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Requests;
using Jornada.Modules.Requests.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table of the escalations of the steps (BLK-F2-004 part 4b; 06 ENT-ApprovalEscalation, RN-203): each escalation of a step of its tenant once per
/// level, to an employee, to a user or to HR of the scope with neither id (SUPUESTO 28), always by the system; append-only (06 §5.1: the application roles
/// insert it and are denied UPDATE and DELETE, and the trigger stops even the owner); and row-level security and the filter of EF Core keep it in its
/// tenant.
/// </summary>
public sealed class ApprovalEscalationSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Worker = Guid.Parse("0199c000-0000-7000-8000-00000000000a");

    private static readonly Guid ManagerOfManager = Guid.Parse("0199c000-0000-7000-8000-00000000000b");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_203_the_table_takes_an_escalation_to_a_manager_to_a_user_and_to_HR_of_the_scope_and_refuses_any_other_shape_whoever_writes_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var step = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, Worker, Guid.CreateVersion7(), Guid.CreateVersion7());
        var other = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, Worker, Guid.CreateVersion7(), Guid.CreateVersion7());
        var ofTenantB = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantB, Worker, Guid.CreateVersion7(), Guid.CreateVersion7());

        var taken = new (string What, (string Column, string Value)[] Change)[]
        {
            ("the first escalation, to the manager of the manager", [("ApprovalStepId", $"'{step}'")]),
            ("the second, to HR of the scope: a pool, neither id (SUPUESTO 28)", [("ApprovalStepId", $"'{step}'"), ("EscalationLevel", "2"), ("EscalatedToEmployeeId", "NULL")]),
            ("an escalation to a user", [("ApprovalStepId", $"'{other}'"), ("EscalatedToEmployeeId", "NULL"), ("EscalatedToUserId", "NEWID()")]),
        };
        foreach (var (what, change) in taken)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, EscalationOf(change))).ShouldBe(1, what);
        }

        // A check constraint (547) or the foreign key (547) refuses anything else; the clustered index (2601) a level that already escalated.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("level 0: the step itself never escalated", [("ApprovalStepId", $"'{other}'"), ("EscalationLevel", "0")]),
            ("a person never escalates a step (RN-203: when the time runs out)", [("ApprovalStepId", $"'{other}'"), ("EscalationLevel", "2"), ("ActorKind", "'User'"), ("ActorUserId", "NEWID()")]),
            ("the system acts for no user", [("ApprovalStepId", $"'{other}'"), ("EscalationLevel", "2"), ("ActorUserId", "NEWID()")]),
            ("nor on behalf of one", [("ApprovalStepId", $"'{other}'"), ("EscalationLevel", "2"), ("OnBehalfOfUserId", "NEWID()")]),
            ("an actor outside 06", [("ApprovalStepId", $"'{other}'"), ("EscalationLevel", "2"), ("ActorKind", "'Job'")]),
            ("another case: case-sensitive although the database collation is not (EF could not read it back)", [("ApprovalStepId", $"'{other}'"), ("EscalationLevel", "2"), ("ActorKind", "'system'")]),
            ("a step that does not exist", [("ApprovalStepId", "NEWID()")]),
            ("a step of another tenant: the foreign key carries the tenant, as row-level security does not check it", [("ApprovalStepId", $"'{ofTenantB}'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EscalationOf(change)))).Number.ShouldBe(547, why);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EscalationOf([("ApprovalStepId", $"'{step}'")])))).Number
            .ShouldBe(2601, "CIX_ApprovalEscalation: a level of a step escalates once, even when the job runs twice");

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalEscalation;")).ShouldBe(taken.Length, "only the shapes of 06 were written");
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'req.ApprovalEscalation');"))
            .ShouldBe(["CK_ApprovalEscalation_EscalationLevel", "CK_ApprovalEscalation_Actor"], ignoreOrder: true);
        (await NamesAsync(connection, "SELECT name FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N'req.ApprovalEscalation');"))
            .ShouldBe(["FK_ApprovalEscalation_ApprovalStep"]);
        (await NamesAsync(connection, """
            SELECT COL_NAME(parent_object_id, parent_column_id) + N'->' + COL_NAME(referenced_object_id, referenced_column_id)
            FROM sys.foreign_key_columns WHERE parent_object_id = OBJECT_ID(N'req.ApprovalEscalation') ORDER BY constraint_column_id;
            """)).ShouldBe(["TenantId->TenantId", "ApprovalStepId->Id"], "the step of the same tenant (UQ_ApprovalStep_TenantId_Id)");
        using var design = new RequestsDesignTimeFactory().CreateDbContext([]);
        var declared = design.Model.FindEntityType(typeof(ApprovalEscalationRecord)).ShouldNotBeNull().GetDeclaredTriggers()
            .Select(static trigger => trigger.GetDatabaseName()!).ToList();
        (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'req.ApprovalEscalation') AND is_disabled = 0;"))
            .ShouldBe(declared, "the trigger of its class (db/security/table-classes.json), the one its EF configuration declares (so EF saves without OUTPUT)");
        declared.ShouldBe(["TR_ApprovalEscalation_AppendOnly"]);
        TableClassification.Embedded.Rules["req.ApprovalEscalation"].ShouldBe(
            new TableRule("req.ApprovalEscalation", TableClass.AppendOnly), "06 §5.1: the class the product deploys (db/security/table-classes.json)");
        TestDatabase.Classification.Rules["req.ApprovalEscalation"].ShouldBe(
            TableClassification.Embedded.Rules["req.ApprovalEscalation"], "the tests build the database with the class of the product");
    }

    [Fact]
    public async Task SEC_005_the_application_roles_insert_an_escalation_but_never_update_nor_delete_it_and_the_trigger_stops_even_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var level = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            var step = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, Worker, Guid.CreateVersion7(), Guid.CreateVersion7());
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, EscalationOf([("ApprovalStepId", $"'{step}'")]))).ShouldBe(1, $"control: {role} records an escalation");
                level++;
                (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalEscalation;")).ShouldBe(level, $"control: {role} reads it");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE req.ApprovalEscalation SET EscalatedToEmployeeId = NULL;")))
                    .Number.ShouldBe(229, $"{role}: UPDATE is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM req.ApprovalEscalation;")))
                    .Number.ShouldBe(229, $"{role}: DELETE is denied");
            }
        }

        // The owner of the database has every permission: the trigger keeps the rows.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE req.ApprovalEscalation SET EscalatedToEmployeeId = NULL;")))
            .Number.ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM req.ApprovalEscalation;"))).Number.ShouldBe(51000);
        (await CountAsync(connection, $"SELECT COUNT(*) FROM req.ApprovalEscalation WHERE EscalatedToEmployeeId = '{ManagerOfManager}';"))
            .ShouldBe(2, "both escalations are as they were written");
    }

    [Fact]
    public async Task SEC_002_an_escalation_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var step = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, Worker, Guid.CreateVersion7(), Guid.CreateVersion7());
        (await AppendOnlyTests.ExecuteAsync(connection, EscalationOf([("ApprovalStepId", $"'{step}'")]))).ShouldBe(1, "control: A writes its escalation");
        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalEscalation;")).ShouldBe(1, "control: A sees it");

        var stepOfB = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantB, Worker, Guid.CreateVersion7(), Guid.CreateVersion7());
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, EscalationOf([("ApprovalStepId", $"'{stepOfB}'"), ("TenantId", $"'{TestDatabase.TenantB.Value}'")])))).Number
            .ShouldBe(33504, "A does not write an escalation of B, even of a step of B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, "SELECT COUNT(*) FROM req.ApprovalEscalation;")).ShouldBe(0, "B does not see the escalation of A");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                other, EscalationOf([("ApprovalStepId", $"'{step}'"), ("EscalationLevel", "2")])))).Number
                .ShouldBe(33504, "B does not write an escalation of A");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM req.ApprovalEscalation;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalEscalation;")).ShouldBe(1, "A has its one escalation");
    }

    [Fact]
    public async Task EF_Core_writes_the_escalations_of_a_step_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withRequests: true, configure: static services => services.AddTenantDbContext<RequestsDbContext>(RequestsModule.Schema));
        var step = await TestDatabase.AddApprovalStepAsync(database.ConnectionString, TestDatabase.TenantA, Worker, Guid.CreateVersion7(), Guid.CreateVersion7());
        var at = new DateTime(2027, 11, 14, 15, 0, 0, DateTimeKind.Utc);

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            context.ApprovalEscalations.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            context.ApprovalEscalations.AddRange(
                Escalation(step, 1, EmployeeId.From(ManagerOfManager), at),
                Escalation(step, 2, null, at.AddHours(1)));
            await context.SaveChangesAsync(Token);
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            var stored = await context.ApprovalEscalations.Where(escalation => escalation.ApprovalStepId == step).OrderBy(escalation => escalation.EscalationLevel)
                .Select(escalation => new { escalation.TenantId, escalation.EscalationLevel, escalation.EscalatedToEmployeeId, escalation.EscalatedToUserId, escalation.RecordedAtUtc })
                .ToListAsync(Token);
            stored.Select(escalation => (escalation.TenantId, escalation.EscalationLevel, escalation.EscalatedToEmployeeId, escalation.EscalatedToUserId, escalation.RecordedAtUtc))
                .ShouldBe(
                [
                    (TestDatabase.TenantA, (byte)1, (EmployeeId?)EmployeeId.From(ManagerOfManager), (UserId?)null, at),
                    (TestDatabase.TenantA, (byte)2, (EmployeeId?)null, (UserId?)null, at.AddHours(1)),
                ]);
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<RequestsDbContext>();
            (await context.ApprovalEscalations.CountAsync(Token)).ShouldBe(0, "B does not read the escalations of A");
        }
    }

    private static ApprovalEscalationRecord Escalation(Guid step, byte level, EmployeeId? to, DateTime at) => new()
    {
        Id = Guid.CreateVersion7(),
        ApprovalStepId = step,
        EscalationLevel = level,
        EscalatedToEmployeeId = to,
        RecordedAtUtc = at,
        ActorKind = RequestsVocabulary.SystemActor,
    };

    /// <summary>An insert of an escalation of tenant A (from <c>@tenant</c>): the first one of a step, to the manager of the manager, changed by <paramref name="overrides"/>.</summary>
    private static string EscalationOf(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["ApprovalStepId"] = "NULL",
            ["EscalationLevel"] = "1",
            ["EscalatedToEmployeeId"] = $"'{ManagerOfManager}'",
            ["EscalatedToUserId"] = "NULL",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorUserId"] = "NULL",
            ["ActorKind"] = "'System'",
            ["OnBehalfOfUserId"] = "NULL",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO req.ApprovalEscalation ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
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
