using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(Jornada.IntegrationTests.Support.SqlServerFixture))]
[assembly: Jornada.IntegrationTests.Support.RecordFinishedTests]

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// One SQL Server 2022 container for the whole assembly (Testcontainers), with a new empty database per test, so tests run in parallel without seeing each
/// other's rows. Each database is dropped when its test is done (<see cref="DropDatabaseAsync"/>): the files of a database stay on the disk of the runner
/// until it is dropped, and the suite creates one per test. <see cref="TestDatabase"/> drops its own when disposed; a database that its test never
/// disposed (a world that holds one and is not disposable) is dropped as a leftover once its test has finished. The cumulative update is pinned and is the one of compose.yaml and of the E2E job of ci-frontend.yml (change the three together).
/// </summary>
public sealed partial class SqlServerFixture : IAsyncLifetime
{
    /// <summary>The image: SQL Server 2022, the cumulative update of compose.yaml.</summary>
    public const string Image = "mcr.microsoft.com/mssql/server:2022-CU27-GDR2-ubuntu-22.04";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).Build();

    /// <summary>
    /// Creates a new empty database and returns its connection string (as the administrator of the container: row-level security applies to it too). With
    /// <paramref name="readCommittedSnapshot"/>, reads under READ COMMITTED use row versions, as in Azure SQL Database, where it is on by default (05 §11.3,
    /// ADR-019): a read does not wait for a write that is not committed yet. SQL Server 2022 has it off by default.
    /// </summary>
    public async Task<string> CreateDatabaseAsync(bool readCommittedSnapshot = false)
    {
        await DropLeftoversAsync();
        var name = "jornada_" + Guid.NewGuid().ToString("N");
        _undropped[name] = TestContext.Current.Test?.UniqueID;
        await using (var connection = new SqlConnection(_container.GetConnectionString()))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE [{name}];" + (readCommittedSnapshot ? $" ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON;" : string.Empty);
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        return new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = name }.ConnectionString;
    }

    /// <summary>
    /// Drops a database of <see cref="CreateDatabaseAsync"/>, given its connection string, so that its files do not stay on the disk of the runner until
    /// the end of the assembly. Best effort: it never throws (a failure only writes to the output of the test), so that it never hides the failure of a
    /// test nor fails one that passed. It clears the pool of the connection string and kills the sessions still connected to the database (EF Core opens
    /// its connections with its own Application Name, so they sit in another pool, as do those of other logins): they are idle connections of pools of this
    /// database alone, which no other test uses. Clearing every pool instead would also empty the pools of the tests that run in parallel, among them those
    /// of TST-051, which check what a reused pooled connection carries. Without the kills, <c>ROLLBACK IMMEDIATE</c> took some 3 s per database; it stays
    /// for a session that connects in between. Returns whether the database is gone.
    /// </summary>
    public async Task<bool> DropDatabaseAsync(string connectionString)
    {
        string name;
        try
        {
            name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        }
        catch (ArgumentException exception)
        {
            Report($"the connection string could not be read ({exception.GetType().Name})");
            return false;
        }

        // Only the names that CreateDatabaseAsync makes: never master nor a database of someone else. QUOTENAME quotes it anyway.
        if (!DatabaseName().IsMatch(name))
        {
            Report($"'{name}' is not a database of the tests");
            return false;
        }

        using (var pooled = new SqlConnection(connectionString))
        {
            SqlConnection.ClearPool(pooled);
        }

        Exception? last = null;
        for (var attempt = 1; attempt <= DropAttempts; attempt++)
        {
            try
            {
                await using var connection = new SqlConnection(MasterConnectionString);
                await connection.OpenAsync(CancellationToken.None);
                await using var command = connection.CreateCommand();
                command.CommandTimeout = 120;
                command.CommandText = """
                    IF DB_ID(@name) IS NOT NULL
                    BEGIN
                        DECLARE @session int, @kill nvarchar(30);
                        DECLARE sessions CURSOR LOCAL FAST_FORWARD FOR
                            SELECT session_id FROM sys.dm_exec_sessions WHERE database_id = DB_ID(@name) AND is_user_process = 1 AND session_id <> @@SPID;
                        OPEN sessions;
                        FETCH NEXT FROM sessions INTO @session;
                        WHILE @@FETCH_STATUS = 0
                        BEGIN
                            BEGIN TRY
                                SET @kill = N'KILL ' + CAST(@session AS nvarchar(10)) + N';';
                                EXEC (@kill);
                            END TRY
                            BEGIN CATCH
                                -- It ended meanwhile: nothing to kill.
                            END CATCH;
                            FETCH NEXT FROM sessions INTO @session;
                        END;
                        CLOSE sessions;
                        DEALLOCATE sessions;
                        DECLARE @quoted nvarchar(258) = QUOTENAME(@name);
                        EXEC (N'ALTER DATABASE ' + @quoted + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + @quoted + N';');
                    END;
                    SELECT CASE WHEN DB_ID(@name) IS NULL THEN 1 ELSE 0 END;
                    """;
                command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = name;
                if ((int)(await command.ExecuteScalarAsync(CancellationToken.None))! == 1)
                {
                    _undropped.TryRemove(name, out _);
                    return true;
                }
            }
            catch (Exception exception) // Best effort: whatever the cause, the test keeps its own result.
            {
                last = exception;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), CancellationToken.None);
        }

        Report($"{name} could not be dropped after {DropAttempts} attempts ({last?.Message ?? "it still exists"})");
        return false;
    }

    private const int DropAttempts = 3;

    /// <summary>The databases not dropped yet, with the unique id of the test that created each one (none outside a test).</summary>
    private readonly ConcurrentDictionary<string, string?> _undropped = new();

    /// <summary>When each test finished (<see cref="RecordFinishedTestsAttribute"/>), by its unique id, as a <see cref="Stopwatch"/> timestamp.</summary>
    private static readonly ConcurrentDictionary<string, long> FinishedTests = new();

    /// <summary>
    /// How long after its test finished a database that was not dropped counts as a leftover. The attribute runs after the test method but before the test
    /// class is disposed, which may still dispose a database it holds; the margin lets that finish first.
    /// </summary>
    private static readonly TimeSpan LeftoverGrace = TimeSpan.FromSeconds(30);

    internal static void TestFinished(string uniqueId) => FinishedTests[uniqueId] = Stopwatch.GetTimestamp();

    /// <summary>
    /// Drops the leftovers: the databases of tests that finished more than <paramref name="grace"/> (by default <see cref="LeftoverGrace"/>) ago without
    /// dropping them; with <paramref name="ofTest"/>, only those of that test.
    /// </summary>
    internal async Task DropLeftoversAsync(TimeSpan? grace = null, string? ofTest = null)
    {
        foreach (var (name, test) in _undropped)
        {
            if (test is not null && (ofTest is null || test == ofTest) && FinishedTests.TryGetValue(test, out var finished) && Stopwatch.GetElapsedTime(finished) >= (grace ?? LeftoverGrace)
                && _undropped.TryRemove(name, out _))
            {
                await DropDatabaseAsync(new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = name }.ConnectionString);
            }
        }
    }

    [GeneratedRegex("^jornada_[0-9a-f]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex DatabaseName();

    private string MasterConnectionString => new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = "master" }.ConnectionString;

    private static void Report(string message) =>
        TestContext.Current.TestOutputHelper?.WriteLine($"SqlServerFixture: the test database was not dropped: {message}.");

    /// <summary>Where the server audit writes (a folder of the container that SQL Server can write).</summary>
    public const string AuditPath = "/var/opt/mssql/data/";

    /// <summary>
    /// Starts the container and creates the server audit <c>JornadaAudit</c>, as the administrator of a SQL Server does: the migrator only adds to it the
    /// database audit specification of the append-only tables (Azure SQL Database configures its audit through the infrastructure as code).
    /// </summary>
    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE SERVER AUDIT JornadaAudit TO FILE (FILEPATH = '{AuditPath}'); ALTER SERVER AUDIT JornadaAudit WITH (STATE = ON);";
        await command.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

/// <summary>Records when each test of the assembly finished, so that <see cref="SqlServerFixture"/> drops the databases that a test left behind.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class RecordFinishedTestsAttribute : BeforeAfterTestAttribute
{
    public override void After(MethodInfo methodUnderTest, IXunitTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        SqlServerFixture.TestFinished(test.UniqueID);
    }
}
