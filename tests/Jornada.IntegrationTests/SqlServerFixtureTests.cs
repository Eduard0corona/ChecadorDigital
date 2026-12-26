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
    public async Task Dropping_a_database_leaves_the_connections_of_another_one_alone()
    {
        // B: another test's database, with an open transaction and idle connections in its pool, under another Application Name too.
        var a = await sql.CreateDatabaseAsync();
        var b = await sql.CreateDatabaseAsync();
        try
        {
            await using var busy = new SqlConnection(b);
            await busy.OpenAsync(Token);
            await using (var create = busy.CreateCommand())
            {
                create.CommandText = "CREATE TABLE dbo.Probe (Id int NOT NULL);";
                await create.ExecuteNonQueryAsync(Token);
            }

            await using var transaction = (SqlTransaction)await busy.BeginTransactionAsync(Token);
            await using (var insert = busy.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = "INSERT dbo.Probe (Id) VALUES (1);";
                await insert.ExecuteNonQueryAsync(Token);
            }

            var otherPool = new SqlConnectionStringBuilder(b) { ApplicationName = "other-pool" }.ConnectionString;
            var killsBefore = await KillsAsync(b);
            await PoolAsync(b, 3);
            await PoolAsync(otherPool, 3);
            var pooledBefore = await SessionsAsync(b, "other-pool");
            pooledBefore.Count.ShouldBe(3, "control: the idle connections of B's other pool are sessions of the server");

            // A, dropped while it has open and pooled connections of its own, many times over in parallel with the work on B.
            var rounds = Enumerable.Range(0, 5).Select(async _ =>
            {
                var victim = await sql.CreateDatabaseAsync();
                await using var open = new SqlConnection(victim);
                await open.OpenAsync(Token);
                await PoolAsync(new SqlConnectionStringBuilder(victim) { ApplicationName = "victim-pool" }.ConnectionString, 2);
                (await sql.DropDatabaseAsync(victim)).ShouldBeTrue();
                (await ExistsAsync(victim)).ShouldBeFalse();
            });
            var work = Enumerable.Range(0, 20).Select(async _ =>
            {
                await using var pooled = new SqlConnection(otherPool);
                await pooled.OpenAsync(Token);
                await using var select = pooled.CreateCommand();
                select.CommandText = "SELECT 1;";
                (await select.ExecuteScalarAsync(Token)).ShouldBe(1);
            });
            await Task.WhenAll(rounds.Concat(work).Append(DropOnceAsync(a)));

            // B's transaction and its connection survived: it still sees its own uncommitted row and commits it.
            await using (var count = busy.CreateCommand())
            {
                count.Transaction = transaction;
                count.CommandText = "SELECT COUNT(*) FROM dbo.Probe;";
                (await count.ExecuteScalarAsync(Token)).ShouldBe(1);
            }

            await transaction.CommitAsync(Token);
            (await ExistsAsync(b)).ShouldBeTrue();

            // B's pool survived too: the physical connections it held before the drops are still open (same session and the same instant it
            // connected), so the drops cleared only the pools of their own databases. Clearing every pool would close them, even after the work reused them.
            pooledBefore.Except(await SessionsAsync(b, "other-pool")).ShouldBeEmpty("a drop must clear the pool of its own database only");

            // The property itself: no session was killed by its id. SQL Server logs every KILL ("Process ID N was killed by hostname …"), not the
            // connections that ROLLBACK IMMEDIATE ends, so a drop that killed sessions again would show here even without an id being reused.
            (await KillsAsync(b)).ShouldBe(killsBefore, "a drop must never kill a session by its id");
            (await sql.DropDatabaseAsync(a)).ShouldBeTrue("dropping it again finds it gone");
        }
        finally
        {
            // Its own pools only, never every pool: the tests that run in parallel keep theirs.
            using (var other = new SqlConnection(new SqlConnectionStringBuilder(b) { ApplicationName = "other-pool" }.ConnectionString))
            {
                SqlConnection.ClearPool(other);
            }

            await sql.DropDatabaseAsync(a);
            await sql.DropDatabaseAsync(b);
        }

        async Task DropOnceAsync(string connectionString)
        {
            await using var open = new SqlConnection(connectionString);
            await open.OpenAsync(Token);
            (await sql.DropDatabaseAsync(connectionString)).ShouldBeTrue();
            (await ExistsAsync(connectionString)).ShouldBeFalse();
        }
    }

    /// <summary>How many kills of a session by its id the current errorlog of the server holds.</summary>
    private static async Task<int> KillsAsync(string connectionString)
    {
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", ApplicationName = "errorlog" }.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "EXEC sys.sp_readerrorlog 0, 1, N'was killed by';";
        await using var reader = await command.ExecuteReaderAsync(Token);
        var kills = 0;
        while (await reader.ReadAsync(Token))
        {
            kills++;
        }

        return kills;
    }

    /// <summary>The physical connections to the database of <paramref name="connectionString"/> under <paramref name="applicationName"/>: each session
    /// with the instant it connected, so that a new connection that reuses the id of a closed one does not pass for it.</summary>
    private static async Task<List<(short Session, DateTime ConnectedAt)>> SessionsAsync(string connectionString, string applicationName)
    {
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", ApplicationName = "sessions" }.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT s.session_id, c.connect_time
            FROM sys.dm_exec_sessions AS s
            JOIN sys.dm_exec_connections AS c ON c.session_id = s.session_id
            WHERE s.program_name = @application AND s.database_id = DB_ID(@name);
            """;
        command.Parameters.AddWithValue("@application", applicationName);
        command.Parameters.AddWithValue("@name", name);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var sessions = new List<(short, DateTime)>();
        while (await reader.ReadAsync(Token))
        {
            sessions.Add((reader.GetInt16(0), reader.GetDateTime(1)));
        }

        return sessions;
    }

    /// <summary>Opens <paramref name="count"/> connections at once and gives them back to their pool, where they stay idle.</summary>
    private static async Task PoolAsync(string connectionString, int count)
    {
        var connections = new List<SqlConnection>();
        for (var i = 0; i < count; i++)
        {
            var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(Token);
            connections.Add(connection);
        }

        foreach (var connection in connections)
        {
            await connection.DisposeAsync();
        }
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
