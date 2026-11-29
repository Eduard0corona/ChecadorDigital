using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The schema <c>identity</c> (06 §3.2, BLK-F0-006) as the migrator leaves it: the users of ASP.NET Core Identity with passkeys, the memberships and the
/// stores of OpenIddict; exempt from row-level security (06 §4.2) and from the classification gate; instants in <c>datetime2(3)</c>; only
/// <c>jornada_identity</c> writes it and the API reads just the memberships (05 §4.4).
/// </summary>
public sealed class IdentitySchemaTests(SqlServerFixture sql)
{
    [Fact]
    public async Task The_migrator_creates_the_users_with_passkeys_the_memberships_and_the_stores_of_openiddict()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();

        (await TablesAsync(connection)).ShouldBe(
            [
                "__EFMigrationsHistory", "OpenIddictApplications", "OpenIddictAuthorizations", "OpenIddictScopes", "OpenIddictTokens",
                "TenantMembership", "User", "UserClaim", "UserLogin", "UserPasskey", "UserToken",
            ],
            ignoreOrder: true,
            "06 §3.2: without the Role and UserRole tables of Identity, whose roles live in org.RoleAssignment");
    }

    [Fact]
    public async Task The_schema_has_no_row_level_security_and_its_instants_are_datetime2_3()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();

        (await ScalarAsync(connection, """
            SELECT COUNT(*) FROM sys.security_predicates AS p JOIN sys.tables AS t ON t.object_id = p.target_object_id
            WHERE SCHEMA_NAME(t.schema_id) = N'identity';
            """)).ShouldBe(0, "06 §4.2: identity is exempt; TenantMembership is a listed exempt table");
        (await ScalarAsync(connection, """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = N'identity' AND TABLE_NAME <> N'__EFMigrationsHistory' AND DATA_TYPE = N'datetime2' AND DATETIME_PRECISION <> 3;
            """)).ShouldBe(0, "06 §1: instants are datetime2(3)");
        (await ScalarAsync(connection, """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = N'identity' AND DATA_TYPE = N'datetime2';
            """)).ShouldBeGreaterThan(0, "control: the schema has instants");
    }

    [Fact]
    public async Task SEC_004_only_the_identity_role_writes_the_schema_and_the_api_reads_just_the_memberships()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_identity", "jornada_identity_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_worker", "jornada_worker_role");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_identity"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE [identity].[User] SET DisplayName = DisplayName WHERE 1 = 0;")).ShouldBe(0, "the identity host writes its schema");
            (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [identity].OpenIddictTokens WHERE 1 = 0;")).ShouldBe(0, "and prunes the tokens of OpenIddict");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "ALTER TABLE [identity].[User] ADD Tampered int NULL;"))).Number
                .ShouldBe(1088, "no DDL: the migrator owns the schema (SEC-004)");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) 1 FROM sample.SampleRecord;"))).Number
                .ShouldBe(229, "nothing outside identity");
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) UserId FROM [identity].TenantMembership;")).ShouldBe(-1, "the BFF lists the tenants of the session");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) Email FROM [identity].[User];"))).Number
                .ShouldBe(229, "the API never reads the accounts");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [identity].TenantMembership SET Status = Status WHERE 1 = 0;"))).Number
                .ShouldBe(229, "nor writes the memberships");
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_worker"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) Email FROM [identity].[User];"))).Number.ShouldBe(229);
        }
    }

    private static async Task<List<string>> TablesAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT t.name FROM sys.tables AS t WHERE SCHEMA_NAME(t.schema_id) = N'identity';";
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string sqlText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        return Convert.ToInt32(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken), System.Globalization.CultureInfo.InvariantCulture);
    }
}
