using System.Data;
using System.Globalization;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// Direct calls of the signed procedures of suppression of <c>time</c> and of the network of the audit log (ADR-IMP-015; BLK-F1-033 parts 33g-1e, 33g-1e2 and 33g-1f-1) on a connection of a real login
/// of <c>jornada_retention_role</c>, with no handler, no pipeline and no <c>IsHeld()</c> before: what a principal that runs the procedures and takes the lock
/// of the legal holds could do by itself (resolution of the owner of 2026-12-24, open question 111). The transaction is opened and ended in T-SQL, so a
/// procedure that throws with <c>XACT_ABORT</c> leaves nothing open; each call reports the number and the text of the error of SQL, or its rows and the
/// mode of the purge of the session after it.
/// </summary>
internal sealed class SuppressionSession : IAsyncDisposable
{
    private readonly SqlConnection _connection;
    private readonly TenantId _tenant;

    private SuppressionSession(SqlConnection connection, TenantId tenant)
    {
        _connection = connection;
        _tenant = tenant;
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A connection of <paramref name="connectionString"/> (no pool) with the read-only context of <paramref name="tenant"/>.</summary>
    public static async Task<SuppressionSession> OpenAsync(string connectionString, TenantId tenant)
    {
        var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Token);
        await using var set = connection.CreateCommand();
        set.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
        set.Parameters.AddWithValue("@tenant", tenant.Value);
        await set.ExecuteNonQueryAsync(Token);
        return new SuppressionSession(connection, tenant);
    }

    /// <summary>Opens the transaction of the operation (in <c>SNAPSHOT</c> when <paramref name="snapshot"/>) and takes the lock of the legal holds of the tenant.</summary>
    public Task BeginAsync(bool snapshot = false) => ExecuteAsync($"""
        {(snapshot ? "SET TRANSACTION ISOLATION LEVEL SNAPSHOT;" : "SET TRANSACTION ISOLATION LEVEL READ COMMITTED;")}
        BEGIN TRANSACTION;
        DECLARE @granted int;
        EXEC @granted = sp_getapplock @Resource = N'compl.LegalHold/{_tenant.Value:N}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
        IF @granted < 0 THROW 50001, N'lock', 1;
        """);

    /// <summary>Commits what is still open.</summary>
    public Task CommitAsync() => ExecuteAsync("IF @@TRANCOUNT > 0 COMMIT TRANSACTION;");

    /// <summary>Rolls back what is still open.</summary>
    public Task RollbackAsync() => ExecuteAsync("IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;");

    /// <summary>
    /// One call of <paramref name="procedure"/> for the ARCO request <paramref name="request"/>: the listing without <paramref name="ids"/>, the erasing call
    /// with them (the punches, <c>@PunchIds</c>), in the transaction already open.
    /// </summary>
    public Task<SuppressionAnswer> CallAsync(string procedure, Guid request, IReadOnlyCollection<Guid>? ids = null) => CallAsync(
        procedure, request, ids is null ? null : ("@PunchIds", "[" + string.Join(',', ids.Select(static id => $"\"{id}\"")) + "]"));

    /// <summary>
    /// The erasing call of <c>retention.usp_SuppressAuditEntryNetworks</c> (part 33g-1f-1) for the entries <paramref name="entries"/> of the audit log
    /// (<c>@AuditEntryIds</c>, a JSON array of integers), in the transaction already open.
    /// </summary>
    public Task<SuppressionAnswer> CallAsync(string procedure, Guid request, IReadOnlyCollection<long> entries) => CallAsync(
        procedure, request, ("@AuditEntryIds", "[" + string.Join(',', entries.Select(static id => id.ToString(CultureInfo.InvariantCulture))) + "]"));

    /// <summary>One call in a transaction of its own, with the lock, committed when <paramref name="commit"/> and rolled back otherwise.</summary>
    public async Task<SuppressionAnswer> OnceAsync(string procedure, Guid request, IReadOnlyCollection<Guid>? ids = null, bool commit = true)
    {
        await BeginAsync();
        var answer = await CallAsync(procedure, request, ids);
        await (commit ? CommitAsync() : RollbackAsync());
        return answer;
    }

    /// <summary>One erasing call of the entries in a transaction of its own, with the lock, committed when <paramref name="commit"/>.</summary>
    public async Task<SuppressionAnswer> OnceAsync(string procedure, Guid request, IReadOnlyCollection<long> entries, bool commit = true)
    {
        await BeginAsync();
        var answer = await CallAsync(procedure, request, entries);
        await (commit ? CommitAsync() : RollbackAsync());
        return answer;
    }

    private async Task<SuppressionAnswer> CallAsync(string procedure, Guid request, (string Parameter, string Json)? ids)
    {
        try
        {
            var rows = new List<string>();
            await using (var command = new SqlCommand(procedure, _connection) { CommandType = CommandType.StoredProcedure })
            {
                command.Parameters.AddWithValue("@TenantId", _tenant.Value);
                command.Parameters.AddWithValue("@ArcoRequestId", request);
                if (ids is { } chosen)
                {
                    command.Parameters.Add(chosen.Parameter, SqlDbType.NVarChar, -1).Value = chosen.Json;
                }

                await using var reader = await command.ExecuteReaderAsync(Token);
                while (await reader.ReadAsync(Token))
                {
                    rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
                }
            }

            await using var mode = new SqlCommand("SELECT CONVERT(nvarchar(32), SESSION_CONTEXT(N'Jornada.PurgeMode'));", _connection);
            return new SuppressionAnswer(null, null, rows, await mode.ExecuteScalarAsync(Token) as string);
        }
        catch (SqlException exception)
        {
            return new SuppressionAnswer(exception.Number, exception.Message, [], null);
        }
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private async Task ExecuteAsync(string statement)
    {
        await using var command = new SqlCommand(statement, _connection);
        await command.ExecuteNonQueryAsync(Token);
    }
}

/// <summary>What a call of a procedure of suppression answered.</summary>
/// <param name="Error">The number of the error of SQL, or null.</param>
/// <param name="Message">Its text, or null.</param>
/// <param name="Rows">The rows it returned, columns joined by '|' (the count of an erasing call, or the candidates of a listing).</param>
/// <param name="PurgeMode">The mode of the purge of the session after it, or null.</param>
internal sealed record SuppressionAnswer(int? Error, string? Message, IReadOnlyList<string> Rows, string? PurgeMode)
{
    /// <summary>
    /// Whether the procedure refused the erasing call because a legal hold covers the worker of an id (52002, D28): the text only that THROW has,
    /// not the 52002 of a call without the lock or of an id that is no candidate, which also name the legal holds.
    /// </summary>
    public bool Held => Error == 52002 && Message is { } text && text.Contains("retenido por un legal hold (D28)", StringComparison.Ordinal);

    /// <summary>How many rows an erasing call erased.</summary>
    public int? Deleted => Error is null && Rows.Count == 1 && int.TryParse(Rows[0], CultureInfo.InvariantCulture, out var deleted) ? deleted : null;
}
