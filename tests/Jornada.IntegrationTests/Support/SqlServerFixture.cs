using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

[assembly: AssemblyFixture(typeof(Jornada.IntegrationTests.Support.SqlServerFixture))]

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// One SQL Server 2022 container for the whole assembly (Testcontainers), with a new empty database per test, so tests run in parallel without seeing each
/// other's rows. Each database is dropped when its test is done (<see cref="DropDatabaseAsync"/>): the files of a database stay on the disk of the runner
/// until it is dropped, and the suite creates one per test. The cumulative update is pinned and is the one of compose.yaml and of the E2E job of ci-frontend.yml (change the three together).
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
        var name = "jornada_" + Guid.NewGuid().ToString("N");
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
    /// test nor fails one that passed. It clears the pool of the connection string first and closes, with <c>ROLLBACK IMMEDIATE</c>, any other connection
    /// still open on the database. Returns whether the database is gone.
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
                        DECLARE @quoted nvarchar(258) = QUOTENAME(@name);
                        EXEC (N'ALTER DATABASE ' + @quoted + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ' + @quoted + N';');
                    END;
                    SELECT CASE WHEN DB_ID(@name) IS NULL THEN 1 ELSE 0 END;
                    """;
                command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = name;
                if ((int)(await command.ExecuteScalarAsync(CancellationToken.None))! == 1)
                {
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
