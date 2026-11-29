using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-049 (SEC-002, 06 §4.3 points 2 and 3): plain SQL on a connection, without EF Core and as the administrator of the database (row-level security has no
/// exception for any principal), sees only the tenant of its session and cannot write rows of another one; without a tenant it sees nothing.
/// </summary>
public sealed class TenantIsolationTests(SqlServerFixture sql)
{
    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_a_select_without_where_on_every_covered_table_returns_only_the_rows_of_the_tenant_of_the_session()
    {
        await using var database = await SeededAsync();
        await using var connectionA = await database.OpenAsync(TestDatabase.TenantA);
        await using var connectionB = await database.OpenAsync(TestDatabase.TenantB);

        var tables = await CoveredTablesAsync(connectionA);
        tables.ShouldContain("[sample].[SampleRecord]", "control: the policy covers the seeded table, so the loop checks something");
        foreach (var table in tables)
        {
            (await TenantsInAsync(connectionA, table)).ShouldBeSubsetOf([TestDatabase.TenantA.Value], $"{table} with the session of A shows no row of another tenant");
            (await TenantsInAsync(connectionB, table)).ShouldBeSubsetOf([TestDatabase.TenantB.Value], $"{table} with the session of B shows no row of another tenant");
        }

        (await TenantsInAsync(connectionA, "[sample].[SampleRecord]")).ShouldBe([TestDatabase.TenantA.Value], "control: the seeded table shows the rows of A");
        (await TenantsInAsync(connectionB, "[sample].[SampleRecord]")).ShouldBe([TestDatabase.TenantB.Value], "control: and of B");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_without_a_tenant_in_the_session_every_covered_table_returns_no_row()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync();

        var tables = await CoveredTablesAsync(connection);
        tables.ShouldNotBeEmpty("control: the policy covers the tables of the module");
        foreach (var table in tables)
        {
            (await CountAsync(connection, table)).ShouldBe(0, $"{table} fails closed without SESSION_CONTEXT");
        }
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_inserting_or_moving_a_row_into_another_tenant_fails_with_error_33504()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var insert = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(
            connection, "INSERT INTO sample.SampleRecord (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'foreign');", TestDatabase.TenantB.Value));
        insert.Number.ShouldBe(33504, "AFTER INSERT block predicate");

        var move = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "UPDATE sample.SampleRecord SET TenantId = @tenant;", TestDatabase.TenantB.Value));
        move.Number.ShouldBe(33504, "AFTER UPDATE block predicate");

        (await ExecuteAsync(connection, "INSERT INTO sample.SampleRecord (Id, TenantId, Note) VALUES (NEWID(), @tenant, N'own');", TestDatabase.TenantA.Value))
            .ShouldBe(1, "control: a row of the tenant of the session is inserted");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_the_tenant_of_a_session_is_read_only_a_second_set_fails()
    {
        await using var database = await SeededAsync();
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var failure = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(
            connection, "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant;", TestDatabase.TenantB.Value));

        failure.Number.ShouldBe(15664, "the key was set with @read_only = 1");
        (await TenantsInAsync(connection, "sample.SampleRecord")).ShouldBe([TestDatabase.TenantA.Value], "the session still belongs to A");
    }

    private async Task<TestDatabase> SeededAsync()
    {
        var database = await TestDatabase.CreateAsync(sql);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1", "a2");
        await database.AddRecordsAsync(TestDatabase.TenantB, "b1");
        return database;
    }

    // The tables of the policy, read from the catalog: the test covers every table the migrator covered, not a list written here.
    internal static async Task<List<string>> CoveredTablesAsync(SqlConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT DISTINCT QUOTENAME(OBJECT_SCHEMA_NAME(p.target_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(p.target_object_id))
            FROM sys.security_predicates AS p WHERE p.predicate_type = 0;
            """;
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            tables.Add(reader.GetString(0));
        }

        return tables;
    }

    internal static async Task<List<Guid>> TenantsInAsync(SqlConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT DISTINCT TenantId FROM {table};";
        var tenants = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            tenants.Add(reader.GetGuid(0));
        }

        return tenants;
    }

    private static async Task<int> CountAsync(SqlConnection connection, string table)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private static async Task<int> ExecuteAsync(SqlConnection connection, string sql, Guid tenant)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@tenant", tenant);
        return await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
