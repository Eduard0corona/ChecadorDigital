using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The frozen transitional grant of <c>jornada_retention_role</c> (PA-107, resolution of the owner of 23-dic-2026 on #515; 06 §8): direct DML only on the
/// tables of <see cref="PermissionScriptBuilder.TransitionalRetentionTables"/> that are still Suppressible. It reads <c>sys.database_permissions</c>
/// directly and does not depend on the signed procedures or their verification, so it stays when the signing of 33g-1a is reverted (rollback, note §29).
/// </summary>
[Trait("TST", "TST-119")]
public sealed class TransitionalRetentionGrantTests(SqlServerFixture sql)
{
    // The nine tables that left the transitional grant in part 33g-1f-2a, each with a column of it.
    private static readonly (string Table, string Column)[] Retired =
    [
        ("att.AttendanceNote", "Text"), ("notif.MissingPunchEscalationNotice", "Attempts"), ("notif.MissingPunchReconciliation", "Attempts"),
        ("org.KioskPairingCode", "UsedAtUtc"), ("req.RequestNote", "Text"), ("time.EmployeePunchState", "WorkState"), ("time.PunchLocation", "AccuracyM"),
        ("time.PunchNetwork", "UserAgent"), ("time.PunchNote", "Text"),
    ];

    [Fact]
    public async Task SEC_004_a_new_suppressible_table_gets_no_direct_dml_and_a_table_classified_out_of_suppressible_loses_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true, withPunches: true, withNotifications: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        Task Migrate(TableClassification classification) =>
            new DatabaseMigrator([new PlatformSchemaMigration(), new IdentitySchemaMigration(), new NotificationsSchemaMigration()], classification)
                .MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        TableClassification Reclassified(string table, TableClass to) =>
            new(TestDatabase.Classification.Rules.Values.Select(rule => rule.Table == table ? new TableRule(table, to) : rule));
        async Task<List<string>> RoleOn(string table)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT permission_name FROM sys.database_permissions
                WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID(N'jornada_retention_role') AND major_id = OBJECT_ID(@table) ORDER BY 1;
                """;
            command.Parameters.AddWithValue("@table", table);
            var rows = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                rows.Add(reader.GetString(0));
            }

            return rows;
        }

        PermissionScriptBuilder.TransitionalRetentionTables.ShouldNotContain("sample.SampleRecord");
        (await RoleOn("notif.Notification")).ShouldBe(["DELETE", "SELECT", "UPDATE"], "control: a listed Suppressible table keeps the transitional grant");
        (await RoleOn("time.PunchNote")).ShouldBeEmpty("a Suppressible table that left the list (part 33g-1f-2a) has no direct DML");

        await Migrate(Reclassified("sample.SampleRecord", TableClass.Suppressible)); // a new Suppressible table
        (await RoleOn("sample.SampleRecord")).ShouldBeEmpty("a table that is not in the frozen list never gets direct DML");

        await Migrate(Reclassified("notif.Notification", TableClass.Mutable)); // listed, but no longer Suppressible
        (await RoleOn("notif.Notification")).ShouldBeEmpty("a table classified out of Suppressible loses the transitional grant");

        await Migrate(TestDatabase.Classification);
        (await RoleOn("notif.Notification")).ShouldBe(["DELETE", "SELECT", "UPDATE"], "back in the classification of the product");

        // A residual grant on any other table does not survive the next deployment.
        await AppendOnlyTests.ExecuteAsync(connection, "GRANT DELETE ON sample.SampleRecord TO jornada_retention_role;");
        (await RoleOn("sample.SampleRecord")).ShouldBe(["DELETE"]);
        await Migrate(TestDatabase.Classification);
        (await RoleOn("sample.SampleRecord")).ShouldBeEmpty("the next deployment revokes it");
    }

    /// <summary>
    /// The retirement of part 33g-1f-2a (note of BLK-F1-033, §36): of the twelve tables of PA-107 only the three with a consumer of the direct DML keep the
    /// grant, and a real login of the role, with nothing else, gets 229 on every other one, for reading, updating and deleting. The signed procedures, which
    /// carry their permissions in their certificates, still run for that login; the suppression of the location and the network of a punch by an ARCO request
    /// with that login is in <c>RetentionSuppressionTests</c> and <c>RetentionHoldCoverageTests</c>.
    /// </summary>
    [Fact]
    public async Task SEC_004_the_retired_transitional_grants_are_gone_for_a_real_login_of_the_role_and_its_signed_procedures_still_run()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true, withAttendance: true, withRequests: true, withNotifications: true);
        PermissionScriptBuilder.TransitionalRetentionTables.ShouldBe(["compl.AuditEntryNetwork", "notif.Notification", "notif.NotificationDelivery"], ignoreOrder: true);

        // What the catalog says the role holds: EXECUTE procedure by procedure, and the transitional grant only on the three tables that keep it.
        await using (var connection = await database.OpenAsync())
        {
            var rows = new List<string>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT CONCAT(OBJECT_SCHEMA_NAME(major_id), N'.', OBJECT_NAME(major_id), N' ', permission_name, N' ', state) FROM sys.database_permissions
                    WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID(N'jornada_retention_role') AND permission_name <> N'EXECUTE' ORDER BY 1;
                    """;
                await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                while (await reader.ReadAsync(TestContext.Current.CancellationToken))
                {
                    rows.Add(reader.GetString(0));
                }
            }

            rows.ShouldBe(
                [
                    "compl.AuditEntryNetwork DELETE G", "compl.AuditEntryNetwork SELECT G", "compl.AuditEntryNetwork UPDATE G",
                    "notif.Notification DELETE G", "notif.Notification SELECT G", "notif.Notification UPDATE G",
                    "notif.NotificationDelivery DELETE G", "notif.NotificationDelivery SELECT G", "notif.NotificationDelivery UPDATE G",
                ]);

            // The verification of the migrator expects exactly that: a retired grant given back by hand is a finding that stops the deployment (06 §9.1).
            async Task<IReadOnlyList<string>> FindingsAsync() => await RetentionSignatureReader.FindAsync(
                connection,
                RetentionInventory.Embedded,
                TestDatabase.Classification,
                await TableCatalogReader.ReadAsync(connection, null, TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken);
            (await FindingsAsync()).ShouldBeEmpty("control: the database as the migrator left it");
            await AppendOnlyTests.ExecuteAsync(connection, "GRANT DELETE ON [time].PunchLocation TO jornada_retention_role;");
            (await FindingsAsync()).ShouldContain(finding => finding.Contains("jornada_retention_role", StringComparison.Ordinal)
                && finding.Contains("time.PunchLocation", StringComparison.Ordinal) && finding.Contains("DELETE", StringComparison.Ordinal));
            await AppendOnlyTests.ExecuteAsync(connection, "REVOKE DELETE ON [time].PunchLocation FROM jornada_retention_role;");
        }

        await using var login = new SqlConnection(await RetentionReadsTests.LoginAsync(database));
        await login.OpenAsync(TestContext.Current.CancellationToken);
        await AppendOnlyTests.ExecuteAsync(login, $"EXEC sys.sp_set_session_context @key = N'TenantId', @value = '{TestDatabase.TenantA.Value}', @read_only = 1;");
        foreach (var (table, column) in Retired)
        {
            foreach (var statement in new[]
            {
                $"SELECT TOP (1) {column} FROM {table};", $"UPDATE {table} SET {column} = {column} WHERE 1 = 0;", $"DELETE FROM {table} WHERE 1 = 0;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(login, statement))).Number.ShouldBe(229, statement);
            }
        }

        // Control: the three tables that keep the grant (their consumers are in the note, §36), and a signed procedure, which needs no grant of the role on its
        // tables (its certificate brings them).
        foreach (var table in new[] { "compl.AuditEntryNetwork", "notif.Notification", "notif.NotificationDelivery" })
        {
            (await AppendOnlyTests.ExecuteAsync(login, $"DELETE FROM {table} WHERE 1 = 0;")).ShouldBe(0, table);
        }

        await using var find = login.CreateCommand();
        find.CommandText = "EXEC retention.usp_FindEmployeeAccount @TenantId = @tenant, @EmployeeId = @employee;";
        find.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        find.Parameters.AddWithValue("@employee", Guid.CreateVersion7());
        await using var found = await find.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        (await found.ReadAsync(TestContext.Current.CancellationToken)).ShouldBeFalse("the procedure runs for the login and finds no account of an unknown worker");
    }
}
