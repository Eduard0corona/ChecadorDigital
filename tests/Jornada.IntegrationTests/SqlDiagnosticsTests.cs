using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The diagnosis of SEC-006 and TST-066 (#606), in isolated synthetic databases: the controlled reproduction of the range wait that the hypothesis of the
/// timeout of SEC-006 predicts (it does not replace SEC-006 nor TST-047, and says nothing of what a runner did before), and the negative test of the
/// redaction of <see cref="SqlDiagnostics"/>. Every wait is bounded by <c>SET LOCK_TIMEOUT</c> and the token of the test, and every transaction is rolled
/// back and the database dropped at the end.
/// </summary>
public sealed class SqlDiagnosticsTests(SqlServerFixture sql)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>The lookup of IntegrityLedger (integ.ChainHead), on a synthetic table with the same clustered key.</summary>
    private const string Lookup = "SELECT TenantId, EmployeeId, LastSeq FROM dbo.Head WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId = @tenant AND EmployeeId = @employee;";

    [Fact]
    [Trait("Diagnostico", "BLK-F0-004")]
    public async Task The_lookup_of_two_first_heads_in_an_empty_table_waits_on_the_same_key_range_and_of_two_existing_heads_does_not()
    {
        var connectionString = await sql.CreateDatabaseAsync();
        try
        {
            await using (var setup = await OpenAsync(connectionString))
            {
                await ExecuteAsync(setup, "CREATE TABLE dbo.Head (TenantId uniqueidentifier NOT NULL, EmployeeId uniqueidentifier NOT NULL, LastSeq bigint NOT NULL, CONSTRAINT PK_Head PRIMARY KEY CLUSTERED (TenantId, EmployeeId));");
            }

            var tenant = Guid.CreateVersion7();
            var (first, second) = (Guid.CreateVersion7(), Guid.CreateVersion7());

            // Two first heads: the first transaction stays open (the barrier) while the second looks up another worker.
            var (held, waited, waitType) = await LockAsync(connectionString, tenant, first, second);
            held.ShouldContain("KEY RangeS_U GRANT");
            waited.ShouldContain("KEY RangeS_U WAIT");
            waitType.ShouldBe("LCK_M_RS_U");

            // Two existing heads: no range lock and no wait.
            await using (var setup = await OpenAsync(connectionString))
            {
                await ExecuteAsync(setup, $"INSERT dbo.Head VALUES ('{tenant}', '{first}', 0), ('{tenant}', '{second}', 0);");
            }

            (held, waited, waitType) = await LockAsync(connectionString, tenant, first, second);
            held.ShouldNotContain(static lockRow => lockRow.Contains("Range", StringComparison.Ordinal));
            waited.ShouldNotContain(static lockRow => lockRow.Contains("WAIT", StringComparison.Ordinal));
            waitType.ShouldBeNull();
        }
        finally
        {
            await sql.DropDatabaseAsync(connectionString);
        }
    }

    /// <summary>
    /// Holds the lookup of <paramref name="first"/> in an open transaction, starts the lookup of <paramref name="second"/> (LOCK_TIMEOUT 5 s) and, before
    /// releasing the first, reads the key locks of both sessions and the wait of the second. Both transactions are rolled back.
    /// </summary>
    private static async Task<(List<string> Held, List<string> Waited, string? WaitType)> LockAsync(string connectionString, Guid tenant, Guid first, Guid second)
    {
        await using var holder = await OpenAsync(connectionString);
        await using var holding = (SqlTransaction)await holder.BeginTransactionAsync(Cancellation);
        await LookupAsync(holder, holding, tenant, first);
        await using var waiter = await OpenAsync(connectionString);
        await ExecuteAsync(waiter, "SET LOCK_TIMEOUT 5000;");
        var (holderId, waiterId) = (await SessionAsync(holder, holding), await SessionAsync(waiter, null));
        await using var waiting = (SqlTransaction)await waiter.BeginTransactionAsync(Cancellation);
        var lookup = LookupAsync(waiter, waiting, tenant, second);

        string? waitType = null;
        await using var observer = await OpenAsync(connectionString);
        for (var attempt = 0; attempt < 20 && waitType is null && !lookup.IsCompleted; attempt++)
        {
            waitType = (string?)await ScalarAsync(observer, $"SELECT TOP (1) wait_type FROM sys.dm_os_waiting_tasks WHERE session_id = {waiterId} AND wait_type LIKE N'LCK%';");
            if (waitType is null)
            {
                await Task.Delay(100, Cancellation);
            }
        }

        var locks = new List<(int Session, string Lock)>();
        await using (var command = observer.CreateCommand())
        {
            command.CommandText = $"""
                SELECT request_session_id, resource_type + ' ' + REPLACE(request_mode, '-', '_') + ' ' + request_status FROM sys.dm_tran_locks
                WHERE resource_database_id = DB_ID() AND resource_type = N'KEY' AND request_session_id IN ({holderId}, {waiterId});
                """;
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation))
            {
                locks.Add((Convert.ToInt32(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture), reader.GetString(1)));
            }
        }

        await holding.RollbackAsync(Cancellation);
        await lookup;
        await waiting.RollbackAsync(Cancellation);
        return ([.. locks.Where(row => row.Session == holderId).Select(static row => row.Lock)], [.. locks.Where(row => row.Session == waiterId).Select(static row => row.Lock)], waitType);
    }

    /// <summary>
    /// Writes the stage (one of a fixed list), the type and, for a <see cref="SqlException"/>, the numbers and classes of its errors; never a
    /// message. False. The safe summary of CI only shows a line of exactly this shape (tools/ci/diag-redaction-check.sh).
    /// </summary>
    private static bool Probe(string stage, Exception exception, string? counts = null)
    {
        var numbers = exception is SqlException sqlException
            ? string.Join(",", sqlException.Errors.Cast<SqlError>().Select(static error => $"{error.Number}:{error.Class}"))
            : string.Empty;
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"diagnosis-probe: stage={stage}; type={exception.GetType().FullName}; numbers={numbers}{(counts is null ? string.Empty : $"; counts={counts}")}");
        return false;
    }

    /// <summary>
    /// How many rows of the events pass each filter of the test, one by one (keys of a closed list, numbers only): which filter leaves the event of the
    /// test out is then seen in the safe summary of CI without any text of the events (job diagnostico-sql of fc4adf82: the error was never seen).
    /// </summary>
    private static string EventCounts(List<string[]> events, Func<string, bool> since, string database, string holderSpid, string waiterSpid)
    {
        var rows = events.Where(static cells => cells.Length > 14 && cells[1] != "event").ToList();
        var errors = rows.Where(static cells => cells[1] == "error_reported").ToList();
        var blocks = rows.Where(static cells => cells[1] == "blocked_process_report").ToList();
        return string.Join(",",
            $"ev:{rows.Count}",
            $"err:{errors.Count}",
            $"err50000:{errors.Count(static cells => cells[2] == "50000" && cells[3] == "17")}",
            $"errdb:{errors.Count(cells => cells[7] == database)}",
            $"errspid:{errors.Count(cells => cells[14] == holderSpid)}",
            $"errsince:{errors.Count(cells => since(cells[0]))}",
            $"blk:{blocks.Count}",
            $"blkdb:{blocks.Count(cells => cells[7] == database)}",
            $"blkspids:{blocks.Count(cells => cells[10] == waiterSpid && cells[13] == holderSpid)}");
    }

    [Fact]
    [Trait("Diagnostico", "BLK-F0-004")]
    public async Task The_diagnosis_sees_an_error_and_a_block_of_dynamic_sql_and_exports_neither_their_text_nor_a_marker_in_it()
    {
        // The marker has the shape of an identifier, which the allowlist of a cell accepts: only projecting named fields (never a raw text) keeps it
        // out (hallazgo 5114894002 de la revisión de #607). The message of the error and the value written are the marker alone.
        var marker = "DIAGSECRET" + Guid.NewGuid().ToString("N");
        // The stage a failure happened in, said by a line of a closed alphabet that the safe summary of CI shows (diagnosis-probe: stage, type,
        // numbers): never a message. The run of 9c273745 failed in 3 s with no cause in its summary. Every step is inside the capture, the check of
        // the fixture and the creation of the database included (recomendación técnica del asistente autorizado por Eduardo, comentario 8279766873).
        var stage = "fixture-active";
        string? connectionString = null;
        Exception? dropFailure = null;
        string? counts = null;
        try
        {
            sql.DiagnosticsActive.ShouldBeTrue("the Extended Events session of the diagnosis runs on the ephemeral instance of the tests");
            stage = "create-database";
            connectionString = await sql.CreateDatabaseAsync();
            stage = "prepare";
            await using var holder = await OpenAsync(connectionString);
            await ExecuteAsync(holder, "CREATE TABLE dbo.Probe (Id int NOT NULL PRIMARY KEY, Note nvarchar(100) NOT NULL); INSERT dbo.Probe VALUES (1, N'x');");
            // DB_ID() does not come back as an int (InvalidCastException in the stage prepare, job diagnostico-sql of 0be1e155): a conversion that
            // does not depend on the integer type the server returns, for it and for @@SPID.
            var database = Number(await ScalarAsync(holder, "SELECT DB_ID();"));
            // database_id is reused after a DROP DATABASE, and the Extended Events session keeps what earlier tests produced: the events of this test
            // are the ones of its sessions (spids) in its database after it started, by the clock of the server (hallazgo 5114992955 de la revisión de #607).
            var since = (DateTime)(await ScalarAsync(holder, "SELECT SYSUTCDATETIME();"))!;
            var holderSpid = Number(await ScalarAsync(holder, "SELECT @@SPID;"));

            stage = "error";
            // An error of class 17 whose batch and message carry the marker.
            var error = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(holder, $"EXEC (N'/* {marker} */ RAISERROR (N''{marker}'', 17, 1);');"));
            // Shouldly would print the errors (and their messages) if it failed: only a boolean.
            error.Errors.Cast<SqlError>().Any(static item => item.Number == 50000 && item.Class == 17).ShouldBeTrue("the error of class 17 reached the client");

            stage = "block";
            // A block (more than the 10 s of the threshold) whose two batches carry the marker.
            await using var holding = (SqlTransaction)await holder.BeginTransactionAsync(Cancellation);
            await ExecuteAsync(holder, $"EXEC (N'UPDATE dbo.Probe SET Note = N''{marker}'' WHERE Id = 1; /* {marker} */');", holding);
            await using var waiter = await OpenAsync(connectionString);
            var waiterSpid = Number(await ScalarAsync(waiter, "SELECT @@SPID;"));
            await ExecuteAsync(waiter, "SET LOCK_TIMEOUT 150000;"); // longer than the waiting loop below (at most 100 s), so the block outlives it
            var blocked = ExecuteAsync(waiter, $"EXEC (N'SELECT Note FROM dbo.Probe WHERE Id = 1; /* {marker} */');");

            IReadOnlyDictionary<string, string> files = new Dictionary<string, string>();
            var (sawError, sawBlock) = (false, false);
            bool Since(string cell) => DateTime.TryParse(cell, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at) && at >= since.AddSeconds(-1);
            // Bounded by time, well inside the LOCK_TIMEOUT of the waiter: if the events never come, the assertions below say so (and still check
            // the redaction of what was exported) instead of the 1222 of the waiter (hallazgo 5114901134 de la revisión de #607).
            stage = "wait-events";
            var waiting = System.Diagnostics.Stopwatch.StartNew();
            while (waiting.Elapsed < TimeSpan.FromSeconds(100) && !(sawError && sawBlock))
            {
                await Task.Delay(TimeSpan.FromSeconds(2), Cancellation);
                files = await sql.CollectDiagnosticsAsync(since.AddSeconds(-1), Cancellation);
                var events = files["xevents.txt"].Split('\n').Select(static line => line.Split('\t')).ToList();
                counts = EventCounts(events, Since, database, holderSpid, waiterSpid);
                sawError = events.Any(cells => cells.Length > 14 && Since(cells[0]) && cells[1] == "error_reported" && cells[2] == "50000" && cells[3] == "17"
                    && cells[7] == database && cells[14] == holderSpid);
                sawBlock = events.Any(cells => cells.Length > 14 && Since(cells[0]) && cells[1] == "blocked_process_report" && cells[7] == database
                    && cells[10] == waiterSpid && cells[13] == holderSpid);
            }

            // The same read without the filter by time, once: tells a filter that leaves everything out from a session that captured nothing (job
            // diagnostico-sql of 97f55b22: the filtered read had no event at all).
            var unfiltered = (await sql.CollectDiagnosticsAsync(cancellationToken: Cancellation))["xevents.txt"].Split('\n')
                .Select(static line => line.Split('\t')).Where(static cells => cells.Length > 14 && cells[1] != "event").ToList();
            counts += $",all:{unfiltered.Count},allsince:{unfiltered.Count(cells => Since(cells[0]))},allerr:{unfiltered.Count(static cells => cells[1] == "error_reported")}";

            stage = "rollback";
            await holding.RollbackAsync(Cancellation);
            stage = "assert";

            // The evidence is exported, but neither the marker nor any text of the batches. Only counters and booleans reach the output of the test
            // (recommendation 8274240016 of #607): never the files, whose content would reach the log of Actions before the canary of CI.
            var leaks = files.Where(static file => file.Value.Contains("DIAGSECRET", StringComparison.OrdinalIgnoreCase)
                || file.Value.Contains("RAISERROR", StringComparison.OrdinalIgnoreCase)).Select(static file => file.Key).ToList();
            var captured = files["xevents.txt"].StartsWith("capture\tactive", StringComparison.Ordinal);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"capture active: {captured}; error seen: {sawError}; block seen: {sawBlock}; files: {files.Count}; lines: {files.Sum(static file => file.Value.Count(static c => c == '\n'))}; files with a leak: {leaks.Count}");
            leaks.ShouldBeEmpty("the marker or the text of a batch reached a file of the diagnosis");
            captured.ShouldBeTrue("the session of the diagnosis captured (an empty table would then mean no event, not no capture)");
            files["xevents.txt"].Contains("partial: truncated", StringComparison.Ordinal)
                .ShouldBeFalse("the read of the events of this test was not stopped by a limit (it would hide them, not a failed capture)");
            sawError.ShouldBeTrue("the diagnosis saw the error of class 17");
            sawBlock.ShouldBeTrue("the diagnosis saw the blocked process");
            files["sql-errors.txt"].Contains("\t50000\t", StringComparison.Ordinal).ShouldBeTrue("the first-chance record kept the error 50000");

            stage = "waiter";
            // Only now the waiter: the holder rolled back, so its SELECT ends (after the redaction and the events were checked).
            await blocked;
        }
        // Never caught: Probe only writes and returns false, so the exception of the test is the original one.
        catch (Exception exception) when (Probe(stage, exception, counts))
        {
            throw;
        }
        finally
        {
            // Only the database this test created; a failed drop is said by its own stage and never replaces the original exception of the test.
            if (connectionString is not null)
            {
                try
                {
                    await sql.DropDatabaseAsync(connectionString);
                }
#pragma warning disable CA1031 // The teardown of a diagnosis must not replace the result of the test.
                catch (Exception exception)
#pragma warning restore CA1031
                {
                    Probe("drop-database", exception);
                    dropFailure = exception;
                }
            }
        }

        // Reached only when the test itself passed: then a failed drop fails it, as before.
        if (dropFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(dropFailure);
        }
    }

    [Fact]
    [Trait("Diagnostico", "BLK-F0-004")]
    public async Task A_diagnosis_that_fails_on_purpose_keeps_the_result_of_the_test_and_the_teardown()
    {
        // The first-chance record only listens while the diagnosis runs: without it this test would not reach that point (hallazgo 5116313807).
        sql.DiagnosticsActive.ShouldBeTrue("the Extended Events session of the diagnosis runs on the ephemeral instance of the tests");
        var connectionString = await sql.CreateDatabaseAsync();
        var session = "JornadaDiagnosticsProbe_" + Guid.NewGuid().ToString("N");
        var folder = Path.Combine(Path.GetTempPath(), session);
        try
        {
            await using var connection = await OpenAsync(connectionString);
            await ExecuteAsync(connection, $"CREATE EVENT SESSION {session} ON SERVER ADD EVENT sqlserver.attention;");

            // Every point of the diagnosis fails, in the flow of this test only (an AsyncLocal): the queries, the first-chance record and the save.
            // The points reached are recorded, so the test proves each one failed and was swallowed (hallazgo 5116313807 de la revisión de #607).
            var reached = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            SqlDiagnostics.Fault.Value = point =>
            {
                reached.TryAdd(point, 0);
                return new InvalidOperationException($"injected at {point}");
            };

            // The result of the test is the original: the SqlException of the server, whatever the first-chance record did.
            var error = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(connection, "RAISERROR (N'probe', 17, 1);"));
            error.Number.ShouldBe(50000);

            // A failed query is said in its file, without throwing; a failed save keeps the teardown, which removes the session.
            var files = await sql.CollectDiagnosticsAsync(cancellationToken: Cancellation);
            files["wait-stats.txt"].ShouldStartWith("diagnostic query failed: InvalidOperationException");
            await sql.FinishDiagnosticsAsync(folder, session, configuration: null);
            SqlDiagnostics.Fault.Value = null;

            string.Join(",", reached.Keys.Order(StringComparer.Ordinal)).ShouldBe("first-chance,query,save", "every point of the diagnosis was reached and failed");
            Directory.Exists(folder).ShouldBeFalse("the save failed before writing");
            (await ScalarAsync(connection, $"SELECT COUNT(*) FROM sys.server_event_sessions WHERE name = N'{session}';")).ShouldBe(0);
        }
        finally
        {
            SqlDiagnostics.Fault.Value = null;
            await using (var connection = await OpenAsync(connectionString))
            {
                await ExecuteAsync(connection, $"IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'{session}') DROP EVENT SESSION {session} ON SERVER;");
            }

            await sql.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    [Trait("Diagnostico", "BLK-F0-004")]
    public void A_failure_that_never_went_through_the_ledger_has_no_frame_of_it()
    {
        // A failure that never went through IntegrityLedger (the begin or the commit of the unit of work) has no frame of it: phase other, not the lookup.
        Exception thrown;
        try
        {
            throw new InvalidOperationException("outside the ledger");
        }
        catch (InvalidOperationException exception)
        {
            thrown = exception;
        }

        LedgerTests.LedgerFrame(thrown).ShouldBe((null, null));
    }

    [Fact]
    [Trait("Diagnostico", "BLK-F0-004")]
    public void The_diagnosis_of_SEC_006_goes_through_the_allowlist_to_its_file_in_the_folder_given_and_stops_at_its_limit()
    {
        var folder = Path.Combine(Path.GetTempPath(), "JornadaDiagnostics_" + Guid.NewGuid().ToString("N"));
        var marker = "DIAG-SECRET-" + Guid.NewGuid().ToString("N");
        try
        {
            var file = new DiagnosticFile(folder, "sec006.txt", maxLines: 3);
            file.Row("failure", 3, marker, "lookup", 1222);
            file.Projected(SqlDiagnostics.Table(["session_id"], [[marker]]));
            file.Row("batch", 1);

            file.Path.ShouldBe(Path.Combine(folder, "sec006.txt"));
            var text = File.ReadAllText(file.Path!);
            text.Contains("DIAG-SECRET", StringComparison.Ordinal).ShouldBeFalse("the marker reached the file of SEC-006");
            text.ShouldBe(string.Join(Environment.NewLine, "failure\t3\t[omitted]\tlookup\t1222", "session_id", "[omitted]", "partial: truncated", string.Empty));
            new DiagnosticFile(null, "sec006.txt").Path.ShouldBeNull("without JORNADA_SQL_LOG_DIR nothing is written");
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    [Trait("Diagnostico", "BLK-F0-004")]
    public void The_projection_keeps_numbers_and_identifiers_of_events_ring_buffers_and_plans_and_drops_their_texts()
    {
        // A marker the allowlist of a cell would accept (an identifier), as the whole value of every raw field: it stays out only because the
        // projection never takes those fields (hallazgo 5114894002 de la revisión de #607). A text with a hyphen is left out by the cell itself.
        var marker = "DIAGSECRET" + Guid.NewGuid().ToString("N");
        var blockedXml = $"""
            <event name="blocked_process_report"><data name="duration"><value>12000000</value></data><data name="database_id"><value>7</value></data>
            <data name="blocked_process"><value><blocked-process-report><blocked-process><process spid="57" waittime="12000" lockMode="RangeS-U"
            waitresource="KEY: 7:1 ({marker})"><inputbuf>{marker}</inputbuf></process></blocked-process><blocking-process><process spid="56"><inputbuf>{marker}</inputbuf>
            </process></blocking-process></blocked-process-report></value></data></event>
            """;
        var errorXml = $"""
            <event name="error_reported"><data name="error_number"><value>15581</value></data><data name="severity"><value>16</value></data>
            <data name="message"><value>{marker}</value></data><action name="tsql_stack"><value>&lt;frame level='1' handle='0x02' line='2'/&gt;</value></action>
            <action name="database_id"><value>7</value></action></event>
            """;
        var record = $"<Record><Exception><Error>15581</Error><Severity>16</Severity><State>3</State></Exception><Stack><frame>{marker}</frame></Stack></Record>";
        var plan = $"""
            <ShowPlanXML xmlns="http://schemas.microsoft.com/sqlserver/2004/07/showplan"><StmtSimple StatementText="{marker}"><RelOp PhysicalOp="Clustered Index Seek"
            LogicalOp="Clustered Index Seek"><IndexScan><Object Table="[ChainHead]" Index="[PK_ChainHead]"/><ScalarOperator ScalarString="{marker}"/></IndexScan></RelOp>
            <ColumnReference Column="@p0" ParameterRuntimeValue="{marker}"/></StmtSimple></ShowPlanXML>
            """;
        var text = SqlDiagnostics.Table(SqlDiagnostics.EventColumns, [
                SqlDiagnostics.Event(DateTime.UnixEpoch, "blocked_process_report", blockedXml), SqlDiagnostics.Event(DateTime.UnixEpoch, "error_reported", errorXml),
                SqlDiagnostics.Event(DateTime.UnixEpoch, "attention", $"<event>{marker}")])
            + SqlDiagnostics.Table(SqlDiagnostics.RingBufferColumns, [SqlDiagnostics.RingBuffer("RING_BUFFER_EXCEPTION", 1, record)])
            + SqlDiagnostics.Table(["session_id", "physical_op", "logical_op", "table", "index"], SqlDiagnostics.PlanOperators(55, plan))
            + SqlDiagnostics.Cell("DIAG-SECRET-" + marker);

        text.Contains("DIAGSECRET", StringComparison.OrdinalIgnoreCase).ShouldBeFalse("the marker reached the projection");
        text.ShouldContain("blocked_process_report\t\t\t\t12000000\t\t7\t\t\t57\t12000\tRangeS_U\t56");
        text.ShouldContain("error_reported\t15581\t16\t");
        text.ShouldContain("lvl1line2");
        text.ShouldContain("RING_BUFFER_EXCEPTION\t1\t\t15581\t16\t3");
        text.ShouldContain("55\tClustered_Index_Seek\tClustered_Index_Seek\tChainHead\tPK_ChainHead");
        text.ShouldContain(SqlDiagnostics.Omitted);
    }

    private static async Task<SqlConnection> OpenAsync(string connectionString)
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        return connection;
    }

    private static async Task LookupAsync(SqlConnection connection, SqlTransaction transaction, Guid tenant, Guid employee)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = Lookup;
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@employee", employee);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        while (await reader.ReadAsync(Cancellation))
        {
        }
    }

    private static async Task<int> SessionAsync(SqlConnection connection, SqlTransaction? transaction)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CONVERT(int, @@SPID);";
        return (int)(await command.ExecuteScalarAsync(Cancellation))!;
    }

    /// <summary>An integer the server returned (smallint, int or bigint), as the invariant text the projection of the events uses.</summary>
    private static string Number(object? value) =>
        Convert.ToInt64(value ?? throw new InvalidOperationException("the server returned no value"), System.Globalization.CultureInfo.InvariantCulture)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<object?> ScalarAsync(SqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(Cancellation);
        return value is DBNull ? null : value;
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, SqlTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.CommandTimeout = 180;
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
