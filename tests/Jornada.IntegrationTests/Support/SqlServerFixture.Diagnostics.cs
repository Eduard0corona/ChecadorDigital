using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Microsoft.Data.SqlClient;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The diagnosis of the intermittent failures of SEC-006 (a timeout reading the head of a chain) and TST-066 ("an error occurred while generating a key"),
/// #606. It only observes: no lock, timeout, plan, test or production code changes. Only on the instance that this fixture started (the server must name
/// itself as the container) it turns on the report of processes blocked for 10 s and an Extended Events session filtered to the user databases (the
/// databases of the tests), bounded to 4 files of 20 MB, and removes both (restoring the configuration) when the assembly ends. It exports only the
/// allowlist projection of <see cref="SqlDiagnostics"/>; a part that fails is reported and the suite goes on.
/// </summary>
public sealed partial class SqlServerFixture
{
    private const string DiagnosticsSession = "JornadaDiagnostics";

    private const string DiagnosticsFile = "/var/opt/mssql/log/JornadaDiagnostics";

    /// <summary>The SQL errors that SQL Server raised to our code: every error of the exception and the frames of our code, never the message.</summary>
    private static readonly ConcurrentQueue<object?[]> SqlErrors = new();

    private static readonly ConditionalWeakTable<SqlException, HashSet<string>> SqlErrorFrames = [];

    private static int _sqlErrorIds;

    private (int Advanced, int Threshold)? _configurationBefore;

    /// <summary>Whether the Extended Events session of the diagnosis runs (on the ephemeral instance of the tests).</summary>
    public bool DiagnosticsActive { get; private set; }

    // Why the diagnosis is on or off, as a fixed code (server.txt): an inactive capture in CI then says its cause, never a name or a message.
    private string _diagnosticsState = "not-started";

