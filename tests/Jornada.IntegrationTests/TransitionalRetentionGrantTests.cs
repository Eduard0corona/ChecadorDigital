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
    [Fact]
    public async Task SEC_004_a_new_suppressible_table_gets_no_direct_dml_and_a_table_classified_out_of_suppressible_loses_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true, withPunches: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        Task Migrate(TableClassification classification) =>
            new DatabaseMigrator([new PlatformSchemaMigration(), new IdentitySchemaMigration()], classification)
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
        (await RoleOn("time.PunchNote")).ShouldBe(["DELETE", "SELECT", "UPDATE"], "control: a listed Suppressible table keeps the transitional grant");

        await Migrate(Reclassified("sample.SampleRecord", TableClass.Suppressible)); // a new Suppressible table
        (await RoleOn("sample.SampleRecord")).ShouldBeEmpty("a table that is not in the frozen list never gets direct DML");

        await Migrate(Reclassified("time.PunchNote", TableClass.Mutable)); // listed, but no longer Suppressible
        (await RoleOn("time.PunchNote")).ShouldBeEmpty("a table classified out of Suppressible loses the transitional grant");

        await Migrate(TestDatabase.Classification);
        (await RoleOn("time.PunchNote")).ShouldBe(["DELETE", "SELECT", "UPDATE"], "back in the classification of the product");

        // A residual grant on any other table does not survive the next deployment.
        await AppendOnlyTests.ExecuteAsync(connection, "GRANT DELETE ON sample.SampleRecord TO jornada_retention_role;");
        (await RoleOn("sample.SampleRecord")).ShouldBe(["DELETE"]);
        await Migrate(TestDatabase.Classification);
        (await RoleOn("sample.SampleRecord")).ShouldBeEmpty("the next deployment revokes it");
    }
}
