using System.Data;
using System.Data.Common;

namespace Jornada.Infrastructure.Outbox;

/// <summary>A message queued by a command, waiting for the commit of that command.</summary>
internal sealed record PendingOutboxMessage(Guid MessageId, Guid TenantId, string Type, string PayloadJson, DateTime OccurredAtUtc);

/// <summary>A message claimed by the dispatcher.</summary>
internal sealed record ClaimedOutboxMessage(long Id, Guid MessageId, Guid TenantId, string Type, string PayloadJson, DateTime OccurredAtUtc, short Attempts);

/// <summary>
/// The hand-written SQL of <c>outbox.OutboxMessage</c> (05 §9.1): the insert of a command, and the claim and the outcome of the dispatcher.
/// </summary>
/// <remarks>
/// Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. Constant SQL, parameters only. Every
/// instant comes from the clock of the app (<see cref="TimeProvider"/>, 06 §1), never from <c>SYSUTCDATETIME()</c>: the message is written with that
/// clock, so the claim and the retry delay compare instants of the same clock.
/// </remarks>
internal static class OutboxReader
{
    private const string InsertSql = """
        INSERT INTO outbox.OutboxMessage (MessageId, TenantId, Type, PayloadJson, OccurredAtUtc, AvailableAtUtc, Attempts)
        VALUES (@MessageId, @TenantId, @Type, @PayloadJson, @OccurredAtUtc, @OccurredAtUtc, 0);
        """;

    // 05 §9.1: the locks are held by the transaction of the dispatcher until it records the outcome, and READPAST lets another instance take the next rows.
    private const string ClaimSql = """
        SELECT TOP (@BatchSize) Id, MessageId, TenantId, Type, PayloadJson, OccurredAtUtc, Attempts
        FROM outbox.OutboxMessage WITH (UPDLOCK, READPAST, ROWLOCK)
        WHERE ProcessedAtUtc IS NULL AND AvailableAtUtc <= @NowUtc AND Attempts < @MaxAttempts
        ORDER BY Id;
        """;

    private const string ProcessedSql = """
        UPDATE outbox.OutboxMessage SET ProcessedAtUtc = @NowUtc, LastError = NULL WHERE Id = @Id;
        """;

    private const string FailedSql = """
        UPDATE outbox.OutboxMessage
        SET Attempts = Attempts + 1, LastError = @LastError, AvailableAtUtc = @AvailableAtUtc
        WHERE Id = @Id;
        """;

    /// <summary>Writes the queued messages in the transaction of the command.</summary>
    public static async Task InsertAsync(DbConnection connection, DbTransaction transaction, IReadOnlyList<PendingOutboxMessage> messages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(messages);
        foreach (var message in messages)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = InsertSql;
            Add(command, "@MessageId", DbType.Guid, message.MessageId);
            Add(command, "@TenantId", DbType.Guid, message.TenantId);
            Add(command, "@Type", DbType.AnsiString, message.Type);
            Add(command, "@PayloadJson", DbType.String, message.PayloadJson);
            Add(command, "@OccurredAtUtc", DbType.DateTime2, message.OccurredAtUtc);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Claims the next batch of pending messages for the transaction of the dispatcher.</summary>
    public static async Task<IReadOnlyList<ClaimedOutboxMessage>> ClaimAsync(
        DbConnection connection, DbTransaction transaction, int batchSize, int maxAttempts, DateTime nowUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = ClaimSql;
        Add(command, "@BatchSize", DbType.Int32, batchSize);
        Add(command, "@NowUtc", DbType.DateTime2, nowUtc);
        Add(command, "@MaxAttempts", DbType.Int16, (short)maxAttempts);
        var messages = new List<ClaimedOutboxMessage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            messages.Add(new ClaimedOutboxMessage(
                reader.GetInt64(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetString(4), reader.GetDateTime(5), reader.GetInt16(6)));
        }

        return messages;
    }

    /// <summary>Marks a message as processed.</summary>
    public static Task MarkProcessedAsync(DbConnection connection, DbTransaction transaction, long id, DateTime nowUtc, CancellationToken cancellationToken) =>
        ExecuteAsync(connection, transaction, ProcessedSql, cancellationToken, ("@Id", DbType.Int64, id), ("@NowUtc", DbType.DateTime2, nowUtc));

    /// <summary>Counts a failed attempt and makes the message available again at <paramref name="availableAtUtc"/>.</summary>
    public static Task MarkFailedAsync(
        DbConnection connection, DbTransaction transaction, long id, string lastError, DateTime availableAtUtc, CancellationToken cancellationToken) =>
        ExecuteAsync(
            connection,
            transaction,
            FailedSql,
            cancellationToken,
            ("@Id", DbType.Int64, id),
            ("@LastError", DbType.String, lastError.Length <= 1000 ? lastError : lastError[..1000]),
            ("@AvailableAtUtc", DbType.DateTime2, availableAtUtc));

    private static async Task ExecuteAsync(
        DbConnection connection, DbTransaction transaction, string sql, CancellationToken cancellationToken, params (string Name, DbType Type, object Value)[] parameters)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, type, value) in parameters)
        {
            Add(command, name, type, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void Add(DbCommand command, string name, DbType type, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.DbType = type;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
