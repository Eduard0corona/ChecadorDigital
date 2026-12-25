using Jornada.DbMigrator;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The signed procedures of <c>retention</c> with the real permissions the migrator gives (06 §8, §9.1; ADR-IMP-015; BLK-F1-033 part 33g-1a): the schema of
/// its dedicated owner, the certificate made and thrown away by the signing step, the verification that stops the deployment, and the first procedure,
/// the account of a worker in <c>identity.TenantMembership</c> (no row-level security). Every case runs as a member of <c>jornada_retention_role</c> with
/// the permissions of the deployment, never with those of a test helper. The cases of TST-119 that need the procedures of later parts (e), (f), (j), (k)
/// and the absence of the transitional grants are not here (the retirement of part 33g-1f-2a is in <c>TransitionalRetentionGrantTests</c>).
/// </summary>
[Trait("TST", "TST-119")]
public sealed class RetentionSignatureTests(SqlServerFixture sql)
{
    private const string Procedure = "retention.usp_FindEmployeeAccount";
    private const string Certificate = "retention_sign_account_read";
    private const string RetentionUser = "test_retention";

    private static readonly Guid EmployeeA = Guid.Parse("0199a000-0000-7000-8000-0000000000e1");
    private static readonly Guid UserA = Guid.Parse("0199a000-0000-7000-8000-0000000000a1");
    private static readonly Guid EmployeeB = Guid.Parse("0199b000-0000-7000-8000-0000000000e2");
    private static readonly Guid UserB = Guid.Parse("0199b000-0000-7000-8000-0000000000b1");
    private static readonly Guid UserBOfEmployeeA = Guid.Parse("0199b000-0000-7000-8000-0000000000b2");

    // 06 §8 and TST-119 (h): the objects of PA-021-19 and of the 22-dic-2026 resolution that the role never reaches directly.
    private static readonly string[] Unreachable =
    [
        "identity.TenantMembership", "compl.RetentionRun", "compl.ArcoRequest", "compl.ArcoResolution", "compl.ArcoCommandRun", "compl.LegalHold",
        "compl.LegalHoldCategory", "compl.PurgeLogEntry", "compl.AuditEntry", "integ.AuditChainHead", "org.Employee", "org.EmployeeAssignment", "org.Employment",
        "time.PunchLocation", "time.PunchNetwork", "time.PunchNote", "time.EmployeePunchState", "notif.MissingPunchEscalationNotice",
        "notif.Notification", "notif.NotificationDelivery", "compl.AuditEntryNetwork",
    ];

    [Fact]
    public async Task SEC_004_retention_belongs_to_its_dedicated_owner_and_the_role_and_the_certificate_hold_only_what_the_inventory_says()
    {
        await using var database = await CreateAsync(withPunches: true, withNotifications: true);
        await using var connection = await database.OpenAsync();
        var catalog = await TableCatalogReader.ReadAsync(connection, null, TestContext.Current.CancellationToken);
        List<string> suppressible = [.. Suppressible.Where(catalog.ContainsKey)];
        suppressible.ShouldContain("notif.Notification", "control: the Suppressible tables of this database, none of which keeps the transitional grant");
        suppressible.ShouldContain("notif.NotificationDelivery");
        suppressible.ShouldContain("time.PunchNote");
        TestDatabase.Classification.Rules.Values.Where(PermissionScriptBuilder.HasTransitionalGrant).ShouldBeEmpty("parts 33g-1f-2a and 33g-1f-2b");

        // The owner: a user without login, not dbo, in no role, with no permission of its own and none on it.
        (await RowsAsync(connection, """
            SELECT p.name, p.type, CONVERT(nvarchar(8), p.authentication_type), CONVERT(nvarchar(8), p.principal_id)
            FROM sys.schemas AS s JOIN sys.database_principals AS p ON p.principal_id = s.principal_id WHERE s.name = N'retention';
            """)).ShouldHaveSingleItem().Split('|').ShouldSatisfyAllConditions(
            row => row[0].ShouldBe("jornada_retention_owner"),
            row => row[1].ShouldBe("S"),
            row => row[2].ShouldBe("0", "authentication NONE: without login"),
            row => row[3].ShouldNotBe("1", "not dbo"));
        (await RowsAsync(connection, """
            SELECT N'member of ' + USER_NAME(role_principal_id) FROM sys.database_role_members WHERE member_principal_id = USER_ID(N'jornada_retention_owner')
            UNION ALL SELECT N'holds ' + permission_name FROM sys.database_permissions WHERE grantee_principal_id = USER_ID(N'jornada_retention_owner')
            UNION ALL SELECT USER_NAME(grantee_principal_id) + N' holds ' + permission_name + N' on it' FROM sys.database_permissions
                      WHERE class = 4 AND major_id = USER_ID(N'jornada_retention_owner');
            """)).ShouldBeEmpty();
        (await RowsAsync(connection, "SELECT name FROM sys.objects WHERE schema_id = SCHEMA_ID(N'retention') AND principal_id IS NOT NULL;")).ShouldBeEmpty(
            "every object of retention is of the owner of the schema");

        // The role: EXECUTE on the procedure, without grant option, and nothing else: the transitional difference of 06 §8 is retired since part 33g-1f-2b,
        // so nothing on a Suppressible table, on the schema, on its owner or on any other object.
        var role = await PermissionsAsync(connection, "jornada_retention_role");
        role.ShouldBe([$"{Procedure} EXECUTE G"]);
        foreach (var table in suppressible)
        {
            role.ShouldNotContain(permission => permission.StartsWith(table + " ", StringComparison.Ordinal), table);
        }
        foreach (var target in Unreachable)
        {
            role.ShouldNotContain(permission => permission.StartsWith(target + " ", StringComparison.Ordinal), target);
        }

        // The user of the certificate: exactly the three columns of the inventory, not even CONNECT. The private key is gone.
        (await PermissionsAsync(connection, Certificate)).ShouldBe(
            ["identity.TenantMembership(EmployeeId) SELECT G", "identity.TenantMembership(TenantId) SELECT G", "identity.TenantMembership(UserId) SELECT G"],
            ignoreOrder: true);
        (await RowsAsync(connection, $"SELECT pvt_key_encryption_type FROM sys.certificates WHERE name = N'{Certificate}';")).ShouldBe(["NA"]);

        // The signature: by its certificate, valid for the current definition.
        (await RowsAsync(connection, $"""
            SELECT c.name, CONVERT(nvarchar(1), IS_OBJECTSIGNED('OBJECT', cp.major_id, 'certificate', cp.thumbprint))
            FROM sys.crypt_properties AS cp JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint WHERE cp.major_id = OBJECT_ID(N'{Procedure}');
            """)).ShouldBe([$"{Certificate}|1"]);

        (await FindingsAsync(connection)).ShouldBeEmpty("the verification of the migrator agrees");
    }

    [Fact]
    public async Task SEC_002_the_account_procedure_returns_only_the_rows_of_the_tenant_of_the_session_and_fails_without_it_or_with_another()
    {
        await using var database = await CreateAsync();
        await using var tenantA = await database.OpenAsync(TestDatabase.TenantA);
        await using var tenantB = await database.OpenAsync(TestDatabase.TenantB);
        await using var noTenant = await database.OpenAsync();

        await using (DatabasePermissionsTests.ImpersonateAsync(tenantA, RetentionUser))
        {
            (await Should.ThrowAsync<SqlException>(() => RowsAsync(tenantA, "SELECT UserId FROM [identity].TenantMembership;"))).Number
                .ShouldBe(229, "the role does not read the table directly");
            (await FindAsync(tenantA, TestDatabase.TenantA, EmployeeA)).ShouldBe([$"{TestDatabase.TenantA.Value}|{EmployeeA}|{UserA}"]);
            (await FindAsync(tenantA, TestDatabase.TenantA, EmployeeB)).ShouldBeEmpty("the worker of B is not of A");
            (await Should.ThrowAsync<SqlException>(() => FindAsync(tenantA, TestDatabase.TenantB, EmployeeA))).Number
                .ShouldBe(52000, "with the context of A, the tenant of B fails before reading");
            (await Should.ThrowAsync<SqlException>(() => FindAsync(tenantA, TestDatabase.TenantB, EmployeeB))).Number.ShouldBe(52000);
            (await Should.ThrowAsync<SqlException>(() => FindAsync(tenantA, null, EmployeeA))).Number.ShouldBe(52001);
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(tenantB, RetentionUser))
        {
            (await FindAsync(tenantB, TestDatabase.TenantB, EmployeeA)).ShouldBe(
                [$"{TestDatabase.TenantB.Value}|{EmployeeA}|{UserBOfEmployeeA}"], "the same id in B gives the account of B only");
            (await FindAsync(tenantB, TestDatabase.TenantB, EmployeeB)).ShouldBe([$"{TestDatabase.TenantB.Value}|{EmployeeB}|{UserB}"]);
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(noTenant, RetentionUser))
        {
            (await Should.ThrowAsync<SqlException>(() => FindAsync(noTenant, TestDatabase.TenantA, EmployeeA))).Number
                .ShouldBe(52000, "without a context of tenant it fails without rows");
        }

        // Another identity of the application cannot run it.
        await DatabasePermissionsTests.CreateUserInRoleAsync(tenantA, "test_api", "jornada_app_role");
        await using (DatabasePermissionsTests.ImpersonateAsync(tenantA, "test_api"))
        {
            (await Should.ThrowAsync<SqlException>(() => FindAsync(tenantA, TestDatabase.TenantA, EmployeeA))).Number.ShouldBe(229);
        }
    }