    private async Task StartDiagnosticsAsync()
    {
        try
        {
            var (_, server, _) = await SqlDiagnostics.ReadAsync(MasterConnectionString, """
                SELECT CONVERT(nvarchar(128), SERVERPROPERTY('MachineName')), CONVERT(int, SERVERPROPERTY('EngineEdition')),
                    (SELECT CONVERT(int, value_in_use) FROM sys.configurations WHERE name = N'show advanced options'),
                    (SELECT CONVERT(int, value_in_use) FROM sys.configurations WHERE name = N'blocked process threshold (s)');
                """, CancellationToken.None);
            // Docker names the container by the first 12 characters of its id; Azure SQL (5, 8) is never a test instance.
            if (server[0][0] is not string machine || machine.Length == 0 || !_container.Id.StartsWith(machine, StringComparison.OrdinalIgnoreCase)
                || server[0][1] is 5 or 8)
            {
                await Console.Error.WriteLineAsync("The diagnosis of SQL Server is off: the server is not the container of the tests.");
                _diagnosticsState = server[0][1] is 5 or 8 ? "off-azure" : server[0][0] is string { Length: > 0 } ? "off-machine-name" : "off-no-machine-name";
                return;
            }

            _configurationBefore = ((int)server[0][2]!, (int)server[0][3]!);
            const string actions = "ACTION (sqlserver.session_id, sqlserver.database_id)";
            await ExecuteAsync($"""
                EXEC sys.sp_configure 'show advanced options', 1; RECONFIGURE;
                EXEC sys.sp_configure 'blocked process threshold', 10; RECONFIGURE;
                IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'{DiagnosticsSession}') DROP EVENT SESSION {DiagnosticsSession} ON SERVER;
                CREATE EVENT SESSION {DiagnosticsSession} ON SERVER
                    ADD EVENT sqlserver.blocked_process_report ({actions} WHERE ([database_id] > 4)),
                    ADD EVENT sqlserver.xml_deadlock_report ({actions}),
                    ADD EVENT sqlserver.attention ({actions} WHERE ([sqlserver].[database_id] > 4)),
                    ADD EVENT sqlserver.error_reported (ACTION (sqlserver.session_id, sqlserver.database_id, sqlserver.tsql_stack)
                        WHERE ([sqlserver].[database_id] > 4 AND (([error_number] >= 15000 AND [error_number] <= 15999) OR [severity] >= 17)))
                    ADD TARGET package0.event_file (SET filename = N'{DiagnosticsFile}.xel', max_file_size = 20, max_rollover_files = 4)
                    WITH (MAX_DISPATCH_LATENCY = 5 SECONDS, EVENT_RETENTION_MODE = ALLOW_SINGLE_EVENT_LOSS, STARTUP_STATE = OFF);
                ALTER EVENT SESSION {DiagnosticsSession} ON SERVER STATE = START;
                """);
            AppDomain.CurrentDomain.FirstChanceException += RecordSqlError;
            DiagnosticsActive = true;
            _diagnosticsState = "active";
        }
#pragma warning disable CA1031 // A diagnosis that fails must not fail the suite.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            await Console.Error.WriteLineAsync($"The diagnosis of SQL Server could not start: {SqlDiagnostics.Failure(exception)}");
            _diagnosticsState = "off-start-failed";
        }
    }

    /// <summary>
    /// The end of the diagnosis: saves its projection and then, always (even when saving failed), removes <paramref name="session"/> and restores the
    /// configuration that <paramref name="configuration"/> keeps. Never throws. DisposeAsync calls it with the session of the fixture; a test of the
    /// diagnosis, with a session of its own and no configuration, to prove that a failed save keeps the teardown.
    /// </summary>
    internal async Task FinishDiagnosticsAsync(string? folder, string? session, (int Advanced, int Threshold)? configuration)
    {
        try
        {
            await SaveDiagnosticsAsync(folder);
        }
        finally
        {
            await RemoveDiagnosticsAsync(session, configuration);
        }
    }

    private void StopRecordingSqlErrors()
    {
        AppDomain.CurrentDomain.FirstChanceException -= RecordSqlError;
        DiagnosticsActive = false;
    }

    private async Task RemoveDiagnosticsAsync(string? session, (int Advanced, int Threshold)? configuration)
    {
        if (session is null)
        {
            return;
        }

        try
        {
            await ExecuteAsync($"IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'{session}') DROP EVENT SESSION {session} ON SERVER;"
                + (configuration is var (advanced, threshold)
                    ? $"EXEC sys.sp_configure 'blocked process threshold', {threshold}; RECONFIGURE; EXEC sys.sp_configure 'show advanced options', {advanced}; RECONFIGURE;"
                    : string.Empty));
        }
#pragma warning disable CA1031 // A diagnosis that fails must not fail the suite.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            await Console.Error.WriteLineAsync($"The diagnosis of SQL Server could not be removed: {SqlDiagnostics.Failure(exception)}");
        }
    }

    /// <summary>
    /// The allowlist projection of the diagnosis, by file: the events of the session, the security and exception ring buffers, the top 30 waits, the SQL
    /// errors raised to our code and the version of the server. Never throws: a part that fails says so, with the numbers of its errors.
    /// </summary>
    /// <param name="since">If set, only the events at or after this instant (by the clock of the server): a test reads its own events without the
    /// limits of the read (rows, bytes, time) being spent on what the rest of the suite left (hallazgo 5116305030 de la revisión de #607).</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    public async Task<IReadOnlyDictionary<string, string>> CollectDiagnosticsAsync(DateTime? since = null, CancellationToken cancellationToken = default)
    {
        var files = new Dictionary<string, string>
        {
            ["server.txt"] = $"image\t{SqlDiagnostics.Cell(Image.Replace(':', '_').Replace('/', '_').Replace('.', '_').Replace('-', '_'))}{Environment.NewLine}"
                + $"diagnostics\t{SqlDiagnostics.Cell(_diagnosticsState.Replace('-', '_'))}{Environment.NewLine}"
                + await SqlDiagnostics.QueryAsync(MasterConnectionString, """
                    SELECT SERVERPROPERTY('ProductVersion') AS product_version, SERVERPROPERTY('ProductLevel') AS product_level,
                        SERVERPROPERTY('ProductUpdateLevel') AS product_update_level, SERVERPROPERTY('EngineEdition') AS engine_edition;
                    """, cancellationToken),
            ["wait-stats.txt"] = await SqlDiagnostics.QueryAsync(MasterConnectionString, """
                SELECT TOP (30) wait_type, waiting_tasks_count, wait_time_ms, max_wait_time_ms, signal_wait_time_ms
                FROM sys.dm_os_wait_stats ORDER BY wait_time_ms DESC;
                """, cancellationToken),
            ["sql-errors.txt"] = SqlDiagnostics.Table(["id", "frame", "frame_line", "number", "state", "class", "line"], SqlErrors),
        };
        // "capture" tells an empty table of a session that ran (no event) from a session that never ran (no capture).
        files["xevents.txt"] = $"capture\t{(DiagnosticsActive ? "active" : "inactive")}{Environment.NewLine}" + await SqlDiagnostics.QueryAsync(
            MasterConnectionString,
            // The newest first: if a limit of the read stops it, what is left out is the oldest, never the events of the end of the run.
            $"SELECT timestamp_utc, object_name, CAST(event_data AS nvarchar(max)) FROM sys.fn_xe_file_target_read_file(N'{DiagnosticsFile}*.xel', NULL, NULL, NULL)"
                + (since is { } from
                    ? $" WHERE timestamp_utc >= CONVERT(datetime2, '{from.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture)}', 126)"
                    : string.Empty)
                + " ORDER BY timestamp_utc DESC;",
            cancellationToken,
            static row => SqlDiagnostics.Event((DateTime)row[0]!, (string)row[1]!, (string)row[2]!),
            SqlDiagnostics.EventColumns);
        files["ring-buffers.txt"] = await SqlDiagnostics.QueryAsync(
            MasterConnectionString,
            "SELECT ring_buffer_type, timestamp, record FROM sys.dm_os_ring_buffers WHERE ring_buffer_type IN (N'RING_BUFFER_SECURITY_ERROR', N'RING_BUFFER_EXCEPTION');",
            cancellationToken,
            static row => SqlDiagnostics.RingBuffer((string)row[0]!, (long)row[1]!, (string)row[2]!),
            SqlDiagnostics.RingBufferColumns);
        return files;
    }

    /// <summary>Writes the projection to the folder that CI uploads when the job fails (JORNADA_SQL_LOG_DIR), if it is set. Never throws.</summary>
    private async Task SaveDiagnosticsAsync(string? folder)
    {
        if (folder is not { Length: > 0 })
        {
            return;
        }

        try
        {
            var files = await CollectDiagnosticsAsync();
            SqlDiagnostics.Inject("save");
            Directory.CreateDirectory(folder);
            foreach (var (file, text) in files)
            {
                await File.WriteAllTextAsync(Path.Combine(folder, file), text);
            }
        }
#pragma warning disable CA1031 // A diagnostic copy that fails must not fail the suite or hide its result.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            await Console.Error.WriteLineAsync($"The diagnosis of SQL Server could not be saved: {exception.GetType().Name}.");
        }
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(MasterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Records a <see cref="SqlException"/> each time it reaches a frame of our code (the awaits rethrow it, so the chain of callers shows the phase, for
    /// TST-066 the call of RetentionProceduresReader that ran the batch): those of class 17 or more, of number 15000-15999, or thrown under
    /// RetentionProceduresReader. At most 500.
    /// </summary>
    private static void RecordSqlError(object? sender, FirstChanceExceptionEventArgs args)
    {
        if (args.Exception is not SqlException exception || SqlErrors.Count >= 500)
        {
            return;
        }

        try
        {
            SqlDiagnostics.Inject("first-chance");
            Record(exception);
        }
#pragma warning disable CA1031 // A handler of first-chance exceptions that throws would break the code under test.
        catch (Exception)
#pragma warning restore CA1031
        {
            // The diagnosis loses one record; the test goes on as it was.
        }
    }

    private static void Record(SqlException exception)
    {

        var ours = new StackTrace(1, false).GetFrames().FirstOrDefault(static frame => frame.GetMethod()?.DeclaringType?.FullName?.StartsWith("Jornada.", StringComparison.Ordinal) == true
            && frame.GetMethod()?.DeclaringType?.FullName?.StartsWith("Jornada.IntegrationTests.Support.SqlServerFixture", StringComparison.Ordinal) != true);
        var errors = exception.Errors.Cast<SqlError>().ToList();
        if (ours is null || !(errors.Any(static error => error.Class >= 17 || error.Number is >= 15000 and <= 15999)
            || ours.GetMethod()?.DeclaringType?.FullName?.Contains("RetentionProceduresReader", StringComparison.Ordinal) == true))
        {
            return;
        }

        var frame = SqlDiagnostics.Frame(ours.GetMethod());
        var seen = SqlErrorFrames.GetValue(exception, static _ => []);
        string id;
        lock (seen)
        {
            if (seen.Count == 0)
            {
                seen.Add($"#{Interlocked.Increment(ref _sqlErrorIds)}");
            }

            if (!seen.Add(frame))
            {
                return;
            }

            id = seen.First(static key => key.StartsWith('#'))[1..];
        }

        var line = new StackTrace(1, true).GetFrames().FirstOrDefault(candidate => candidate.GetMethod() == ours.GetMethod())?.GetFileLineNumber();
        foreach (var error in errors)
        {
            SqlErrors.Enqueue([id, frame, line, error.Number, error.State, error.Class, error.LineNumber]);
        }
    }
}
