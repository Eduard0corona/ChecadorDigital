using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// SEC-004 (05 §4.4, 06 §4.3 point 5): the roles of the application identities get table by table what their class allows, and none of them can change the
/// schema or the row-level security policy.
/// </summary>
public sealed class DatabasePermissionsTests(SqlServerFixture sql)
{
    private static readonly string[] Roles = ["jornada_app_role", "jornada_worker_role", "jornada_identity_role", "jornada_retention_role", "jornada_reader_role"];

    private static readonly string[] SampleTables = ["sample.SampleRecord", "sample.SampleEvent", "sample.SampleCorrection"];

    [Fact]
    public async Task SEC_004_no_role_of_the_application_can_alter_the_security_policy_or_the_schema()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();

        foreach (var role in Roles)
        {
            var user = "test_" + role;
            await CreateUserInRoleAsync(connection, user, role);
            List<string> onDatabase;
            var onSchemasAndTables = new List<string>();
            await using (ImpersonateAsync(connection, user))
            {
                onDatabase = await ListAsync(connection, "SELECT permission_name FROM fn_my_permissions(NULL, 'DATABASE');");

                // fn_my_permissions(NULL, 'DATABASE') does not see a grant on a schema or a table: an ALTER or CONTROL there would let a role drop or
                // disable the append-only trigger or alter the table.
                foreach (var schema in (string[])["sample", "Security"])
                {
                    onSchemasAndTables.AddRange(await ListAsync(connection, $"SELECT N'{schema}: ' + permission_name FROM fn_my_permissions(N'{schema}', 'SCHEMA');"));
                }

                foreach (var table in SampleTables)
                {
                    onSchemasAndTables.AddRange(await ListAsync(
                        connection, $"SELECT N'{table}: ' + permission_name FROM fn_my_permissions(N'{table}', 'OBJECT') WHERE subentity_name = N'';"));
                }

                // And the attempts themselves (08, SEC-004: "intenta ALTER TABLE"): each one is refused.
                await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "ALTER TABLE sample.SampleEvent ADD Tampered int NULL;"));
                await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DISABLE TRIGGER [sample].[TR_SampleEvent_AppendOnly] ON sample.SampleEvent;"));
                await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "ALTER SECURITY POLICY Security.TenantIsolation WITH (STATE = OFF);"));
            }

            onDatabase.ShouldContain("CONNECT", customMessage: $"control: {role} reads its own permissions");
            onDatabase.ShouldNotContain("ALTER ANY SECURITY POLICY", customMessage: role);
            onDatabase.ShouldNotContain(permission => permission.StartsWith("CREATE ", StringComparison.Ordinal), $"{role} has no DDL");
            onDatabase.ShouldNotContain(permission => permission == "ALTER" || permission == "CONTROL" || permission.StartsWith("ALTER ANY", StringComparison.Ordinal), role);
            onSchemasAndTables.ShouldNotContain(
                permission => permission.EndsWith(": ALTER", StringComparison.Ordinal) || permission.EndsWith(": CONTROL", StringComparison.Ordinal)
                    || permission.EndsWith(": TAKE OWNERSHIP", StringComparison.Ordinal),
                $"{role} has no ALTER, CONTROL or TAKE OWNERSHIP on a schema or a table");
        }

        // Nothing changed: the column was not added, the trigger is enabled and the policy is on.
        (await ListAsync(connection, "SELECT name FROM sys.columns WHERE object_id = OBJECT_ID(N'sample.SampleEvent') AND name = N'Tampered';")).ShouldBeEmpty();
        (await ListAsync(connection, "SELECT name FROM sys.triggers WHERE name = N'TR_SampleEvent_AppendOnly' AND is_disabled = 0;")).ShouldHaveSingleItem();
        (await ListAsync(connection, "SELECT name FROM sys.security_policies WHERE name = N'TenantIsolation' AND is_enabled = 1;")).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task SEC_004_the_reader_role_only_reads_and_the_application_role_has_full_dml_on_a_mutable_table()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await CreateUserInRoleAsync(connection, "test_reader", "jornada_reader_role");
        await CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");

        await using (ImpersonateAsync(connection, "test_api"))
        {
            await AppendOnlyTests.ExecuteAsync(connection, "INSERT INTO sample.SampleRecord (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'row');");
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE sample.SampleRecord SET Note = N'edited';")).ShouldBe(1);
        }

        await using (ImpersonateAsync(connection, "test_reader"))
        {
            (await ListAsync(connection, "SELECT Note FROM sample.SampleRecord;")).ShouldBe(["edited"]);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, "INSERT INTO sample.SampleRecord (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'x');"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE sample.SampleRecord SET Note = N'x';"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM sample.SampleRecord;"))).Number.ShouldBe(229);
        }

        await using (ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM sample.SampleRecord;")).ShouldBe(1);
        }
    }

    internal static async Task CreateUserInRoleAsync(SqlConnection connection, string user, string role)
    {
        await AppendOnlyTests.ExecuteAsync(connection, $"IF DATABASE_PRINCIPAL_ID(N'{user}') IS NULL CREATE USER [{user}] WITHOUT LOGIN; ALTER ROLE [{role}] ADD MEMBER [{user}];");
    }

    /// <summary>Runs the next statements of the connection as a database user (a user without login stands for a contained Entra user).</summary>
    internal static Impersonation ImpersonateAsync(SqlConnection connection, string user)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"EXECUTE AS USER = N'{user}';";
        command.ExecuteNonQuery();
        return new Impersonation(connection);
    }

    private static async Task<List<string>> ListAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    internal sealed class Impersonation(SqlConnection connection) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "REVERT;";
            await command.ExecuteNonQueryAsync();
        }
    }
}
