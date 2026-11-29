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

    [Fact]
    public async Task SEC_004_no_role_of_the_application_can_alter_the_security_policy_or_the_schema()
    {
        await using var database = await TestDatabase.CreateAsync(sql);
        await using var connection = await database.OpenAsync();

        foreach (var role in Roles)
        {
            var user = "test_" + role;
            await CreateUserInRoleAsync(connection, user, role);
            List<string> permissions;
            await using (ImpersonateAsync(connection, user))
            {
                permissions = await ListAsync(connection, "SELECT permission_name FROM fn_my_permissions(NULL, 'DATABASE');");
            }

            permissions.ShouldContain("CONNECT", customMessage: $"control: {role} reads its own permissions");
            permissions.ShouldNotContain("ALTER ANY SECURITY POLICY", customMessage: role);
            permissions.ShouldNotContain(permission => permission.StartsWith("CREATE ", StringComparison.Ordinal), $"{role} has no DDL");
            permissions.ShouldNotContain(permission => permission == "ALTER" || permission == "CONTROL" || permission.StartsWith("ALTER ANY", StringComparison.Ordinal), role);
        }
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
