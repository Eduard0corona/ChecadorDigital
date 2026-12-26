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
/// One SQL Server 2022 container for the whole assembly (Testcontainers), with a new database per test (empty, or the copy of a template migrated once:
/// <see cref="CreateDatabaseFromTemplateAsync"/>), so tests run in parallel without seeing each other's rows. Each database is dropped when its test is done
/// (<see cref="DropDatabaseAsync"/>): the files of a database stay on the disk of the runner until it is dropped, and the suite creates one per test. <see cref="TestDatabase"/> drops its own when disposed; a database that its test never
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
        var name = await NewDatabaseNameAsync();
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
    /// Creates a new database of the test as a copy of a template and returns its connection string, like <see cref="CreateDatabaseAsync"/>. The first
    /// request of each <paramref name="key"/> builds the template: a new database of <see cref="CreateDatabaseAsync"/> that <paramref name="build"/> fills
    /// (the real <c>DatabaseMigrator</c>, for <see cref="TestDatabase"/>), saved to a backup in the container and dropped; every request, the first one too,
    /// restores that backup under a new name. So each test still gets its own database, which it may change as it likes, with exactly what the build left,
    /// and the migrator runs once per key instead of once per test: since BLK-F1-033 each run makes the certificates of the signed procedures of
    /// <c>retention</c> again (06 §9.1), some 0.6 s of CPU of the server each (RSA key), and a migration of the whole product took 12 to 19 s against 0.4 s
    /// for a restore (24-dic-2026). A build that fails is not kept: the next request of its key builds it again (and fails the same way).
    /// </summary>
    /// <param name="key">What the build makes: two requests with the same key must want the same database.</param>
    /// <param name="readCommittedSnapshot">As in <see cref="CreateDatabaseAsync"/>; part of the template, so it goes with the key.</param>
    /// <param name="build">Fills the template, given its connection string (as the administrator of the container).</param>
    public async Task<string> CreateDatabaseFromTemplateAsync(string key, bool readCommittedSnapshot, Func<string, Task> build)
    {
        var template = await TemplateAsync(key, readCommittedSnapshot, build);
        var name = await NewDatabaseNameAsync();
        await RestoreAsync(template, name);
        return new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = name }.ConnectionString;
    }

    /// <summary>
    /// Replaces a database of the test that nobody has used yet with the copy of a template (<see cref="CreateDatabaseFromTemplateAsync"/>) under the same
    /// name, so that every connection string of it stays valid: it is dropped (with its pools) and restored. Its logins and their users are not kept.
    /// </summary>
    /// <param name="connectionString">The connection string of the database to replace.</param>
    /// <param name="key">As in <see cref="CreateDatabaseFromTemplateAsync"/>.</param>
    /// <param name="readCommittedSnapshot">As in <see cref="CreateDatabaseFromTemplateAsync"/>.</param>
    /// <param name="build">As in <see cref="CreateDatabaseFromTemplateAsync"/>.</param>
    public async Task ReplaceWithTemplateAsync(string connectionString, string key, bool readCommittedSnapshot, Func<string, Task> build)
    {
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (!DatabaseName().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' is not a database of the tests.", nameof(connectionString));
        }

        var template = await TemplateAsync(key, readCommittedSnapshot, build);
        if (!await DropDatabaseAsync(connectionString))
        {
            throw new InvalidOperationException($"{name} could not be dropped to replace it with its template.");
        }

        _undropped[name] = TestContext.Current.Test?.UniqueID;
        await RestoreAsync(template, name);
    }

    private async Task<Template> TemplateAsync(string key, bool readCommittedSnapshot, Func<string, Task> build)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(build);
        var templateKey = (readCommittedSnapshot ? "rcsi:" : "rc:") + key;
        var lazy = _templates.GetOrAdd(templateKey, _ => new Lazy<Task<Template>>(() => BuildTemplateAsync(readCommittedSnapshot, build)));
        try
        {
            return await lazy.Value;
        }
        catch
        {
            _templates.TryRemove(new KeyValuePair<string, Lazy<Task<Template>>>(templateKey, lazy));
            throw;
        }
    }

    private async Task RestoreAsync(Template template, string name)
    {
        await using var connection = new SqlConnection(MasterConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 300;
        command.CommandText = $"RESTORE DATABASE [{name}] FROM DISK = N'{template.Backup}' WITH "
            + string.Join(", ", template.Files.Select(file => $"MOVE N'{file.Logical}' TO N'{DataPath}{name}{file.Suffix}'"))
            + ";";
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<Template> BuildTemplateAsync(bool readCommittedSnapshot, Func<string, Task> build)
    {
        var connectionString = await CreateDatabaseAsync(readCommittedSnapshot);
        var name = new SqlConnectionStringBuilder(connectionString).InitialCatalog;

        // Not a database of the test that asked first: it is dropped below, never as a leftover of that test.
        _undropped[name] = null;
        try
        {
            await build(connectionString);
            var backup = $"{DataPath}template_{name}.bak";
            var files = new List<(string Logical, string Suffix)>();
            await using var connection = new SqlConnection(MasterConnectionString);
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT name, type FROM sys.master_files WHERE database_id = DB_ID(@name) ORDER BY file_id;";
                command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128).Value = name;
                await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                var data = 0;
                while (await reader.ReadAsync(TestContext.Current.CancellationToken))
                {
                    files.Add((reader.GetString(0), reader.GetByte(1) == 1 ? "_log.ldf" : data++ == 0 ? ".mdf" : $"_{data}.ndf"));
                }
            }

            await using (var command = connection.CreateCommand())
            {
                command.CommandTimeout = 300;
                command.CommandText = $"BACKUP DATABASE [{name}] TO DISK = N'{backup}' WITH COPY_ONLY, INIT, FORMAT;";
                await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }

            return new Template(backup, files);
        }
        finally
        {
            await DropDatabaseAsync(connectionString);
        }
    }

    /// <summary>A new name of a database of the test, recorded as not dropped yet under the test that asks for it.</summary>
    private async Task<string> NewDatabaseNameAsync()
    {
        await DropLeftoversAsync();
        var name = "jornada_" + Guid.NewGuid().ToString("N");
        _undropped[name] = TestContext.Current.Test?.UniqueID;
        return name;
    }

    /// <summary>The templates of <see cref="CreateDatabaseFromTemplateAsync"/>, by key, each built once.</summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<Template>>> _templates = new();

    /// <summary>The backup of a template and its files: the logical name of each and the end of the name of its copy.</summary>
    private sealed record Template(string Backup, IReadOnlyList<(string Logical, string Suffix)> Files);

    /// <summary>Where SQL Server keeps the files of the databases in the container.</summary>
    private const string DataPath = "/var/opt/mssql/data/";

    /// <summary>
    /// Drops a database of <see cref="CreateDatabaseAsync"/>, given its connection string, so that its files do not stay on the disk of the runner until
    /// the end of the assembly. Best effort: it never throws (a failure only writes to the output of the test), so that it never hides the failure of a
    /// test nor fails one that passed. It clears the pool of the connection string and kills the sessions still connected to the database (EF Core opens
    /// its connections with its own Application Name, so they sit in another pool, as do those of other logins): they are idle connections of pools of this
    /// database alone, which no other test uses. Clearing every pool instead would also empty the pools of the tests that run in parallel, among them those
    /// of TST-051, which check what a reused pooled connection carries. Without the kills, <c>ROLLBACK IMMEDIATE</c> took some 3 s per database; it stays
    /// for a session that connects in between. A session id is reused by SQL Server as soon as its session ends, and the pool just cleared closes its
    /// connections while the list is read: each kill checks first that the id is still the session that was listed (same <c>login_time</c>) and still in
    /// this database, or it would end the connection of a test running in parallel that got the id meanwhile (a "transport-level error" or a "kill
    /// state" in a test that had nothing to do with this database). Returns whether the database is gone.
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
                        DECLARE @session int, @login datetime, @kill nvarchar(30);
                        DECLARE sessions CURSOR LOCAL STATIC READ_ONLY FOR
                            SELECT session_id, login_time FROM sys.dm_exec_sessions
                            WHERE database_id = DB_ID(@name) AND is_user_process = 1 AND session_id <> @@SPID;
                        OPEN sessions;
                        FETCH NEXT FROM sessions INTO @session, @login;
                        WHILE @@FETCH_STATUS = 0
                        BEGIN
                            -- Only the very session listed, still in this database: its id may belong by now to a connection of another test.
                            IF EXISTS (SELECT 1 FROM sys.dm_exec_sessions
                                       WHERE session_id = @session AND login_time = @login AND database_id = DB_ID(@name))
                            BEGIN
                                BEGIN TRY
                                    SET @kill = N'KILL ' + CAST(@session AS nvarchar(10)) + N';';
                                    EXEC (@kill);
                                END TRY
                                BEGIN CATCH
                                    -- It ended meanwhile: nothing to kill.
                                END CATCH;
                            END;
                            FETCH NEXT FROM sessions INTO @session, @login;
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

    /// <summary>
    /// Before the container goes, copies the error log of SQL Server (/var/opt/mssql/log/errorlog*) to the folder that JORNADA_SQL_LOG_DIR names, if it is
    /// set (CI uploads it when the job fails). The suite has fallen with "session is in the kill state", "RESTORE DATABASE is terminating abnormally" and
    /// "Connection was terminated", whose cause only the error log of the server says. Its databases are synthetic: no personal data. Reading it never fails the
    /// suite.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Environment.GetEnvironmentVariable("JORNADA_SQL_LOG_DIR") is { Length: > 0 } folder)
        {
            try
            {
                Directory.CreateDirectory(folder);
                var listing = await _container.ExecAsync(["/bin/sh", "-c", "ls /var/opt/mssql/log"]);
                foreach (var file in listing.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(static file => file.StartsWith("errorlog", StringComparison.OrdinalIgnoreCase)))
                {
                    await File.WriteAllBytesAsync(Path.Combine(folder, file), await _container.ReadFileAsync($"/var/opt/mssql/log/{file}"));
                }
            }
#pragma warning disable CA1031 // A diagnostic copy that fails must not fail the suite or hide its result.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                await Console.Error.WriteLineAsync($"The error log of SQL Server could not be copied: {exception.GetType().Name}.");
            }
        }

        await _container.DisposeAsync();
    }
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
