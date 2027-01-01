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

    [Fact]
    [Trait("Diagnostico", "BLK-F0-004")]
    public async Task The_diagnosis_sees_an_error_and_a_block_of_dynamic_sql_and_exports_neither_their_text_nor_a_marker_in_it()
    {
        sql.DiagnosticsActive.ShouldBeTrue("the Extended Events session of the diagnosis runs on the ephemeral instance of the tests");
        // The marker has the shape of an identifier, which the allowlist of a cell accepts: only projecting named fields (never a raw text) keeps it
        // out (hallazgo 5114894002 de la revisión de #607). The message of the error and the value written are the marker alone.
        var marker = "DIAGSECRET" + Guid.NewGuid().ToString("N");
        var connectionString = await sql.CreateDatabaseAsync();
        try
        {
            await using var holder = await OpenAsync(connectionString);
            await ExecuteAsync(holder, "CREATE TABLE dbo.Probe (Id int NOT NULL PRIMARY KEY, Note nvarchar(100) NOT NULL); INSERT dbo.Probe VALUES (1, N'x');");
            var database = (int)(await ScalarAsync(holder, "SELECT DB_ID();"))!;

            // An error of class 17 whose batch and message carry the marker.
            var error = await Should.ThrowAsync<SqlException>(() => ExecuteAsync(holder, $"EXEC (N'/* {marker} */ RAISERROR (N''{marker}'', 17, 1);');"));
            // Shouldly would print the errors (and their messages) if it failed: only a boolean.
            error.Errors.Cast<SqlError>().Any(static item => item.Number == 50000 && item.Class == 17).ShouldBeTrue("the error of class 17 reached the client");

            // A block (more than the 10 s of the threshold) whose two batches carry the marker.
            await using var holding = (SqlTransaction)await holder.BeginTransactionAsync(Cancellation);
            await ExecuteAsync(holder, $"EXEC (N'UPDATE dbo.Probe SET Note = N''{marker}'' WHERE Id = 1; /* {marker} */');", holding);
            await using var waiter = await OpenAsync(connectionString);
            await ExecuteAsync(waiter, "SET LOCK_TIMEOUT 150000;"); // longer than the waiting loop below (at most 100 s), so the block outlives it
            var blocked = ExecuteAsync(waiter, $"EXEC (N'SELECT Note FROM dbo.Probe WHERE Id = 1; /* {marker} */');");

            IReadOnlyDictionary<string, string> files = new Dictionary<string, string>();
            var (sawError, sawBlock) = (false, false);
            // Bounded by time, well inside the LOCK_TIMEOUT of the waiter: if the events never come, the assertions below say so (and still check
            // the redaction of what was exported) instead of the 1222 of the waiter (hallazgo 5114901134 de la revisión de #607).
            var waiting = System.Diagnostics.Stopwatch.StartNew();
            while (waiting.Elapsed < TimeSpan.FromSeconds(100) && !(sawError && sawBlock))
            {
                await Task.Delay(TimeSpan.FromSeconds(2), Cancellation);
                files = await sql.CollectDiagnosticsAsync(Cancellation);
                var events = files["xevents.txt"].Split('\n').Select(static line => line.Split('\t')).ToList();
                sawError = events.Any(cells => cells.Length > 7 && cells[1] == "error_reported" && cells[2] == "50000" && cells[3] == "17" && cells[7] == database.ToString(System.Globalization.CultureInfo.InvariantCulture));
                sawBlock = events.Any(cells => cells.Length > 7 && cells[1] == "blocked_process_report" && cells[7] == database.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            await holding.RollbackAsync(Cancellation);

            // The evidence is exported (and written to the output of the test), but neither the marker nor any text of the batches.
            foreach (var (file, text) in files)
            {
                TestContext.Current.TestOutputHelper?.WriteLine($"== {file}{Environment.NewLine}{text}");
                text.Contains("DIAGSECRET", StringComparison.OrdinalIgnoreCase).ShouldBeFalse($"the marker reached {file}");
                text.Contains("RAISERROR", StringComparison.OrdinalIgnoreCase).ShouldBeFalse($"the text of a batch reached {file}");
            }

            sawError.ShouldBeTrue("the diagnosis saw the error of class 17");
            sawBlock.ShouldBeTrue("the diagnosis saw the blocked process");
            files["sql-errors.txt"].ShouldContain("\t50000\t");

            // Only now the waiter: the holder rolled back, so its SELECT ends (after the redaction and the events were checked).
            await blocked;
        }
        finally
        {
            await sql.DropDatabaseAsync(connectionString);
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