    [Fact]
    public async Task SEC_004_a_retention_procedure_without_its_signature_or_changed_after_signing_reaches_no_table_and_stops_the_deployment()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        // Changed after signing (by the deployment identity, with the same text): SQL Server drops the signature, and the ownership chain is broken.
        await AppendOnlyTests.ExecuteAsync(connection, RetentionInventory.Embedded.Definitions[Procedure]);
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            (await Should.ThrowAsync<SqlException>(() => FindAsync(connection, TestDatabase.TenantA, EmployeeA))).Number
                .ShouldBe(229, "without its signature the procedure cannot read identity.TenantMembership");
        }

        (await FindingsAsync(connection)).ShouldContain(finding => finding.Contains("is not signed by its certificate", StringComparison.Ordinal));

        // An unsigned procedure created in retention by the deployment identity and granted to the role reaches nothing either.
        await AppendOnlyTests.ExecuteAsync(connection, "EXEC (N'CREATE PROCEDURE retention.usp_Tampered AS SELECT UserId FROM [identity].TenantMembership;');");
        await AppendOnlyTests.ExecuteAsync(connection, "GRANT EXECUTE ON retention.usp_Tampered TO jornada_retention_role;");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            (await Should.ThrowAsync<SqlException>(() => RowsAsync(connection, "EXEC retention.usp_Tampered;"))).Number.ShouldBe(229);
        }

        // The migrator signs its procedure again, but the procedure outside the inventory and its grant stop the deployment.
        var failure = await Should.ThrowAsync<RetentionSignatureException>(MigrateAsync(database));
        failure.Findings.ShouldContain("retention.usp_Tampered is not a procedure of the inventory.");
        failure.Findings.ShouldContain(finding => finding.StartsWith("the role jornada_retention_role holds a permission outside the inventory", StringComparison.Ordinal));
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            (await FindAsync(connection, TestDatabase.TenantA, EmployeeA)).ShouldHaveSingleItem("its own procedure was signed again");
        }

        await AppendOnlyTests.ExecuteAsync(connection, "DROP PROCEDURE retention.usp_Tampered;");
        await MigrateAsync(database)();
        (await FindingsAsync(connection)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SEC_004_the_retention_role_cannot_delegate_change_sign_or_take_the_procedures_their_schema_or_their_owner()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        // A certificate of its own that keeps its private key: signing fails for lack of permission on the procedure, not for lack of a key.
        var password = "Aa1!" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        await AppendOnlyTests.ExecuteAsync(connection, $"""
            CREATE CERTIFICATE TestRoleSigning ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'test';
            GRANT CONTROL ON CERTIFICATE::TestRoleSigning TO jornada_retention_role;
            """);

        // The number SQL Server answers with when the permission is missing (checked against SQL Server 2022): 15151, 3701, 1088 and 33268 say "does not
        // exist or you do not have permission", 262 "permission denied", 15517 "cannot be impersonated". An attempt that the role could make would not throw.
        (string Attempt, int Number)[] attempts =
        [
            ($"GRANT EXECUTE ON {Procedure} TO jornada_app_role;", 15151),
            ($"GRANT EXECUTE ON {Procedure} TO jornada_app_role WITH GRANT OPTION;", 15151),
            ("EXEC (N'CREATE PROCEDURE retention.usp_Mine AS SELECT 1;');", 262),
            ($"EXEC (N'ALTER PROCEDURE {Procedure} @TenantId uniqueidentifier, @EmployeeId uniqueidentifier AS SELECT UserId FROM [identity].TenantMembership;');", 3701),
            ($"DROP PROCEDURE {Procedure};", 3701),
            ($"DROP SIGNATURE FROM {Procedure} BY CERTIFICATE {Certificate};", 15151),
            ($"ADD SIGNATURE TO {Procedure} BY CERTIFICATE TestRoleSigning WITH PASSWORD = '{password}';", 15151),
            ($"ALTER AUTHORIZATION ON SCHEMA::retention TO {RetentionUser};", 15151),
            ($"ALTER AUTHORIZATION ON OBJECT::{Procedure} TO {RetentionUser};", 15151),
            ("EXECUTE AS USER = N'jornada_retention_owner';", 15517),
            // To itself SQL Server only answers with a message and changes nothing; to its role or to another principal it refuses.
            ("GRANT CONTROL ON SCHEMA::retention TO jornada_retention_role;", 15151),
            ("GRANT SELECT ON [identity].TenantMembership TO jornada_retention_role;", 15151),
            ("GRANT IMPERSONATE ON USER::jornada_retention_owner TO jornada_retention_role;", 15151),
            ($"ALTER ROLE db_owner ADD MEMBER {RetentionUser};", 15151),
            ($"ALTER ROLE jornada_app_role ADD MEMBER {RetentionUser};", 15151),
            ("ALTER SECURITY POLICY Security.TenantIsolation WITH (STATE = OFF);", 33268),
            ("DISABLE TRIGGER [sample].[TR_SampleEvent_AppendOnly] ON sample.SampleEvent;", 1088),
        ];
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            foreach (var (attempt, number) in attempts)
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, attempt), attempt)).Number.ShouldBe(number, attempt);
            }

            (await FindAsync(connection, TestDatabase.TenantA, EmployeeA)).ShouldHaveSingleItem("control: the role still runs the signed procedure");
        }

        // Control of the signing attempt: with ALTER on the procedure the same certificate signs it, so the refusal above was the procedure's.
        await AppendOnlyTests.ExecuteAsync(connection, $"GRANT ALTER ON {Procedure} TO jornada_retention_role;");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"ADD SIGNATURE TO {Procedure} BY CERTIFICATE TestRoleSigning WITH PASSWORD = '{password}';");
        }

        await AppendOnlyTests.ExecuteAsync(connection, $"""
            DROP SIGNATURE FROM {Procedure} BY CERTIFICATE TestRoleSigning;
            REVOKE ALTER ON {Procedure} FROM jornada_retention_role;
            DROP CERTIFICATE TestRoleSigning;
            """);
        (await FindingsAsync(connection)).ShouldBeEmpty("nothing changed");
        (await RowsAsync(connection, "SELECT name FROM sys.security_policies WHERE name = N'TenantIsolation' AND is_enabled = 1;")).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task SEC_004_the_retention_role_updates_or_deletes_directly_no_table_outside_the_suppressible_ones_with_or_without_the_purge_mode()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await database.AddRowsInEveryTableAsync(TestDatabase.TenantA, "evidence");
        foreach (var purgeMode in new[] { false, true })
        {
            if (purgeMode)
            {
                await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = 'Retention';");
            }

            await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
            {
                foreach (var statement in (string[])[
                    "DELETE FROM sample.SampleRecord;", "UPDATE sample.SampleRecord SET Note = N'x';", "DELETE FROM sample.SampleEvent;",
                    "UPDATE sample.SampleCorrection SET Note = N'x';", "DELETE FROM [identity].TenantMembership;", "UPDATE [identity].TenantMembership SET Status = 'Revoked';",
                ])
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
                }
            }
        }

        (await RowsAsync(connection, "SELECT CONVERT(nvarchar(8), (SELECT COUNT(*) FROM sample.SampleRecord) + (SELECT COUNT(*) FROM sample.SampleEvent));")).ShouldBe(["2"]);
    }

    [Fact]
    public async Task SEC_004_the_verification_finds_every_difference_with_the_inventory_and_the_deployment_fails_on_one_it_cannot_repair()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var password = "Aa1!" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));

        (string Tamper, string Revert, string Finding)[] cases =
        [
            ($"GRANT SELECT ON [identity].[User] TO {Certificate};", $"REVOKE SELECT ON [identity].[User] FROM {Certificate};",
                $"the user of the certificate {Certificate} holds a permission outside the inventory: OBJECT_OR_COLUMN identity.User SELECT G."),
            ($"REVOKE SELECT (UserId) ON [identity].TenantMembership FROM {Certificate};", $"GRANT SELECT (UserId) ON [identity].TenantMembership TO {Certificate};",
                $"the user of the certificate {Certificate} lacks a permission of the inventory: OBJECT_OR_COLUMN identity.TenantMembership(UserId) SELECT G."),
            ($"ALTER ROLE jornada_reader_role ADD MEMBER {Certificate};", $"ALTER ROLE jornada_reader_role DROP MEMBER {Certificate};",
                $"the user of the certificate {Certificate} belongs to a role (its permissions would add to the inventory)."),
            ("GRANT SELECT ON [identity].TenantMembership TO jornada_retention_role;", "REVOKE SELECT ON [identity].TenantMembership FROM jornada_retention_role;",
                "the role jornada_retention_role holds a permission outside the inventory: OBJECT_OR_COLUMN identity.TenantMembership SELECT G."),
            ($"GRANT EXECUTE ON {Procedure} TO jornada_app_role;", $"REVOKE EXECUTE ON {Procedure} FROM jornada_app_role;",
                $"Residual grant or delegation on retention: jornada_app_role: EXECUTE GRANT ON {Procedure}."),
            ($"GRANT EXECUTE ON {Procedure} TO jornada_retention_role WITH GRANT OPTION;",
                $"REVOKE GRANT OPTION FOR EXECUTE ON {Procedure} FROM jornada_retention_role CASCADE;",
                $"Residual grant or delegation on retention: jornada_retention_role: EXECUTE GRANT_WITH_GRANT_OPTION ON {Procedure}."),
            ("GRANT SELECT ON SCHEMA::retention TO jornada_reader_role;", "REVOKE SELECT ON SCHEMA::retention FROM jornada_reader_role;",
                "Residual grant or delegation on retention: jornada_reader_role: SELECT GRANT ON SCHEMA::retention."),
            ("GRANT IMPERSONATE ON USER::jornada_retention_owner TO jornada_app_role;", "REVOKE IMPERSONATE ON USER::jornada_retention_owner FROM jornada_app_role;",
                "Someone holds a permission on jornada_retention_owner (IMPERSONATE, CONTROL, ALTER or another)."),
            ("ALTER ROLE jornada_reader_role ADD MEMBER jornada_retention_owner;", "ALTER ROLE jornada_reader_role DROP MEMBER jornada_retention_owner;",
                "jornada_retention_owner belongs to a role."),
            ($"CREATE CERTIFICATE retention_sign_retired ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'retired';", "DROP CERTIFICATE retention_sign_retired;",
                "The certificate retention_sign_retired is not a deployed certificate of the inventory (residual)."),
            ($"CREATE CERTIFICATE Intruder ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'intruder'; ADD SIGNATURE TO {Procedure} BY CERTIFICATE Intruder WITH PASSWORD = '{password}';",
                $"DROP SIGNATURE FROM {Procedure} BY CERTIFICATE Intruder; DROP CERTIFICATE Intruder;",
                "retention.usp_FindEmployeeAccount carries a signature that is not the one of its certificate in the inventory (Intruder)."),
            // Database-level grants and memberships reach the procedures without naming them (review of #515).
            ("GRANT EXECUTE TO jornada_app_role;", "REVOKE EXECUTE FROM jornada_app_role;",
                "Database-level permission that reaches retention: jornada_app_role: EXECUTE GRANT ON DATABASE."),
            ("GRANT CONTROL TO jornada_reader_role;", "REVOKE CONTROL FROM jornada_reader_role;",
                "Database-level permission that reaches retention: jornada_reader_role: CONTROL GRANT ON DATABASE."),
            ("GRANT ALTER ANY SCHEMA TO jornada_retention_role WITH GRANT OPTION;", "REVOKE ALTER ANY SCHEMA FROM jornada_retention_role CASCADE;",
                "Database-level permission that reaches retention: jornada_retention_role: ALTER ANY SCHEMA GRANT_WITH_GRANT_OPTION ON DATABASE."),
            ("ALTER ROLE db_ddladmin ADD MEMBER jornada_app_role;", "ALTER ROLE db_ddladmin DROP MEMBER jornada_app_role;",
                "Membership that reaches retention: jornada_app_role belongs to db_ddladmin."),
            // Every other path to retention (review of #515): grants on its principals and certificates, members of the role, owners, what its principals
            // own, and modules that run as them.
            ("GRANT ALTER ON ROLE::jornada_retention_role TO jornada_app_role;", "REVOKE ALTER ON ROLE::jornada_retention_role FROM jornada_app_role;",
                "Grant on a principal of retention: jornada_app_role: ALTER GRANT ON jornada_retention_role."),
            ($"GRANT CONTROL ON CERTIFICATE::{Certificate} TO jornada_app_role;", $"REVOKE CONTROL ON CERTIFICATE::{Certificate} FROM jornada_app_role;",
                $"Grant on a certificate of retention: jornada_app_role: CONTROL GRANT ON CERTIFICATE::{Certificate}."),
            // SQL Server refuses IMPERSONATE on the user of a certificate ("not compatible with object"); CONTROL is the grant on it that can exist.
            ($"GRANT CONTROL ON USER::{Certificate} TO jornada_app_role;", $"REVOKE CONTROL ON USER::{Certificate} FROM jornada_app_role;",
                $"Grant on a principal of retention: jornada_app_role: CONTROL GRANT ON {Certificate}."),
            ("ALTER ROLE jornada_retention_role ADD MEMBER jornada_app_role;", "ALTER ROLE jornada_retention_role DROP MEMBER jornada_app_role;",
                "Unexpected member of jornada_retention_role: jornada_app_role (DATABASE_ROLE)."),
            ("CREATE USER test_both WITHOUT LOGIN; ALTER ROLE jornada_app_role ADD MEMBER test_both; ALTER ROLE jornada_retention_role ADD MEMBER test_both;",
                "DROP USER test_both;",
                "Unexpected member of jornada_retention_role: test_both (it also belongs to jornada_app_role)."),
            ("ALTER AUTHORIZATION ON ROLE::jornada_retention_role TO jornada_app_role;", "ALTER AUTHORIZATION ON ROLE::jornada_retention_role TO dbo;",
                "jornada_retention_role belongs to jornada_app_role, not to dbo."),
            // Only a user can own a certificate: like a migrator that is db_owner but not dbo, had the step not created it AUTHORIZATION dbo.
            ($"CREATE USER test_owner WITHOUT LOGIN; ALTER AUTHORIZATION ON CERTIFICATE::{Certificate} TO test_owner;",
                $"ALTER AUTHORIZATION ON CERTIFICATE::{Certificate} TO dbo; DROP USER test_owner;",
                $"The certificate {Certificate} belongs to test_owner, not to dbo."),
            ($"ALTER AUTHORIZATION ON OBJECT::{Procedure} TO jornada_app_role;", $"ALTER AUTHORIZATION ON OBJECT::{Procedure} TO SCHEMA OWNER; GRANT EXECUTE ON {Procedure} TO jornada_retention_role;", // the transfer drops its grants
                $"{Procedure} has an owner of its own instead of the owner of the schema."),
            ("EXEC (N'CREATE SCHEMA chained AUTHORIZATION jornada_retention_owner;');", "DROP SCHEMA chained;",
                "jornada_retention_owner owns the schema chained."),
            ("EXEC (N'CREATE PROCEDURE dbo.usp_Owned AS SELECT 1;'); ALTER AUTHORIZATION ON OBJECT::dbo.usp_Owned TO jornada_retention_owner;",
                "DROP PROCEDURE dbo.usp_Owned;", "jornada_retention_owner owns dbo.usp_Owned."),
            ("CREATE ROLE test_owned AUTHORIZATION jornada_retention_role;", "DROP ROLE test_owned;", "jornada_retention_role owns the principal test_owned."),
            ($"CREATE CERTIFICATE test_owned AUTHORIZATION jornada_retention_owner ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'owned';",
                "DROP CERTIFICATE test_owned;", "jornada_retention_owner owns the key or certificate test_owned."),
            ("EXEC (N'CREATE PROCEDURE dbo.usp_AsOwner WITH EXECUTE AS N''jornada_retention_owner'' AS SELECT 1;');", "DROP PROCEDURE dbo.usp_AsOwner;",
                "dbo.usp_AsOwner runs as jornada_retention_owner (EXECUTE AS)."),
            // The members of the role are in the closure too: acting as one runs the procedures (review of #515).
            ($"GRANT IMPERSONATE ON USER::{RetentionUser} TO jornada_app_role;", $"REVOKE IMPERSONATE ON USER::{RetentionUser} FROM jornada_app_role;",
                $"Grant on a principal of retention: jornada_app_role: IMPERSONATE GRANT ON {RetentionUser}."),
            ($"GRANT CONTROL ON USER::{RetentionUser} TO jornada_app_role;", $"REVOKE CONTROL ON USER::{RetentionUser} FROM jornada_app_role;",
                $"Grant on a principal of retention: jornada_app_role: CONTROL GRANT ON {RetentionUser}."),
            ($"EXEC (N'CREATE PROCEDURE dbo.usp_AsMember WITH EXECUTE AS N''{RetentionUser}'' AS SELECT 1;');", "DROP PROCEDURE dbo.usp_AsMember;",
                $"dbo.usp_AsMember runs as {RetentionUser} (EXECUTE AS)."),
            ($"EXEC (N'CREATE PROCEDURE dbo.usp_AsItsOwner WITH EXECUTE AS OWNER AS SELECT 1;'); ALTER AUTHORIZATION ON OBJECT::dbo.usp_AsItsOwner TO {RetentionUser};",
                "DROP PROCEDURE dbo.usp_AsItsOwner;", $"dbo.usp_AsItsOwner runs as {RetentionUser} (EXECUTE AS)."),
            ($"EXEC (N'CREATE SCHEMA member_owned AUTHORIZATION {RetentionUser};');", "DROP SCHEMA member_owned;", $"{RetentionUser} owns the schema member_owned."),
            ($"CREATE CERTIFICATE test_mapped ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'mapped'; CREATE USER test_mapped FROM CERTIFICATE test_mapped; ALTER ROLE jornada_retention_role ADD MEMBER test_mapped;",
                "DROP USER test_mapped; DROP CERTIFICATE test_mapped;", "The key or certificate test_mapped maps to test_mapped, a principal that reaches retention."),
        ];
        foreach (var (tamper, revert, finding) in cases)
        {
            await AppendOnlyTests.ExecuteAsync(connection, tamper);
            (await FindingsAsync(connection)).ShouldContain(finding, tamper);
            await AppendOnlyTests.ExecuteAsync(connection, revert);
            (await FindingsAsync(connection)).ShouldBeEmpty(revert);
        }

        // A DENY reaches nothing, so on any other principal it is not a finding (resolution of the owner of 23-dic-2026 on #515).
        foreach (var (deny, revoke) in new (string Deny, string Revoke)[]
        {
            ($"DENY EXECUTE ON {Procedure} TO jornada_app_role;", $"REVOKE EXECUTE ON {Procedure} FROM jornada_app_role;"),
            ("DENY SELECT ON SCHEMA::retention TO jornada_reader_role;", "REVOKE SELECT ON SCHEMA::retention FROM jornada_reader_role;"),
            ("DENY EXECUTE TO jornada_reader_role;", "REVOKE EXECUTE FROM jornada_reader_role;"),
            ("DENY ALTER ON ROLE::jornada_retention_role TO jornada_app_role;", "REVOKE ALTER ON ROLE::jornada_retention_role FROM jornada_app_role;"),
            ("DENY IMPERSONATE ON USER::jornada_retention_owner TO jornada_app_role;", "REVOKE IMPERSONATE ON USER::jornada_retention_owner FROM jornada_app_role;"),
            ($"DENY CONTROL ON CERTIFICATE::{Certificate} TO jornada_app_role;", $"REVOKE CONTROL ON CERTIFICATE::{Certificate} FROM jornada_app_role;"),
            ($"DENY CONTROL ON USER::{Certificate} TO jornada_app_role;", $"REVOKE CONTROL ON USER::{Certificate} FROM jornada_app_role;"),
            ($"DENY IMPERSONATE ON USER::{RetentionUser} TO jornada_app_role;", $"REVOKE IMPERSONATE ON USER::{RetentionUser} FROM jornada_app_role;"),
        })
        {
            await AppendOnlyTests.ExecuteAsync(connection, deny);
            (await FindingsAsync(connection)).ShouldBeEmpty(deny);
            await AppendOnlyTests.ExecuteAsync(connection, revoke);
        }

        // The inventory is the other side: a certificate whose inventory lists fewer columns than its user holds does not pass.
        var narrower = new RetentionInventory(
            RetentionInventory.Embedded.Certificates.Values.Select(static certificate => certificate.Name != Certificate ? certificate
                : certificate with { Permissions = [new RetentionGrant("identity.TenantMembership", "SELECT", ["TenantId", "EmployeeId"])] }),
            RetentionInventory.Embedded.Procedures.Values,
            RetentionInventory.Embedded.Definitions);
        (await FindingsAsync(connection, narrower)).ShouldBe(
            [$"the user of the certificate {Certificate} holds a permission outside the inventory: OBJECT_OR_COLUMN identity.TenantMembership(UserId) SELECT G."]);

        // What the database-level finding guards against: with EXECUTE on the database the application runs the procedure without any grant on it.
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_app", "jornada_app_role");
        await AppendOnlyTests.ExecuteAsync(connection, "GRANT EXECUTE TO jornada_app_role;");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_app"))
        {
            (await FindAsync(connection, TestDatabase.TenantA, EmployeeA)).ShouldHaveSingleItem();
        }

        await AppendOnlyTests.ExecuteAsync(connection, "REVOKE EXECUTE FROM jornada_app_role;");

        // A delegation survives signing again, so the migrator fails on it.
        await AppendOnlyTests.ExecuteAsync(connection, $"GRANT EXECUTE ON {Procedure} TO jornada_app_role;");
        (await Should.ThrowAsync<RetentionSignatureException>(MigrateAsync(database))).Findings
            .ShouldBe([$"Residual grant or delegation on retention: jornada_app_role: EXECUTE GRANT ON {Procedure}."]);
    }

    [Theory]
    [InlineData("a retired certificate that signs a procedure of dbo")]
    [InlineData("a retired certificate whose user deletes from an append-only table")]
    [InlineData("a certificate of the inventory whose user holds a permission of more")]
    [InlineData("a certificate of the inventory rebuilt with its name, its user and its permissions that also signs a procedure of dbo")]
    public async Task SEC_004_the_deployment_never_drops_a_tampered_retention_certificate_it_fails_and_leaves_the_evidence_in_place(string tamper)
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var password = "Aa1!" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        string certificate;
        string evidence;
        if (tamper.Contains("rebuilt", StringComparison.Ordinal))
        {
            // Whoever owns the database can make a certificate with the same name, user and permissions, sign with it and throw the key away: the
            // verification sees the same thing as after a deployment, so only the signing step, which refuses to rotate it, stops the deployment.
            certificate = Certificate;
            await AppendOnlyTests.ExecuteAsync(connection, "EXEC (N'CREATE PROCEDURE dbo.usp_Elsewhere AS SELECT UserId FROM [identity].TenantMembership;');");
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                DROP SIGNATURE FROM {Procedure} BY CERTIFICATE {certificate};
                DROP USER {certificate};
                DROP CERTIFICATE {certificate};
                CREATE CERTIFICATE {certificate} ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'rebuilt';
                CREATE USER {certificate} FROM CERTIFICATE {certificate}; REVOKE CONNECT FROM {certificate};
                GRANT SELECT (TenantId, EmployeeId, UserId) ON [identity].TenantMembership TO {certificate};
                ADD SIGNATURE TO {Procedure} BY CERTIFICATE {certificate} WITH PASSWORD = '{password}';
                ADD SIGNATURE TO dbo.usp_Elsewhere BY CERTIFICATE {certificate} WITH PASSWORD = '{password}';
                ALTER CERTIFICATE {certificate} REMOVE PRIVATE KEY;
                """);
            (await FindingsAsync(connection)).ShouldBe(
                [$"The certificate {certificate} signs dbo.usp_Elsewhere outside retention or countersigns it."], "the only trace: its signature elsewhere");
            evidence = $"""
                SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.crypt_properties AS cp JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
                WHERE c.name = N'{certificate}' AND cp.major_id = OBJECT_ID(N'dbo.usp_Elsewhere');
                """;
        }
        else if (tamper.Contains("dbo", StringComparison.Ordinal))
        {
            certificate = "retention_sign_x";
            await AppendOnlyTests.ExecuteAsync(connection, "EXEC (N'CREATE PROCEDURE dbo.usp_Elsewhere AS SELECT UserId FROM [identity].TenantMembership;');");
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                CREATE CERTIFICATE {certificate} ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'x';
                CREATE USER {certificate} FROM CERTIFICATE {certificate}; REVOKE CONNECT FROM {certificate};
                GRANT SELECT ON [identity].TenantMembership TO {certificate};
                ADD SIGNATURE TO dbo.usp_Elsewhere BY CERTIFICATE {certificate} WITH PASSWORD = '{password}';
                ALTER CERTIFICATE {certificate} REMOVE PRIVATE KEY;
                """);
            evidence = $"""
                SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.crypt_properties AS cp JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
                WHERE c.name = N'{certificate}' AND cp.major_id = OBJECT_ID(N'dbo.usp_Elsewhere');
                """;
        }
        else if (tamper.Contains("append-only", StringComparison.Ordinal))
        {
            certificate = "retention_sign_x";
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                CREATE CERTIFICATE {certificate} ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'x';
                CREATE USER {certificate} FROM CERTIFICATE {certificate}; REVOKE CONNECT FROM {certificate};
                GRANT DELETE ON sample.SampleEvent TO {certificate};
                ALTER CERTIFICATE {certificate} REMOVE PRIVATE KEY; -- only the append-only rule keeps it (not the private key of the later rule)
                """);
            evidence = $"SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.database_permissions WHERE grantee_principal_id = USER_ID(N'{certificate}') AND permission_name = N'DELETE';";
        }
        else
        {
            certificate = Certificate;
            await AppendOnlyTests.ExecuteAsync(connection, $"GRANT SELECT ON [identity].[User] TO {certificate};");
            evidence = $"SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.database_permissions WHERE grantee_principal_id = USER_ID(N'{certificate}') AND major_id = OBJECT_ID(N'identity.User');";
        }

        var failure = await Should.ThrowAsync<RetentionSignatureException>(MigrateAsync(database), tamper);
        failure.Findings.ShouldContain(finding => finding.Contains(certificate, StringComparison.Ordinal), tamper);
        if (certificate == Certificate)
        {
            failure.Findings.ShouldContain(
                $"The certificate {certificate} of the inventory was not rotated: dropping it would erase something outside its row.", "the step names why it stopped");
        }

        (await RowsAsync(connection, $"SELECT name FROM sys.certificates WHERE name = N'{certificate}';")).ShouldBe([certificate], "the certificate is still there");
        (await RowsAsync(connection, evidence)).ShouldBe(["1"], "and so is what it was given");
    }

    // The privileged context reaches retention by what it is: nothing may run as dbo or a member of a fixed role, nobody may impersonate, control or alter
    // one of them, and no key may map to one (review of #515). A finding that starts with "!" must not appear: a DENY reaches nothing.
    [Theory]
    [InlineData(
        "EXEC (N'CREATE PROCEDURE dbo.usp_Bridge @TenantId uniqueidentifier, @EmployeeId uniqueidentifier WITH EXECUTE AS OWNER AS EXEC retention.usp_FindEmployeeAccount @TenantId = @TenantId, @EmployeeId = @EmployeeId;'); GRANT EXECUTE ON dbo.usp_Bridge TO jornada_app_role;",
        "DROP PROCEDURE dbo.usp_Bridge;", "dbo.usp_Bridge runs as dbo (EXECUTE AS).")]
    [InlineData("EXEC (N'CREATE PROCEDURE dbo.usp_AsDbo WITH EXECUTE AS N''dbo'' AS SELECT 1;');", "DROP PROCEDURE dbo.usp_AsDbo;", "dbo.usp_AsDbo runs as dbo (EXECUTE AS).")]
    [InlineData("EXEC (N'CREATE PROCEDURE dbo.usp_AsSelf WITH EXECUTE AS SELF AS SELECT 1;');", "DROP PROCEDURE dbo.usp_AsSelf;", "dbo.usp_AsSelf runs as dbo (EXECUTE AS).")]
    [InlineData(
        "CREATE USER test_admin WITHOUT LOGIN; ALTER ROLE db_ddladmin ADD MEMBER test_admin; EXEC (N'CREATE PROCEDURE dbo.usp_AsAdmin WITH EXECUTE AS N''test_admin'' AS SELECT 1;');",
        "DROP PROCEDURE dbo.usp_AsAdmin; DROP USER test_admin;", "dbo.usp_AsAdmin runs as test_admin (EXECUTE AS).")]
    [InlineData(
        "CREATE USER test_admin WITHOUT LOGIN; ALTER ROLE db_owner ADD MEMBER test_admin; GRANT IMPERSONATE ON USER::test_admin TO jornada_app_role;",
        "REVOKE IMPERSONATE ON USER::test_admin FROM jornada_app_role; DROP USER test_admin;", "Grant on a privileged principal: jornada_app_role: IMPERSONATE GRANT ON test_admin.")]
    [InlineData(
        "CREATE ROLE test_nested; ALTER ROLE db_owner ADD MEMBER test_nested; CREATE USER test_deep WITHOUT LOGIN; ALTER ROLE test_nested ADD MEMBER test_deep; GRANT CONTROL ON USER::test_deep TO jornada_app_role;",
        "REVOKE CONTROL ON USER::test_deep FROM jornada_app_role; DROP USER test_deep; ALTER ROLE db_owner DROP MEMBER test_nested; DROP ROLE test_nested;", "Grant on a privileged principal: jornada_app_role: CONTROL GRANT ON test_deep.")]
    [InlineData(
        "CREATE CERTIFICATE test_mapped ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'mapped'; CREATE USER test_mapped FROM CERTIFICATE test_mapped; ALTER ROLE db_owner ADD MEMBER test_mapped;",
        "DROP USER test_mapped; DROP CERTIFICATE test_mapped;", "The key or certificate test_mapped maps to test_mapped, a principal that reaches retention.")]
    [InlineData(
        "CREATE USER test_admin WITHOUT LOGIN; ALTER ROLE db_owner ADD MEMBER test_admin; DENY IMPERSONATE ON USER::test_admin TO jornada_app_role;",
        "REVOKE IMPERSONATE ON USER::test_admin FROM jornada_app_role; DROP USER test_admin;", "!Grant on a privileged principal")]
    public async Task SEC_004_the_verification_finds_any_way_to_act_as_dbo_or_a_member_of_a_fixed_role(string tamper, string revert, string finding)
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var password = "Aa1!" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        await AppendOnlyTests.ExecuteAsync(connection, tamper.Replace("{password}", password, StringComparison.Ordinal));
        var findings = await FindingsAsync(connection);
        if (finding.StartsWith('!'))
        {
            var absent = finding[1..];
            findings.ShouldNotContain(found => found.StartsWith(absent, StringComparison.Ordinal), tamper);
        }
        else
        {
            findings.ShouldContain(finding, tamper);
        }

        if (tamper.Contains("usp_Bridge", StringComparison.Ordinal))
        {
            // What the finding guards against: the application reaches the procedure through the bridge without any grant on it.
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_app", "jornada_app_role");
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_app"))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "EXEC dbo.usp_Bridge @TenantId = @tenant, @EmployeeId = @employee;";
                command.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
                command.Parameters.AddWithValue("@employee", EmployeeA);
                (await ReadAsync(command)).ShouldHaveSingleItem();
            }

            await AppendOnlyTests.ExecuteAsync(connection, "DROP USER test_app;");
        }

        await AppendOnlyTests.ExecuteAsync(connection, revert);
        (await FindingsAsync(connection)).ShouldBeEmpty(revert);
    }

    // Nobody may be able to create or alter, later, a module that runs as a principal that reaches retention: a procedure created in a schema of dbo
    // with EXECUTE AS OWNER runs as dbo (review of #515). A finding that starts with "!" must not appear: a DENY reaches nothing.
    [Theory]
    [InlineData("GRANT CREATE PROCEDURE TO jornada_app_role; GRANT ALTER ON SCHEMA::dbo TO jornada_app_role;",
        "REVOKE ALTER ON SCHEMA::dbo FROM jornada_app_role; REVOKE CREATE PROCEDURE FROM jornada_app_role;",
        "Grant on a securable owned by a principal that reaches retention: jornada_app_role: ALTER GRANT ON SCHEMA::dbo.")]
    [InlineData("GRANT CREATE PROCEDURE TO jornada_app_role;", "REVOKE CREATE PROCEDURE FROM jornada_app_role;",
        "Database-level permission that reaches retention: jornada_app_role: CREATE PROCEDURE GRANT ON DATABASE.")]
    [InlineData("GRANT CONTROL ON SCHEMA::dbo TO jornada_reader_role;", "REVOKE CONTROL ON SCHEMA::dbo FROM jornada_reader_role;",
        "Grant on a securable owned by a principal that reaches retention: jornada_reader_role: CONTROL GRANT ON SCHEMA::dbo.")]
    [InlineData("EXEC (N'CREATE PROCEDURE dbo.usp_Plain AS SELECT 1;'); GRANT ALTER ON dbo.usp_Plain TO jornada_app_role;", "DROP PROCEDURE dbo.usp_Plain;",
        "Grant on a securable owned by a principal that reaches retention: jornada_app_role: ALTER GRANT ON dbo.usp_Plain.")]
    [InlineData("GRANT TAKE OWNERSHIP ON SCHEMA::dbo TO jornada_app_role;", "REVOKE TAKE OWNERSHIP ON SCHEMA::dbo FROM jornada_app_role;",
        "Grant on a securable owned by a principal that reaches retention: jornada_app_role: TAKE OWNERSHIP GRANT ON SCHEMA::dbo.")]
    [InlineData("DENY ALTER ON SCHEMA::dbo TO jornada_app_role;", "REVOKE ALTER ON SCHEMA::dbo FROM jornada_app_role;", "!Grant on a securable")]
    public async Task SEC_004_the_verification_finds_any_way_to_create_or_alter_a_module_that_runs_as_the_privileged_context(string tamper, string revert, string finding)
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AppendOnlyTests.ExecuteAsync(connection, tamper);
        var findings = await FindingsAsync(connection);
        if (finding.StartsWith('!'))
        {
            var absent = finding[1..];
            findings.ShouldBeEmpty(tamper);
            findings.ShouldNotContain(found => found.StartsWith(absent, StringComparison.Ordinal), tamper);
        }
        else
        {
            findings.ShouldContain(finding, tamper);
        }

        await AppendOnlyTests.ExecuteAsync(connection, revert);
        (await FindingsAsync(connection)).ShouldBeEmpty(revert);
    }

    // What sits on the certificate itself, not on its user's grants: dropping the certificate would erase it, so the step leaves it and the deployment
    // fails; once it is undone, the next deployment passes (review of #515).
    [Theory]
    [InlineData("a grant on the certificate of the inventory")]
    [InlineData("a grant on the user of the certificate of the inventory")]
    [InlineData("the certificate of the inventory owned by another user")]
    [InlineData("the certificate of the inventory rebuilt with its private key kept")]
    [InlineData("a grant on a retired certificate")]
    public async Task SEC_004_the_deployment_never_drops_a_retention_certificate_that_carries_a_grant_a_foreign_owner_or_its_private_key(string tamper)
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var password = "Aa1!" + Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24));
        var certificate = Certificate;
        string apply, evidence, revert;
        switch (tamper)
        {
            case "a grant on the certificate of the inventory":
                apply = $"GRANT CONTROL ON CERTIFICATE::{certificate} TO jornada_app_role;";
                evidence = $"SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.database_permissions WHERE class = 25 AND major_id = CERT_ID(N'{certificate}') AND state = 'G';";
                revert = $"REVOKE CONTROL ON CERTIFICATE::{certificate} FROM jornada_app_role;";
                break;
            case "a grant on the user of the certificate of the inventory":
                apply = $"GRANT CONTROL ON USER::{certificate} TO jornada_app_role;";
                evidence = $"SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.database_permissions WHERE class = 4 AND major_id = USER_ID(N'{certificate}') AND state = 'G';";
                revert = $"REVOKE CONTROL ON USER::{certificate} FROM jornada_app_role;";
                break;
            case "the certificate of the inventory owned by another user":
                apply = $"CREATE USER test_owner WITHOUT LOGIN; ALTER AUTHORIZATION ON CERTIFICATE::{certificate} TO test_owner;";
                evidence = $"SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.certificates WHERE name = N'{certificate}' AND principal_id = USER_ID(N'test_owner');";
                revert = $"ALTER AUTHORIZATION ON CERTIFICATE::{certificate} TO dbo; DROP USER test_owner;";
                break;
            case "the certificate of the inventory rebuilt with its private key kept":
                // Same name, user, permissions and signature as after a deployment, but whoever rebuilt it can still sign anything with it.
                apply = $"""
                    DROP SIGNATURE FROM {Procedure} BY CERTIFICATE {certificate};
                    DROP USER {certificate};
                    DROP CERTIFICATE {certificate};
                    CREATE CERTIFICATE {certificate} ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'rebuilt';
                    CREATE USER {certificate} FROM CERTIFICATE {certificate}; REVOKE CONNECT FROM {certificate};
                    GRANT SELECT (TenantId, EmployeeId, UserId) ON [identity].TenantMembership TO {certificate};
                    ADD SIGNATURE TO {Procedure} BY CERTIFICATE {certificate} WITH PASSWORD = '{password}';
                    """;
                evidence = $"SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.certificates WHERE name = N'{certificate}' AND pvt_key_encryption_type <> 'NA';";
                revert = $"ALTER CERTIFICATE {certificate} REMOVE PRIVATE KEY;";
                break;
            default:
                // Otherwise clean, so without the grant the step would retire it.
                certificate = "retention_sign_x";
                apply = $"""
                    CREATE CERTIFICATE {certificate} ENCRYPTION BY PASSWORD = '{password}' WITH SUBJECT = N'x';
                    CREATE USER {certificate} FROM CERTIFICATE {certificate}; REVOKE CONNECT FROM {certificate};
                    ALTER CERTIFICATE {certificate} REMOVE PRIVATE KEY;
                    GRANT CONTROL ON CERTIFICATE::{certificate} TO jornada_app_role;
                    """;
                evidence = $"SELECT CONVERT(nvarchar(8), COUNT(*)) FROM sys.database_permissions WHERE class = 25 AND major_id = CERT_ID(N'{certificate}') AND state = 'G';";
                revert = $"REVOKE CONTROL ON CERTIFICATE::{certificate} FROM jornada_app_role;";
                break;
        }

        await AppendOnlyTests.ExecuteAsync(connection, apply);
        var failure = await Should.ThrowAsync<RetentionSignatureException>(MigrateAsync(database), tamper);
        failure.Findings.ShouldContain(finding => finding.Contains(certificate, StringComparison.Ordinal), tamper);
        if (certificate == Certificate)
        {
            failure.Findings.ShouldContain(
                $"The certificate {certificate} of the inventory was not rotated: dropping it would erase something outside its row.", tamper);
        }

        (await RowsAsync(connection, evidence)).ShouldBe(["1"], "the tamper is still there");
        await AppendOnlyTests.ExecuteAsync(connection, revert);
        await MigrateAsync(database)(); // the next deployment passes
        (await FindingsAsync(connection)).ShouldBeEmpty(tamper);
        (await RowsAsync(connection, $"SELECT name FROM sys.certificates WHERE name = N'{certificate}';")).ShouldBe(certificate == Certificate ? [certificate] : [], tamper);
    }

    // A row of the inventory may shrink, go from columns to the whole table or be split (ADR-IMP-015 point 3): the certificate still rotates, and its user
    // ends with exactly the new row. A permission a row could never grant (UPDATE on an append-only table) still keeps it in place (review of #515).
    [Theory]
    [InlineData("a row that drops a column")]
    [InlineData("a row that drops an operation")]
    [InlineData("a row that goes from columns to the whole table")]
    [InlineData("a row split in two certificates")]
    [InlineData("a residual permission no row may grant")]
    public async Task SEC_004_an_inventory_row_that_shrinks_or_splits_rotates_and_a_residual_no_row_may_grant_still_blocks(string change)
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        const string X = "retention.usp_X";
        const string Y = "retention.usp_Y";
        var account = new RetentionGrant("identity.TenantMembership", "SELECT", ["TenantId"]);
        var records = new RetentionGrant("sample.SampleRecord", "SELECT", []);
        (RetentionGrant[] Before, RetentionGrant[] After, RetentionGrant[]? OfB) rows = change switch
        {
            "a row that drops a column" => ([new("identity.TenantMembership", "SELECT", ["TenantId", "EmployeeId"])], [account], null),
            "a row that drops an operation" => ([records, new("sample.SampleRecord", "INSERT", [])], [records], null),
            "a row that goes from columns to the whole table" => ([account], [new("identity.TenantMembership", "SELECT", [])], null),
            "a row split in two certificates" => ([account, records], [account], [records]),
            _ => ([new("sample.SampleEvent", "SELECT", [])], [new("sample.SampleEvent", "SELECT", [])], null),
        };
        RetentionInventory Inventory(RetentionGrant[] ofA, RetentionGrant[]? ofB) => new(
            [
                .. RetentionInventory.Embedded.Certificates.Values,
                new RetentionCertificate("retention_sign_a", "p", "t", "PerDeployment", ofA),
                .. ofB is null ? [] : new[] { new RetentionCertificate("retention_sign_b", "p", "t", "PerDeployment", ofB) },
            ],
            [.. RetentionInventory.Embedded.Procedures.Values, new RetentionProcedure(X, "retention_sign_a"), new RetentionProcedure(Y, ofB is null ? "retention_sign_a" : "retention_sign_b")],
            new Dictionary<string, string>(RetentionInventory.Embedded.Definitions)
            {
                [X] = $"CREATE OR ALTER PROCEDURE {X} AS SELECT 1 WHERE 1 = 0;",
                [Y] = $"CREATE OR ALTER PROCEDURE {Y} AS SELECT 1 WHERE 1 = 0;",
            });
        Task<MigrationReport> Migrate(RetentionInventory inventory) =>
            new DatabaseMigrator([new PlatformSchemaMigration(), new IdentitySchemaMigration()], TestDatabase.Classification, inventory)
                .MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        Task<List<string>> PermissionsOfA() => RowsAsync(connection, """
            SELECT OBJECT_SCHEMA_NAME(major_id) + N'.' + OBJECT_NAME(major_id) + N'|' + ISNULL(COL_NAME(major_id, NULLIF(minor_id, 0)), N'') + N'|' + permission_name
            FROM sys.database_permissions WHERE grantee_principal_id = USER_ID(N'retention_sign_a') AND class = 1 ORDER BY 1;
            """);

        var before = Inventory(rows.Before, null);
        var after = Inventory(rows.After, rows.OfB);
        await Migrate(before);
        if (change == "a residual permission no row may grant")
        {
            await AppendOnlyTests.ExecuteAsync(connection, "GRANT UPDATE ON sample.SampleEvent TO retention_sign_a;");
            (await Should.ThrowAsync<RetentionSignatureException>(() => Migrate(after))).Findings.ShouldContain(
                "The certificate retention_sign_a of the inventory was not rotated: dropping it would erase something outside its row.");
            (await PermissionsOfA()).ShouldContain("sample.SampleEvent||UPDATE", "the residual is still there");
            return;
        }

        await Migrate(after); // rotates: no hand-made drop needed
        (await PermissionsOfA()).ShouldBe(
            [.. rows.After.SelectMany(static grant => grant.Columns.Count == 0 ? [$"{grant.Target}||{grant.Permission}"] : grant.Columns.Select(column => $"{grant.Target}|{column}|{grant.Permission}")).Order(StringComparer.Ordinal)],
            "exactly the new row");
        (await FindingsAsync(connection, after)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SEC_004_a_procedure_moved_to_another_certificate_deploys_cleanly_and_no_procedure_keeps_an_earlier_text()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        const string X = "retention.usp_X";
        const string Y = "retention.usp_Y";
        static RetentionCertificate Certificate(string name) =>
            new(name, "p", "t", "PerDeployment", [new RetentionGrant("identity.TenantMembership", "SELECT", ["TenantId"])]);
        static string Text(string procedure, string version) =>
            $"CREATE OR ALTER PROCEDURE {procedure} AS SELECT TenantId FROM [identity].TenantMembership WHERE 1 = 0; -- {version}";
        static RetentionInventory Inventory(string certificateOfY, string versionOfX) => new(
            [.. RetentionInventory.Embedded.Certificates.Values, .. new[] { "retention_sign_a", certificateOfY }.Distinct().Select(Certificate)],
            [.. RetentionInventory.Embedded.Procedures.Values, new RetentionProcedure(X, "retention_sign_a"), new RetentionProcedure(Y, certificateOfY)],
            new Dictionary<string, string>(RetentionInventory.Embedded.Definitions) { [X] = Text(X, versionOfX), [Y] = Text(Y, "v1") });
        Task<MigrationReport> Migrate(RetentionInventory inventory) =>
            new DatabaseMigrator([new PlatformSchemaMigration(), new IdentitySchemaMigration()], TestDatabase.Classification, inventory)
                .MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        var v2 = Inventory("retention_sign_b", "v2");

        await Migrate(Inventory("retention_sign_a", "v1"));
        await Migrate(v2); // Y moves from a to b and the text of X changes

        (await RowsAsync(connection, $"SELECT OBJECT_DEFINITION(OBJECT_ID(N'{X}'));"))
            .ShouldBe([Text(X, "v2").Replace("CREATE OR ALTER", "CREATE  ", StringComparison.Ordinal)], "the new text (as SQL Server stores it), never the earlier one");
        (await RowsAsync(connection, $"""
            SELECT OBJECT_NAME(cp.major_id) + N'|' + c.name + N'|' + CONVERT(nvarchar(1), IS_OBJECTSIGNED('OBJECT', cp.major_id, 'certificate', cp.thumbprint))
            FROM sys.crypt_properties AS cp JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
            WHERE cp.major_id IN (OBJECT_ID(N'{X}'), OBJECT_ID(N'{Y}')) ORDER BY 1;
            """)).ShouldBe(["usp_X|retention_sign_a|1", "usp_Y|retention_sign_b|1"]);
        (await FindingsAsync(connection, v2)).ShouldBeEmpty();
    }

    [Fact]
    public async Task SEC_004_the_verification_compares_the_text_of_each_procedure_with_the_one_the_inventory_deploys()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var deployed = RetentionInventory.Embedded.Definitions[Procedure];
        RetentionInventory With(string text) => new(
            RetentionInventory.Embedded.Certificates.Values,
            RetentionInventory.Embedded.Procedures.Values,
            new Dictionary<string, string>(RetentionInventory.Embedded.Definitions) { [Procedure] = text });

        (await FindingsAsync(connection, With(deployed.Replace("\n", " \r\n", StringComparison.Ordinal) + "\r\n\r\n")))
            .ShouldBeEmpty("line endings, trailing whitespace and trailing blank lines are the only normalization");
        (await FindingsAsync(connection, With(deployed.Replace("SELECT", "SELECT /* changed */", StringComparison.Ordinal))))
            .ShouldBe([$"{Procedure} does not have the text the inventory deploys."], "a valid signature over another text is not enough");
    }

    [Fact]
    public async Task SEC_004_a_clean_certificate_the_inventory_no_longer_lists_is_retired_and_reported_by_name()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        const string Old = "retention_sign_old";
        const string New = "retention_sign_new";
        const string Moved = "retention.usp_Moved";
        RetentionInventory With(string certificate) => new(
            [
                .. RetentionInventory.Embedded.Certificates.Values,
                new RetentionCertificate(certificate, "p", "t", "PerDeployment", [new RetentionGrant("identity.TenantMembership", "SELECT", ["TenantId"])]),
            ],
            [.. RetentionInventory.Embedded.Procedures.Values, new RetentionProcedure(Moved, certificate)],
            new Dictionary<string, string>(RetentionInventory.Embedded.Definitions)
            {
                [Moved] = $"CREATE OR ALTER PROCEDURE {Moved} AS SELECT TenantId FROM [identity].TenantMembership WHERE 1 = 0;",
            });
        DatabaseMigrator Migrator(string certificate) =>
            new([new PlatformSchemaMigration(), new IdentitySchemaMigration()], TestDatabase.Classification, With(certificate));

        var first = await Migrator(Old).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);
        first.RetiredCertificates.ShouldBeEmpty();

        // The deployment evidence of PA-108: each certificate by its public identity, what it signed, and the versions of the inventory and the migrator.
        first.Retention.InventorySha256.ShouldBe(With(Old).Sha256);
        first.Retention.InventorySha256.ShouldMatch("^[0-9A-F]{64}$");
        first.Retention.InventorySha256.ShouldNotBe(RetentionInventory.Embedded.Sha256);
        first.Retention.MigratorVersion.ShouldNotBeNullOrWhiteSpace();
        var catalogued = await RowsAsync(connection, $"SELECT name + N'|' + CONVERT(varchar(64), thumbprint, 2) + N'|' + cert_serial_number FROM sys.certificates WHERE name IN (N'{Certificate}', N'{Old}') ORDER BY name;");
        first.Retention.Certificates.OrderBy(static certificate => certificate.Name, StringComparer.Ordinal)
            .Select(static certificate => $"{certificate.Name}|{certificate.Thumbprint}|{certificate.SerialNumber}").ShouldBe(catalogued);
        first.Retention.Certificates.Single(certificate => certificate.Name == Old).Procedures.ShouldBe([Moved]);
        first.Retention.Certificates.Single(certificate => certificate.Name == Certificate).Procedures.ShouldBe([Procedure]);
        var report = await Migrator(New).MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);

        report.RetiredCertificates.ShouldBe([Old], "a row of an earlier inventory that signed only a procedure of retention goes, and is reported");
        (await RowsAsync(connection, $"SELECT name FROM sys.certificates WHERE name IN (N'{Old}', N'{New}') UNION ALL SELECT name FROM sys.database_principals WHERE name = N'{Old}';"))
            .ShouldBe([New]);
        (await RowsAsync(connection, $"SELECT c.name FROM sys.crypt_properties AS cp JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint WHERE cp.major_id = OBJECT_ID(N'{Moved}');"))
            .ShouldBe([New]);
    }

    [Fact]
    public async Task SEC_004_a_deployment_that_cannot_sign_again_fails_and_leaves_the_signed_procedures_as_they_were()
    {
        await using var database = await CreateAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var broken = new RetentionInventory(
            RetentionInventory.Embedded.Certificates.Values,
            RetentionInventory.Embedded.Procedures.Values,
            new Dictionary<string, string>(RetentionInventory.Embedded.Definitions) { [Procedure] = $"CREATE OR ALTER PROCEDURE {Procedure} AS SELECT FROM nowhere;" });

        await Should.ThrowAsync<SqlException>(() => new DatabaseMigrator([new PlatformSchemaMigration(), new IdentitySchemaMigration()], TestDatabase.Classification, broken)
            .MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken));

        (await FindingsAsync(connection)).ShouldBeEmpty("the transaction of the signing step rolled back: the earlier certificate and signature are intact");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            (await FindAsync(connection, TestDatabase.TenantA, EmployeeA)).ShouldHaveSingleItem();
        }
    }

    [Fact]
    public async Task SEC_004_the_migrator_process_signs_the_procedures_of_the_product_and_exits_non_zero_when_the_verification_fails()
    {
        // The deployment runs the migrator as a process with the inventory and the classification embedded in the product (06 §9.1).
        var connectionString = await sql.CreateDatabaseAsync();
        (await RlsCoverageTests.RunMigratorAsync(connectionString)).ExitCode.ShouldBe(0);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        (await RowsAsync(connection, $"SELECT CONVERT(nvarchar(1), IS_OBJECTSIGNED('OBJECT', cp.major_id, 'certificate', cp.thumbprint)) FROM sys.crypt_properties AS cp WHERE cp.major_id = OBJECT_ID(N'{Procedure}');"))
            .ShouldBe(["1"]);
        (await RetentionSignatureReader.FindAsync(
            connection, RetentionInventory.Embedded, TableClassification.Embedded, await TableCatalogReader.ReadAsync(connection, null, TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken)).ShouldBeEmpty("with the classification of the product: no direct DML on any table since part 33g-1f-2b");

        // The deployment evidence of PA-108 in what the process emits: the public identity of the certificate, what it signed, and the versions.
        var thumbprint = (await RowsAsync(connection, $"SELECT CONVERT(varchar(64), thumbprint, 2) FROM sys.certificates WHERE name = N'{Certificate}';")).Single();
        var evidence = await RlsCoverageTests.RunMigratorAsync(connectionString);
        evidence.ExitCode.ShouldBe(0);
        var rotated = (await RowsAsync(connection, $"SELECT CONVERT(varchar(64), thumbprint, 2) + N'|' + cert_serial_number FROM sys.certificates WHERE name = N'{Certificate}';")).Single();
        rotated.ShouldNotStartWith(thumbprint, Case.Insensitive, "a new certificate on each deployment (PerDeployment)");
        var (newThumbprint, serial) = (rotated.Split('|')[0], rotated.Split('|')[1]);
        evidence.Output.ShouldContain(
            $"certificado {Certificate}, huella {newThumbprint}, serie {serial}, firmó {Procedure}; inventario {RetentionInventory.Embedded.Sha256}; migrador ");
        evidence.Output.ShouldNotContain("PRIVATE KEY", Case.Insensitive);

        await AppendOnlyTests.ExecuteAsync(connection, $"GRANT EXECUTE ON {Procedure} TO jornada_app_role;");
        var tampered = await RlsCoverageTests.RunMigratorAsync(connectionString);
        tampered.ExitCode.ShouldNotBe(0, "a delegation of the procedure stops the deployment (06 §9.1)");
        tampered.Output.ShouldContain($"jornada_app_role: EXECUTE GRANT ON {Procedure}");
    }

    // The Suppressible tables of the classification; none of them has the transitional grant any more (the frozen list is empty since part 33g-1f-2b).
    private static IReadOnlyList<string> Suppressible { get; } =
        [.. TestDatabase.Classification.Rules.Values.Where(static rule => rule.Class == TableClass.Suppressible).Select(static rule => rule.Table)];

    private async Task<TestDatabase> CreateAsync(bool withPunches = false, bool withNotifications = false)
    {
        var database = await TestDatabase.CreateAsync(sql, withIdentity: true, withPunches: withPunches, withNotifications: withNotifications);
        await using var connection = await database.OpenAsync();
        await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, UserA, EmployeeA, "Active");
        await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantB, UserB, EmployeeB, "Active");
        await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantB, UserBOfEmployeeA, EmployeeA, "Suspended");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, RetentionUser, "jornada_retention_role");
        return database;
    }

    private static Func<Task> MigrateAsync(TestDatabase database) =>
        () => new DatabaseMigrator([new PlatformSchemaMigration(), new IdentitySchemaMigration()], TestDatabase.Classification)
            .MigrateAsync(database.ConnectionString, TestContext.Current.CancellationToken);

    private static async Task<IReadOnlyList<string>> FindingsAsync(SqlConnection connection, RetentionInventory? inventory = null) =>
        await RetentionSignatureReader.FindAsync(
            connection,
            inventory ?? RetentionInventory.Embedded,
            TestDatabase.Classification,
            await TableCatalogReader.ReadAsync(connection, null, TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken);

    private static async Task<List<string>> FindAsync(SqlConnection connection, TenantId? tenant, Guid employee)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"EXEC {Procedure} @TenantId = @tenant, @EmployeeId = @employee;";
        command.Parameters.AddWithValue("@tenant", tenant is { } value ? value.Value : DBNull.Value);
        command.Parameters.AddWithValue("@employee", employee);
        return await ReadAsync(command);
    }

    // The permissions held by a principal, as "<object>[(<column>)] <permission> <state>".
    private static async Task<List<string>> PermissionsAsync(SqlConnection connection, string principal) =>
        [.. (await RowsAsync(connection, $"""
            SELECT ISNULL(OBJECT_SCHEMA_NAME(major_id) + N'.' + OBJECT_NAME(major_id), class_desc) + ISNULL(N'(' + COL_NAME(major_id, NULLIF(minor_id, 0)) + N')', N'')
                   + N' ' + permission_name + N' ' + state
            FROM sys.database_permissions WHERE grantee_principal_id = DATABASE_PRINCIPAL_ID(N'{principal}');
            """))];

    private static async Task<List<string>> RowsAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await ReadAsync(command);
    }

    // Each row as its columns joined by '|', in the invariant culture.
    private static async Task<List<string>> ReadAsync(SqlCommand command)
    {
        var rows = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            var row = new string[reader.FieldCount];
            for (var i = 0; i < row.Length; i++)
            {
                row[i] = Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)!;
            }

            rows.Add(string.Join('|', row));
        }

        return rows;
    }
}
