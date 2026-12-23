using System.Diagnostics;
using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-048 (SEC-002, 06 §4.3 points 1 and 7): every table with <c>TenantId</c> has one filter and three block predicates (a history table, the filter), the
/// migrator regenerates the policy for a new table, and a hole fails the migrator and therefore the deployment.
/// </summary>
public sealed class RlsCoverageTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_the_migrator_covers_every_tenant_table_with_one_filter_and_three_block_predicates()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withLedger: true, withDataKeys: true, withNotifications: true);
        await using var connection = await database.OpenAsync();

        (await PredicatesOfAsync(connection, "sample.SampleRecord")).ShouldBe(["BLOCK AFTER INSERT", "BLOCK AFTER UPDATE", "BLOCK BEFORE UPDATE", "FILTER"], ignoreOrder: true);

        // The chains of integ, the heads of the audit logs and the audit log of compl (BLK-F1-003), the daily anchors with their roots (BLK-F1-015), and the
        // notifications with their deliveries (BLK-F1-021 part 21b), and the state of the reconciliation of the escalated notices (part 21g-2), are covered by
        // introspection like any module: no SQL lists them.
        foreach (var table in new[]
        {
            "integ.ChainHead", "integ.LedgerEntry", "integ.AuditChainHead", "integ.DailyAnchor", "integ.DailyMerkleRoot", "compl.AuditEntry", "compl.AuditEntryNetwork",
            "notif.Notification", "notif.NotificationDelivery", "notif.MissingPunchReconciliation",
        })
        {
            (await PredicatesOfAsync(connection, table)).ShouldBe(["BLOCK AFTER INSERT", "BLOCK AFTER UPDATE", "BLOCK BEFORE UPDATE", "FILTER"], ignoreOrder: true, table);
        }

        (await RlsCoverageReader.FindUncoveredAsync(connection, TestContext.Current.CancellationToken)).ShouldBeEmpty();
        (await RlsCoverageReader.FindUnlistedExemptAsync(connection, TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_a_table_created_after_the_migrator_is_a_hole_in_the_gate_until_the_migrator_runs_again_and_covers_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await ExecuteAsync(connection, "CREATE TABLE sample.Later (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);");

        (await RlsCoverageReader.FindUncoveredAsync(connection, TestContext.Current.CancellationToken)).ShouldBe(["sample.Later"], "a table with TenantId that the policy does not cover is a hole");

        await new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        (await PredicatesOfAsync(connection, "sample.Later")).Count.ShouldBe(4, "the migrator regenerates the policy by introspection: no SQL was written for the new table");
    }

    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_a_table_with_the_filter_but_without_the_block_predicates_is_a_hole()
    {
        // A filter alone hides the rows of other tenants but lets a session insert or move rows into them: the gate wants the three blocks too.
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await ExecuteAsync(connection, "CREATE TABLE sample.FilterOnly (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);");
        await ExecuteAsync(connection, "ALTER SECURITY POLICY Security.TenantIsolation ADD FILTER PREDICATE Security.fn_TenantPredicate(TenantId) ON sample.FilterOnly;");

        (await PredicatesOfAsync(connection, "sample.FilterOnly")).ShouldBe(["FILTER"], "control: the table has the filter");
        (await RlsCoverageReader.FindUncoveredAsync(connection, TestContext.Current.CancellationToken)).ShouldBe(["sample.FilterOnly"]);
    }

    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_the_history_table_of_a_temporal_table_gets_the_filter_and_the_table_the_four_predicates_and_a_history_without_the_filter_is_a_hole()
    {
        // SQL Server refuses block predicates on a history table (error 33510) and the history takes no direct DML; reading it is filtered (08 §4.7).
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await ExecuteAsync(connection, """
            CREATE TABLE sample.Setting (
                Id int NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL, Value int NOT NULL,
                ValidFrom datetime2 GENERATED ALWAYS AS ROW START NOT NULL, ValidTo datetime2 GENERATED ALWAYS AS ROW END NOT NULL,
                PERIOD FOR SYSTEM_TIME (ValidFrom, ValidTo))
            WITH (SYSTEM_VERSIONING = ON (HISTORY_TABLE = sample.SettingHistory));
            """);

        await new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);

        (await PredicatesOfAsync(connection, "sample.Setting")).Count.ShouldBe(4);
        (await PredicatesOfAsync(connection, "sample.SettingHistory")).ShouldBe(["FILTER"]);
        (await RlsCoverageReader.FindUncoveredAsync(connection, TestContext.Current.CancellationToken)).ShouldBeEmpty();

        // Without its filter, the history shows the past rows of every tenant: the gate must see a history table too, not skip it.
        await ExecuteAsync(connection, "ALTER SECURITY POLICY Security.TenantIsolation DROP FILTER PREDICATE ON sample.SettingHistory;");
        (await RlsCoverageReader.FindUncoveredAsync(connection, TestContext.Current.CancellationToken)).ShouldBe(["sample.SettingHistory"]);
    }

    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_a_predicate_of_another_function_or_on_another_column_is_not_coverage()
    {
        // The gate wants exactly Security.fn_TenantPredicate(TenantId): a function of the same name in another schema, one whose name starts the same, or the
        // right function on another column leave the table without isolation by its TenantId, even with the four predicates in an enabled policy.
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await ExecuteAsync(connection, """
            CREATE TABLE sample.OtherSchema (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);
            CREATE TABLE sample.OtherName (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);
            CREATE TABLE sample.OtherColumn (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL, OwnerTenantId uniqueidentifier NOT NULL);
            """);
        await ExecuteAsync(connection, "EXEC (N'CREATE FUNCTION dbo.fn_TenantPredicate(@TenantId uniqueidentifier) RETURNS TABLE WITH SCHEMABINDING AS RETURN SELECT 1 AS Allowed;');");
        await ExecuteAsync(connection, "EXEC (N'CREATE FUNCTION Security.fn_TenantPredicateAll(@TenantId uniqueidentifier) RETURNS TABLE WITH SCHEMABINDING AS RETURN SELECT 1 AS Allowed;');");
        await ExecuteAsync(connection, "CREATE SECURITY POLICY dbo.Lookalike "
            + AllFourPredicates("dbo.fn_TenantPredicate", "TenantId", "sample.OtherSchema") + ", "
            + AllFourPredicates("Security.fn_TenantPredicateAll", "TenantId", "sample.OtherName") + ", "
            + AllFourPredicates("Security.fn_TenantPredicate", "OwnerTenantId", "sample.OtherColumn")
            + " WITH (STATE = ON);");

        (await PredicatesOfAsync(connection, "sample.OtherColumn")).Count.ShouldBe(4, "control: the look-alike policy is enabled with the four predicates");
        (await RlsCoverageReader.FindUncoveredAsync(connection, TestContext.Current.CancellationToken))
            .ShouldBe(["sample.OtherColumn", "sample.OtherName", "sample.OtherSchema"], ignoreOrder: true);
    }

    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_a_disabled_policy_covers_nothing_and_every_tenant_table_is_a_hole()
    {
        // A policy switched off keeps its predicates in the catalog but enforces none of them: the gate counts only the predicates of an enabled policy.
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await ExecuteAsync(connection, "ALTER SECURITY POLICY Security.TenantIsolation WITH (STATE = OFF);");

        (await RlsCoverageReader.FindUncoveredAsync(connection, TestContext.Current.CancellationToken))
            .ShouldBe(["sample.SampleCorrection", "sample.SampleEvent", "sample.SampleRecord"], ignoreOrder: true);
    }

    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_a_table_with_tenant_in_an_exempt_schema_that_06_does_not_list_fails_the_migrator_and_a_listed_one_does_not()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await ExecuteAsync(connection, "EXEC (N'CREATE SCHEMA plat');");
        await ExecuteAsync(connection, "CREATE TABLE plat.Subscription (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);");
        await new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);

        await ExecuteAsync(connection, "CREATE TABLE plat.Unlisted (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);");
        var failure = await Should.ThrowAsync<SecurityGateException>(
            () => new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken));

        failure.UnlistedExempt.ShouldBe(["plat.Unlisted"]);
        failure.Uncovered.ShouldBeEmpty();
        failure.Message.ShouldContain("06 §4.2");
    }

    [Fact]
    [Trait("TST", "TST-048")]
    public async Task SEC_002_the_migrator_process_exits_with_zero_on_a_covered_database_and_non_zero_when_a_gate_fails()
    {
        // The deployment runs the migrator as a process and stops on a non-zero exit code (ADR-016). The process uses the classification embedded in the
        // product, which lists the business tables the blocks created (db/security/table-classes.json).
        var connectionString = await sql.CreateDatabaseAsync();
        try
        {
            (await RunMigratorAsync(connectionString)).ExitCode.ShouldBe(0);

            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using (var check = connection.CreateCommand())
            {
                check.CommandText = "SELECT COUNT(*) FROM sys.tables WHERE SCHEMA_NAME(schema_id) = N'outbox' AND name IN (N'OutboxMessage', N'InboxMessage');";
                ((int)(await check.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ShouldBe(2, "the migrator process applied the migration of the outbox schema (06 §9.1)");
            }

            await ExecuteAsync(connection, "IF SCHEMA_ID(N'outbox') IS NULL EXEC (N'CREATE SCHEMA outbox');");
            await ExecuteAsync(connection, "CREATE TABLE outbox.Unlisted (Id bigint NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);");
            var unlisted = await RunMigratorAsync(connectionString);
            unlisted.ExitCode.ShouldNotBe(0);
            unlisted.Output.ShouldContain("outbox.Unlisted");

            await ExecuteAsync(connection, "DROP TABLE outbox.Unlisted; IF SCHEMA_ID(N'org') IS NULL EXEC (N'CREATE SCHEMA org');");
            await ExecuteAsync(connection, "CREATE TABLE org.Unclassified (Id uniqueidentifier NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL);");
            var unclassified = await RunMigratorAsync(connectionString);
            unclassified.ExitCode.ShouldNotBe(0, "a business table that table-classes.json does not classify fails the deployment (06 §5.1)");
            unclassified.Output.ShouldContain("org.Unclassified");
        }
        finally
        {
            await sql.DropDatabaseAsync(connectionString);
        }
    }

    private static string AllFourPredicates(string function, string column, string table) =>
        $"ADD FILTER PREDICATE {function}({column}) ON {table}, "
        + $"ADD BLOCK PREDICATE {function}({column}) ON {table} AFTER INSERT, "
        + $"ADD BLOCK PREDICATE {function}({column}) ON {table} AFTER UPDATE, "
        + $"ADD BLOCK PREDICATE {function}({column}) ON {table} BEFORE UPDATE";

    [Fact]
    public async Task The_migrations_history_table_of_a_module_is_not_a_business_table_to_classify()
    {
        // Each module context keeps <schema>.__EFMigrationsHistory (06 §9.1): the migrator writes it and the application gets no permission on it.
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();
        await ExecuteAsync(connection, "CREATE TABLE sample.__EFMigrationsHistory (MigrationId nvarchar(150) NOT NULL PRIMARY KEY, ProductVersion nvarchar(32) NOT NULL);");
        await ExecuteAsync(connection, "CREATE TABLE sample.Unlisted (Id int NOT NULL PRIMARY KEY);");

        var failure = await Should.ThrowAsync<SecurityGateException>(
            () => new DatabaseMigrator([], TestDatabase.Classification).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken));

        failure.Unclassified.ShouldBe(["sample.Unlisted"], "control: another unclassified table of the schema still fails; the history table does not");
    }

    internal static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    internal static async Task<List<string>> PredicatesOfAsync(SqlConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.predicate_type_desc + CASE WHEN p.operation_desc IS NULL THEN N'' ELSE N' ' + p.operation_desc END
            FROM sys.security_predicates AS p
            JOIN sys.security_policies AS sp ON sp.object_id = p.object_id AND sp.is_enabled = 1
            WHERE p.target_object_id = OBJECT_ID(@table);
            """;
        command.Parameters.AddWithValue("@table", table);
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    // The build output of the migrator itself (what the pipeline runs), not its copy next to this test assembly: this project carries the ASP.NET Core shared
    // framework (it hosts Jornada.Identity), so the copy lacks the Microsoft.Extensions.Hosting assemblies the migrator brings as packages.
    private static string MigratorAssembly()
    {
        var output = new DirectoryInfo(Path.GetDirectoryName(typeof(MigratorHost).Assembly.Location)!); // tests/Jornada.IntegrationTests/bin/<Configuration>/<tfm>
        var root = output;
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Jornada.slnx")))
        {
            root = root.Parent;
        }

        var path = Path.Combine(root.ShouldNotBeNull().FullName, "src", "Hosts", "Jornada.DbMigrator", "bin", output.Parent!.Name, output.Name, "Jornada.DbMigrator.dll");
        File.Exists(path).ShouldBeTrue(path);
        return path;
    }

    internal static async Task<(int ExitCode, string Output)> RunMigratorAsync(string connectionString)
    {
        var start = new ProcessStartInfo("dotnet", [MigratorAssembly()])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["ConnectionStrings__Sql"] = connectionString;
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, await output + await error);
    }
}
