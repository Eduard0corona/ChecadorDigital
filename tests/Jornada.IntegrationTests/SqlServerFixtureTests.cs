using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The support of the tests drops the database of each test when it is done (<see cref="SqlServerFixture.DropDatabaseAsync"/>), so that the disk of the
/// runner does not fill with one database per test of the whole suite: disposing a <see cref="TestDatabase"/> drops it, even with connections in the pool
/// or still open; a bare database of <see cref="SqlServerFixture.CreateDatabaseAsync"/> is dropped through its connection string; one that its test never
/// disposed is dropped as a leftover once the test has finished, and not before; and it never drops a database that is not one of the tests.
/// </summary>
public sealed class SqlServerFixtureTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Disposing_a_test_database_drops_it_even_with_pooled_connections()
    {
        var database = await TestDatabase.CreateAsync(sql);
        await database.AddRecordsAsync(TestDatabase.TenantA, "a1");
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            // Back to the pool when disposed: the drop clears it.
        }

        (await ExistsAsync(database.ConnectionString)).ShouldBeTrue("control: the database exists while the test uses it");

        await database.DisposeAsync();

        (await ExistsAsync(database.ConnectionString)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_bare_database_is_dropped_even_with_a_connection_still_open()
    {
        var bare = await sql.CreateDatabaseAsync();
        await using var open = new SqlConnection(bare);
        await open.OpenAsync(Token);

        (await sql.DropDatabaseAsync(bare)).ShouldBeTrue();

        (await ExistsAsync(bare)).ShouldBeFalse();
        (await sql.DropDatabaseAsync(bare)).ShouldBeTrue("dropping it again finds it gone");
    }

    [Fact]
    public async Task A_database_its_test_never_disposed_is_dropped_as_a_leftover_once_the_test_has_finished()
    {
        // Only the leftovers of this test, with no margin: those of the tests that run in parallel keep theirs.
        var self = TestContext.Current.Test!.UniqueID;
        var leftover = await TestDatabase.CreateAsync(sql);

        await sql.DropLeftoversAsync(TimeSpan.Zero, self);
        (await ExistsAsync(leftover.ConnectionString)).ShouldBeTrue("control: its test is still running");

        // What RecordFinishedTestsAttribute does after the test method.
        SqlServerFixture.TestFinished(self);
        await sql.DropLeftoversAsync(TimeSpan.Zero, self);

        (await ExistsAsync(leftover.ConnectionString)).ShouldBeFalse();
        await leftover.Services.DisposeAsync();
    }

    [Fact]
    public async Task It_never_drops_a_database_that_is_not_one_of_the_tests()
    {
        var bare = await sql.CreateDatabaseAsync();
        try
        {
            var master = new SqlConnectionStringBuilder(bare) { InitialCatalog = "master" }.ConnectionString;

            (await sql.DropDatabaseAsync(master)).ShouldBeFalse();
            (await sql.DropDatabaseAsync(new SqlConnectionStringBuilder(bare) { InitialCatalog = "jornada_x]; DROP DATABASE [master" }.ConnectionString))
                .ShouldBeFalse();

            (await ExistsAsync(master)).ShouldBeTrue();
        }
        finally
        {
            await sql.DropDatabaseAsync(bare);
        }
    }

    private static async Task<bool> ExistsAsync(string connectionString)
    {
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.databases WHERE name = @name;";
        command.Parameters.AddWithValue("@name", name);
        return (int)(await command.ExecuteScalarAsync(Token))! == 1;
    }
}
