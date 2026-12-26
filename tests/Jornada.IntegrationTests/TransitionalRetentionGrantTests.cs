using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The frozen transitional grant of <c>jornada_retention_role</c> (PA-107, resolution of the owner of 23-dic-2026 on #515; 06 §8), retired in two cuts:
/// nine tables in part 33g-1f-2a and the last three (<c>compl.AuditEntryNetwork</c>, <c>notif.Notification</c>, <c>notif.NotificationDelivery</c>) in part
/// 33g-1f-2b (open questions 118 and 120, #525 and #527). <see cref="PermissionScriptBuilder.TransitionalRetentionTables"/> stays as an empty frozen set: the
/// role has direct DML on no table. It reads <c>sys.database_permissions</c> directly and does not depend on the signed procedures or their verification,
/// so it stays when the signing of 33g-1a is reverted (rollback, note §29).
/// </summary>
[Trait("TST", "TST-119")]
public sealed class TransitionalRetentionGrantTests(SqlServerFixture sql)
{
    // The twelve tables of PA-107, each with a column of it: nine retired in part 33g-1f-2a and three in part 33g-1f-2b.
    private static readonly (string Table, string Column)[] Retired =
    [
        ("att.AttendanceNote", "Text"), ("notif.MissingPunchEscalationNotice", "Attempts"), ("notif.MissingPunchReconciliation", "Attempts"),
        ("org.KioskPairingCode", "UsedAtUtc"), ("req.RequestNote", "Text"), ("time.EmployeePunchState", "WorkState"), ("time.PunchLocation", "AccuracyM"),
        ("time.PunchNetwork", "UserAgent"), ("time.PunchNote", "Text"), ("compl.AuditEntryNetwork", "UserAgent"), ("notif.Notification", "ReadAtUtc"),
        ("notif.NotificationDelivery", "Attempts"),
    ];

    [Fact]
    public async Task SEC_004_no_suppressible_table_gets_direct_dml_and_a_grant_given_back_by_hand_is_revoked_by_the_next_deployment()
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

        PermissionScriptBuilder.TransitionalRetentionTables.ShouldBeEmpty("the frozen list is empty since part 33g-1f-2b");
        foreach (var table in new[] { "notif.Notification", "notif.NotificationDelivery", "time.PunchNote" })
        {
            (await RoleOn(table)).ShouldBeEmpty($"{table}: a Suppressible table that left the list has no direct DML");
        }

        await Migrate(Reclassified("sample.SampleRecord", TableClass.Suppressible)); // a new Suppressible table
        (await RoleOn("sample.SampleRecord")).ShouldBeEmpty("a table that is not in the frozen list never gets direct DML");

        await Migrate(Reclassified("notif.Notification", TableClass.Mutable)); // reclassified out of Suppressible, and back
        (await RoleOn("notif.Notification")).ShouldBeEmpty("a reclassified table gets nothing");
        await Migrate(TestDatabase.Classification);
        (await RoleOn("notif.Notification")).ShouldBeEmpty("back in the classification of the product, still nothing");

        // N-1 -> N: the database as the code of part 33g-1f-2a left it (the three permissions on the two tables of notif of this database), deployed by this
        // code, loses them, and a second deployment is idempotent. A residual grant on any other table does not survive the next deployment either.
        foreach (var table in new[] { "notif.Notification", "notif.NotificationDelivery" })
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"GRANT SELECT, UPDATE, DELETE ON {table} TO jornada_retention_role;");
            (await RoleOn(table)).ShouldBe(["DELETE", "SELECT", "UPDATE"], $"{table}: the state N-1");
        }

        await AppendOnlyTests.ExecuteAsync(connection, "GRANT DELETE ON sample.SampleRecord TO jornada_retention_role;");
        foreach (var deployment in new[] { 1, 2 })
        {
            await Migrate(TestDatabase.Classification);
            foreach (var table in new[] { "notif.Notification", "notif.NotificationDelivery", "sample.SampleRecord" })
            {
                (await RoleOn(table)).ShouldBeEmpty($"{table}: revoked by the deployment {deployment}");
            }
        }
    }

    /// <summary>
    /// The retirement of parts 33g-1f-2a and 33g-1f-2b (note of BLK-F1-033, §36 and §37): none of the twelve tables of PA-107 keeps the grant, and a real
    /// login of the role, with nothing else, gets 229 on every one, for reading, updating and deleting. The signed procedures, which carry their permissions
    /// in their certificates, still run for that login; the suppression of the location and the network of a punch by an ARCO request with that login is in
    /// <c>RetentionSuppressionTests</c> and <c>RetentionHoldCoverageTests</c>, and the boundary of the notifications in <c>NotificationRetentionTests</c>.
    /// </summary>
    [Fact]
    public async Task SEC_004_the_retired_transitional_grants_are_gone_for_a_real_login_of_the_role_and_its_signed_procedures_still_run()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true, withAttendance: true, withRequests: true, withNotifications: true);
        PermissionScriptBuilder.TransitionalRetentionTables.ShouldBeEmpty();

        // What the catalog says the role holds: EXECUTE procedure by procedure, and nothing else.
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

            rows.ShouldBeEmpty("no permission of the role but EXECUTE");

            // The verification of the migrator expects exactly that: a retired grant given back by hand is a finding that stops the deployment (06 §9.1).
            async Task<IReadOnlyList<string>> FindingsAsync() => await RetentionSignatureReader.FindAsync(
                connection,
                RetentionInventory.Embedded,
                TestDatabase.Classification,
                await TableCatalogReader.ReadAsync(connection, null, TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken);
            (await FindingsAsync()).ShouldBeEmpty("control: the database as the migrator left it");
            foreach (var (table, permission) in new[] { ("[time].PunchLocation", "DELETE"), ("compl.AuditEntryNetwork", "DELETE"), ("notif.Notification", "SELECT"), ("notif.NotificationDelivery", "UPDATE") })
            {
                await AppendOnlyTests.ExecuteAsync(connection, $"GRANT {permission} ON {table} TO jornada_retention_role;");
                var name = table.Replace("[", string.Empty, StringComparison.Ordinal).Replace("]", string.Empty, StringComparison.Ordinal);
                (await FindingsAsync()).ShouldContain(
                    finding => finding.Contains("jornada_retention_role", StringComparison.Ordinal) && finding.Contains(name, StringComparison.Ordinal)
                        && finding.Contains(permission, StringComparison.Ordinal),
                    $"{name} {permission}");
                await AppendOnlyTests.ExecuteAsync(connection, $"REVOKE {permission} ON {table} FROM jornada_retention_role;");
            }

            (await FindingsAsync()).ShouldBeEmpty("revoked again");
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

        // Control: a signed procedure, which needs no grant of the role on its tables (its certificate brings them).
        await using var find = login.CreateCommand();
        find.CommandText = "EXEC retention.usp_FindEmployeeAccount @TenantId = @tenant, @EmployeeId = @employee;";
        find.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
        find.Parameters.AddWithValue("@employee", Guid.CreateVersion7());
        await using var found = await find.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        (await found.ReadAsync(TestContext.Current.CancellationToken)).ShouldBeFalse("the procedure runs for the login and finds no account of an unknown worker");
    }
}
