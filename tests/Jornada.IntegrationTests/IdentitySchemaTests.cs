using System.Globalization;
using Jornada.Infrastructure.Identity;
using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The schema <c>identity</c> (06 §3.2, BLK-F0-006) as the migrator leaves it: the users of ASP.NET Core Identity with passkeys, the memberships and the
/// stores of OpenIddict; exempt from row-level security (06 §4.2) and from the classification gate; instants in <c>datetime2(3)</c>; only
/// <c>jornada_identity</c> writes it, and the API reads just the memberships and the directory of the people of a tenant (05 §4.4, UX-098).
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
                "__EFMigrationsHistory", "ActivationCode", "OpenIddictApplications", "OpenIddictAuthorizations", "OpenIddictScopes", "OpenIddictTokens",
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
            """)).ShouldBe(0, "06 §4.2: identity is exempt; TenantMembership and ActivationCode are listed exempt tables");
        (await ScalarAsync(connection, """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = N'identity' AND TABLE_NAME <> N'__EFMigrationsHistory'
              AND (DATA_TYPE IN (N'datetime', N'smalldatetime', N'datetimeoffset', N'date', N'time') OR (DATA_TYPE = N'datetime2' AND DATETIME_PRECISION <> 3));
            """)).ShouldBe(0, "06 §1: instants are datetime2(3) UTC, the LockoutEnd of Identity included");
        (await ScalarAsync(connection, """
            SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = N'identity' AND DATA_TYPE = N'datetime2';
            """)).ShouldBeGreaterThan(0, "control: the schema has instants");
    }

    [Fact]
    public async Task The_states_of_accounts_and_memberships_are_limited_to_their_domain()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();
        const string insertUser = """
            INSERT INTO [identity].[User] (Id, DisplayName, Status, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
            VALUES ('{0}', N'Persona', '{1}', 0, 0, 0, 1, 0);
            """;
        var user = Guid.NewGuid();

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, Guid.NewGuid(), "active"))))
            .Number.ShouldBe(547, "06 §1.1: CK_User_Status, case-sensitive");
        (await AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, user, "Active"))).ShouldBe(1, "control");

        // Every value of the enumerations passes: the CHECK is a list written by hand, and a missing or misspelled value would fail a save in production.
        foreach (var status in Enum.GetNames<UserStatus>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, Guid.NewGuid(), status))).ShouldBe(1, status);
        }

        foreach (var status in Enum.GetNames<MembershipStatus>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, $"INSERT INTO [identity].TenantMembership (UserId, TenantId, Status) VALUES ('{user}', NEWID(), '{status}');"))
                .ShouldBe(1, status);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection,
            $"INSERT INTO [identity].TenantMembership (UserId, TenantId, Status) VALUES ('{user}', NEWID(), 'Activo');"))).Number.ShouldBe(547, "CK_TenantMembership_Status");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection,
            $"INSERT INTO [identity].TenantMembership (UserId, TenantId, Status) VALUES ('{user}', NEWID(), 'active');"))).Number
            .ShouldBe(547, "case-sensitive although the database collation is not: EF could not read 'active' back");
    }

    [Fact]
    public async Task A_mobile_number_is_stored_in_e164_and_belongs_to_one_account()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();
        const string insertUser = """
            INSERT INTO [identity].[User] (Id, DisplayName, Status, PhoneNumber, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
            VALUES (NEWID(), N'Persona', 'Active', {0}, 0, 0, 0, 1, 0);
            """;

        (await AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, "'+525512345678'"))).ShouldBe(1, "control");
        (await AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, "NULL"))).ShouldBe(1, "workers without a mobile");
        (await AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, "NULL"))).ShouldBe(1, "many of them");
        (await AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, "'+14155550100'"))).ShouldBe(1, "another country");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, "'+525512345678'"))))
            .Number.ShouldBe(2601, "PhoneNumberIndex: one account per number");

        foreach (var invalid in new[] { "'5512345678'", "'+05512345678'", "'+52 5512345678'", "'+5255123456²8'", "'+1234567'", "'+525599999999 '" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, string.Format(CultureInfo.InvariantCulture, insertUser, invalid))))
                .Number.ShouldBe(547, "CK_User_PhoneNumber: " + invalid);
        }

        // Under a Windows collation (Latin1_General_100_CI_AS) '²' matches [0-9]; the server of the tests has a SQL collation that refuses it anyway, so the
        // binary collation of both patterns is checked in the definition.
        string definition;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT definition FROM sys.check_constraints WHERE name = N'CK_User_PhoneNumber';";
            definition = (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
        }

        System.Text.RegularExpressions.Regex.Count(definition, @"collate Latin1_General_100_BIN2 like", System.Text.RegularExpressions.RegexOptions.IgnoreCase).ShouldBe(2, definition);
    }

    [Fact]
    public async Task SEC_004_only_the_identity_role_writes_the_schema_and_the_api_reads_just_the_memberships_and_the_directory()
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
            foreach (var statement in (string[])[
                "SELECT TOP (1) MigrationId FROM [identity].__EFMigrationsHistory;",
                "DELETE FROM [identity].__EFMigrationsHistory WHERE 1 = 0;",
                "UPDATE [identity].__EFMigrationsHistory SET ProductVersion = ProductVersion WHERE 1 = 0;",
                "INSERT INTO [identity].__EFMigrationsHistory (MigrationId, ProductVersion) SELECT N'x', N'x' WHERE 1 = 0;",
            ])
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number
                    .ShouldBe(229, "the migrations history is the migrator's, despite the grant on the schema: " + statement);
            }

            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) 1 FROM sample.SampleRecord;"))).Number
                .ShouldBe(229, "nothing outside identity");
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) UserId FROM [identity].TenantMembership;")).ShouldBe(-1, "the BFF lists the tenants of the session");
            (await AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) DisplayName, HasMfa FROM [identity].TenantMemberDirectory;"))
                .ShouldBe(-1, "the administrator of the roles lists the people of the tenant (UX-098)");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) Email FROM [identity].[User];"))).Number
                .ShouldBe(229, "the API never reads the accounts");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) DisplayName FROM [identity].[User];"))).Number
                .ShouldBe(229, "not even the name, outside the view");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) UserId FROM [identity].UserPasskey;"))).Number
                .ShouldBe(229, "nor the passkeys");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, "UPDATE [identity].TenantMemberDirectory SET DisplayName = DisplayName WHERE 1 = 0;"))).Number
                .ShouldBe(229, "nor writes through the view");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [identity].TenantMembership SET Status = Status WHERE 1 = 0;"))).Number
                .ShouldBe(229, "nor writes the memberships");
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_worker"))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) Email FROM [identity].[User];"))).Number.ShouldBe(229);
            (await AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) UserId FROM [identity].TenantMemberDirectory;"))
                .ShouldBe(-1, "the worker does all that the API does (020_roles.sql), the directory included, never the contact");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "SELECT TOP (1) PhoneNumber FROM [identity].[User];"))).Number
                .ShouldBe(229, "nor the phone");
        }
    }

    [Fact]
    public async Task The_directory_of_a_tenant_gives_the_name_the_membership_the_employee_and_the_second_factor_never_the_contact()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withIdentity: true);
        await using var connection = await database.OpenAsync();
        (await NamesAsync(connection, "SELECT c.name FROM sys.columns AS c WHERE c.object_id = OBJECT_ID(N'[identity].TenantMemberDirectory');")).ShouldBe(
            ["TenantId", "UserId", "DisplayName", "Status", "EmployeeId", "HasMfa"],
            ignoreOrder: true,
            "never the e-mail, the phone, the password, the security stamp or the keys");

        var tenant = Guid.NewGuid();
        var employee = Guid.NewGuid();
        var (plain, authenticator, passkey, elsewhere) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO [identity].[User] (Id, DisplayName, Email, Status, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
            VALUES ('{plain}', N'Ana López', N'ana@example.test', 'Active', 1, 0, 0, 1, 0),
                   ('{authenticator}', N'Beto Ruiz', NULL, 'Active', 0, 0, 1, 1, 0),
                   ('{passkey}', N'Carla Díaz', NULL, 'Active', 0, 0, 0, 1, 0),
                   ('{elsewhere}', N'Dora Gil', NULL, 'Active', 0, 0, 1, 1, 0);
            INSERT INTO [identity].UserPasskey (CredentialId, UserId, Data) VALUES (0x0102, '{passkey}', N'data');
            INSERT INTO [identity].TenantMembership (UserId, TenantId, EmployeeId, Status)
            VALUES ('{plain}', '{tenant}', '{employee}', 'Active'),
                   ('{authenticator}', '{tenant}', NULL, 'Suspended'),
                   ('{passkey}', '{tenant}', NULL, 'Invited'),
                   ('{elsewhere}', NEWID(), NULL, 'Active');
            """);

        (await NamesAsync(connection, $"""
            SELECT CONCAT(DisplayName, N'|', Status, N'|', COALESCE(CONVERT(nvarchar(36), EmployeeId), N'-'), N'|', HasMfa)
            FROM [identity].TenantMemberDirectory WHERE TenantId = '{tenant}' ORDER BY DisplayName;
            """)).ShouldBe(
            [
                $"Ana López|Active|{employee.ToString().ToUpperInvariant()}|0",
                "Beto Ruiz|Suspended|-|1",
                "Carla Díaz|Invited|-|1",
            ],
            "an authenticator app or a passkey is a second factor; a person of another tenant is not in this one");
    }

    private static async Task<List<string>> NamesAsync(SqlConnection connection, string sqlText)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sqlText;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            names.Add(reader.GetString(0));
        }

        return names;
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
