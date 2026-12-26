using System.Security.Cryptography;
using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-046 (SEC-005, 05 §5.2, 06 §5.1–§5.2): an append-only table cannot be updated nor deleted, neither by the application roles (denied) nor by the owner of
/// the database (the trigger), and the SQL audit records each attempt; the only way out is a DELETE of the retention role with the purge flag of its session.
/// </summary>
public sealed class AppendOnlyTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_the_application_roles_insert_into_an_append_only_table_but_cannot_update_or_delete_it_and_the_audit_records_the_attempts()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await ExecuteAsync(connection, "INSERT INTO sample.SampleEvent (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'evidence');"))
                    .ShouldBe(1, $"control: {role} inserts");
                (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleEvent SET Note = N'changed';"))).Number
                    .ShouldBe(229, $"{role}: UPDATE is denied");
                (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleEvent;"))).Number
                    .ShouldBe(229, $"{role}: DELETE is denied");
            }
        }

        // The server audit writes its file asynchronously (QUEUE_DELAY, one second by default): wait until the four attempts are there.
        var audited = await AuditedAttemptsAsync(connection, database, "SampleEvent");
        for (var attempt = 0; attempt < 30 && audited.Count < 4; attempt++)
        {
            await Task.Delay(500, TestContext.Current.CancellationToken);
            audited = await AuditedAttemptsAsync(connection, database, "SampleEvent");
        }

        audited.ShouldContain(("UP", false, "test_api"));
        audited.ShouldContain(("DL", false, "test_api"));
        audited.ShouldContain(("UP", false, "test_worker"));
        audited.ShouldContain(("DL", false, "test_worker"));
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_the_table_deny_of_an_append_only_table_wins_over_a_schema_grant_given_by_mistake()
    {
        // 06 §5.1: never a schema-level GRANT of UPDATE or DELETE. If one is given anyway, the DENY on the table still stops the application roles.
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await ExecuteAsync(connection, "INSERT INTO sample.SampleEvent (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'evidence');");
        await ExecuteAsync(connection, "INSERT INTO sample.SampleCorrection (Id, TenantId, Status, Note) VALUES (NEWID(), @tenant, N'Pending', N'reason');");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await ExecuteAsync(connection, "GRANT UPDATE, DELETE ON SCHEMA::sample TO jornada_app_role;");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            // Control: the schema grant is in force. The app role may update only the status columns of SampleCorrection (230 on Note without the schema
            // grant); with it, the permission passes and the content-immutable trigger stops the change (51001).
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleCorrection SET Note = N'x';"))).Number
                .ShouldBe(51001, "control: the schema grant reaches a table the app role cannot update by column (230 without it)");
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleEvent SET Note = N'changed';"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleEvent;"))).Number.ShouldBe(229);
        }
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_a_content_immutable_table_with_a_rowversion_changes_its_state_and_never_its_content()
    {
        // The [C] block of 06 §1.4 carries a RowVersion, which SQL Server sets on every update: the trigger of the content must not take it for content
        // (sched.ScheduleAssignment, BLK-F1-004), or no change of state would ever save.
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await ExecuteAsync(
            connection,
            "CREATE TABLE sample.StampedCorrection (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL, Status nvarchar(16) NOT NULL, Note nvarchar(100) NOT NULL, RowVersion rowversion NOT NULL);");
        await new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        await ExecuteAsync(connection, "INSERT INTO sample.StampedCorrection (Id, TenantId, Status, Note) VALUES (NEWID(), @tenant, N'Pending', N'reason');");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await ExecuteAsync(connection, "UPDATE sample.StampedCorrection SET Status = N'Applied';")).ShouldBe(1, "its state changes and its rowversion with it");
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.StampedCorrection SET Note = N'x';"))).Number.ShouldBe(230);
        }

        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.StampedCorrection SET Note = N'x';"))).Number
            .ShouldBe(51001, "not even the owner changes its content");
        (await ScalarAsync(connection, "SELECT Status + N'/' + Note FROM sample.StampedCorrection;")).ShouldBe("Applied/reason");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_not_even_the_owner_of_the_database_can_update_or_delete_an_append_only_row_the_trigger_stops_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await ExecuteAsync(connection, "INSERT INTO sample.SampleEvent (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'evidence');");

        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleEvent SET Note = N'changed';"))).Number.ShouldBe(51000);
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleEvent;"))).Number.ShouldBe(51000);
        (await ScalarAsync(connection, "SELECT Note FROM sample.SampleEvent;")).ShouldBe("evidence");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_only_the_retention_role_through_a_signed_procedure_with_the_purge_flag_deletes_an_append_only_row_and_never_updates_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await ExecuteAsync(connection, "INSERT INTO sample.SampleEvent (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'evidence');");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await CreateSignedPurgeProceduresAsync(connection, "sample.SampleEvent");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "EXEC retention.usp_PurgeSampleEvent;"))).Number
                .ShouldBe(51000, "without the purge flag the signed procedure reaches the trigger and is refused");
        }

        await ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'TenantPurge';");

        // Only through the procedure (05 §4.4): the retention role has no DELETE of its own on an append-only table.
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleEvent;"))).Number
                .ShouldBe(229, "a direct DELETE of the retention role, flag or not");
        }

        // Whoever is not in the retention role is refused, flag or not: the owner (every permission) by the trigger, the application by its DENY and
        // because it cannot run the procedures of the retention schema.
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleEvent;"))).Number
            .ShouldBe(51000, "the owner of the database is not a member of the retention role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleEvent;"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "EXEC retention.usp_PurgeSampleEvent;"))).Number.ShouldBe(229);
        }

        // An UPDATE permission granted by mistake still meets the trigger: never an UPDATE, not even while purging.
        await ExecuteAsync(connection, "GRANT UPDATE ON sample.SampleEvent TO test_retention;");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleEvent SET Note = N'changed';"))).Number
                .ShouldBe(51000, "never an UPDATE, not even while purging");
        }

        (await ScalarAsync(connection, "SELECT Note FROM sample.SampleEvent;")).ShouldBe("evidence", "the refused UPDATE changed nothing");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            await ExecuteAsync(connection, "EXEC retention.usp_PurgeSampleEvent;");
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sample.SampleEvent;")).ShouldBe(0, "the signed procedure, called by the retention role with the flag, purged the row");
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_the_retention_mode_deletes_only_from_an_append_only_table_of_limited_life()
    {
        // 06 §5.1: only the append-only tables of limited life (RiskSignal, AuditEntry, PurgeLogEntry) take the Retention mode; the rest only TenantPurge
        // and Archive.
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await ExecuteAsync(connection, "CREATE TABLE sample.RetentionSignal (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL, Note nvarchar(100) NOT NULL);");
        await new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        await ExecuteAsync(connection, "INSERT INTO sample.SampleEvent (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'evidence');");
        await ExecuteAsync(connection, "INSERT INTO sample.RetentionSignal (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'signal');");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        await CreateSignedPurgeProceduresAsync(connection, "sample.SampleEvent", "sample.RetentionSignal");

        await ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "EXEC retention.usp_PurgeSampleEvent;"))).Number
                .ShouldBe(51000, "a table without retentionDelete refuses the Retention mode");
            await ExecuteAsync(connection, "EXEC retention.usp_PurgeRetentionSignal;");
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sample.SampleEvent;")).ShouldBe(1);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM sample.RetentionSignal;")).ShouldBe(0, "a table of limited life takes it");
    }

    [Fact]
    public async Task A_content_immutable_table_takes_updates_of_its_status_columns_only_and_no_delete()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            await ExecuteAsync(connection, "INSERT INTO sample.SampleCorrection (Id, TenantId, Status, Note) VALUES (NEWID(), @tenant, N'Pending', N'reason');");
            (await ExecuteAsync(connection, "UPDATE sample.SampleCorrection SET Status = N'Accepted';")).ShouldBe(1, "a status column changes");
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleCorrection SET Note = N'rewritten';"))).Number
                .ShouldBe(230, "no permission on a column outside the list");
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleCorrection;"))).Number.ShouldBe(229);
        }

        // The owner has every permission: the trigger keeps the content.
        (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleCorrection SET Note = N'rewritten';"))).Number.ShouldBe(51001);
        (await ScalarAsync(connection, "SELECT Note FROM sample.SampleCorrection;")).ShouldBe("reason");
    }

    [Fact]
    public async Task A_table_that_changes_class_keeps_nothing_of_the_old_permissions_or_trigger()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await ExecuteAsync(connection, "INSERT INTO sample.SampleRecord (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'mutable');");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await ExecuteAsync(connection, "UPDATE sample.SampleRecord SET Note = N'edited';")).ShouldBe(1, "control: a Mutable table is updated");
        }

        var appendOnly = new TableClassification(
            TestDatabase.Classification.Rules.Values.Select(rule => rule.Table == "sample.SampleRecord" ? rule with { Class = TableClass.AppendOnly } : rule));
        await new DatabaseMigrator([], appendOnly).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleRecord SET Note = N'again';"))).Number.ShouldBe(229);
        }

        await new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await ExecuteAsync(connection, "UPDATE sample.SampleRecord SET Note = N'back';")).ShouldBe(1, "Mutable again: the DENY and the trigger are gone");
        }

        // A class that gives less: the grants of the old class must not survive (a GRANT never takes away an earlier one; only the REVOKE does).
        var suppressible = new TableClassification(
            TestDatabase.Classification.Rules.Values.Select(rule => rule.Table == "sample.SampleRecord" ? rule with { Class = TableClass.Suppressible } : rule));
        await new DatabaseMigrator([], suppressible).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "DELETE FROM sample.SampleRecord;"))).Number
                .ShouldBe(229, "Suppressible: the application does not delete");
            (await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleRecord SET Note = N'x';"))).Number.ShouldBe(229);
        }
    }

    // Module signing as the migrator sets it up (06 §8, decided by the owner on 2026-11-29; resolution of 2026-12-17; ADR-IMP-015): one procedure per table in
    // the schema retention, which the migrator gives to jornada_retention_owner (db/security/080_retention.sql), so the ownership chain with the dbo tables is
    // broken and EXECUTE AS OWNER is not used; signed with a certificate whose user gets just the DELETE that procedure needs, and granted to the role one by
    // one. These procedures are of the tests, not of the inventory: the verification of the migrator would refuse them, so a test creates them after its last
    // migration. The password of the certificate is random per run: nothing secret is written in the repository.
    internal static async Task CreateSignedPurgeProceduresAsync(SqlConnection connection, params string[] tables)
    {
        var password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)) + "aA1!";
        (await ScalarAsync(connection, "SELECT USER_NAME(principal_id) FROM sys.schemas WHERE name = N'retention';")).ShouldBe(
            "jornada_retention_owner", "the migrator created the schema retention for its dedicated owner");
        await ExecuteAsync(connection, $"CREATE CERTIFICATE RetentionSigning ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'Jornada retention procedures (test)';");
        await ExecuteAsync(connection, "CREATE USER RetentionSigning FROM CERTIFICATE RetentionSigning;");
        foreach (var table in tables)
        {
            var procedure = "retention.usp_Purge" + table[(table.IndexOf('.', StringComparison.Ordinal) + 1)..];
            await ExecuteAsync(connection, $"GRANT DELETE ON {table} TO RetentionSigning;");
            await ExecuteAsync(connection, $"EXEC (N'CREATE PROCEDURE {procedure} AS DELETE FROM {table};');");
            await ExecuteAsync(connection, $"ADD SIGNATURE TO {procedure} BY CERTIFICATE RetentionSigning WITH PASSWORD = '{password}';");

            // The role no longer owns the schema, so it runs nothing that is not granted to it, procedure by procedure (06 §8).
            await ExecuteAsync(connection, $"GRANT EXECUTE ON {procedure} TO jornada_retention_role;");
        }
    }

    internal static async Task<int> ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (sql.Contains("@tenant", StringComparison.Ordinal))
        {
            command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        }

        return await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<List<(string Action, bool Succeeded, string User)>> AuditedAttemptsAsync(SqlConnection connection, TestDatabase database, string table)
    {
        var name = new SqlConnectionStringBuilder(database.ConnectionString).InitialCatalog;
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT RTRIM(action_id), succeeded, database_principal_name
            FROM sys.fn_get_audit_file(N'{SqlServerFixture.AuditPath}*.sqlaudit', DEFAULT, DEFAULT)
            WHERE database_name = @database AND object_name = @table;
            """;
        command.Parameters.AddWithValue("@database", name);
        command.Parameters.AddWithValue("@table", table);
        var rows = new List<(string, bool, string)>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add((reader.GetString(0), reader.GetBoolean(1), reader.GetString(2)));
        }

        return rows;
    }
}
