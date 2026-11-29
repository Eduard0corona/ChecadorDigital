using System.Data;
using System.Data.Common;

namespace Jornada.Infrastructure.Outbox;

/// <summary>
/// The hand-written SQL of <c>outbox.InboxMessage</c> (05 §9.1): the record that one handler has processed one message, written in the transaction of the
/// handler, so a second delivery of the same message finds it and skips the handler.
/// </summary>
/// <remarks>Named <c>*Reader</c> on purpose: rule 5 of 05 §3.4 confines hand-written SQL to the reviewed <c>*Reader</c> classes. Constant SQL, parameters only.</remarks>
internal static class InboxReader
{
    // The insert happens only when the row does not exist; the key (MessageId, Handler) still rejects a concurrent duplicate.
    private const string RecordSql = """
        INSERT INTO outbox.InboxMessage (MessageId, Handler, ProcessedAtUtc)
        SELECT @MessageId, @Handler, @ProcessedAtUtc
        WHERE NOT EXISTS (SELECT 1 FROM outbox.InboxMessage WITH (UPDLOCK, HOLDLOCK) WHERE MessageId = @MessageId AND Handler = @Handler);
        """;

    /// <summary>Records the delivery; <c>false</c> when the handler had already processed the message.</summary>
    public static async Task<bool> TryRecordAsync(
        DbConnection connection, DbTransaction transaction, Guid messageId, string handler, DateTime processedAtUtc, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = RecordSql;
        var id = command.CreateParameter();
        id.ParameterName = "@MessageId";
        id.DbType = DbType.Guid;
        id.Value = messageId;
        command.Parameters.Add(id);
        var name = command.CreateParameter();
        name.ParameterName = "@Handler";
        name.DbType = DbType.AnsiString;
        name.Value = handler;
        command.Parameters.Add(name);
        var at = command.CreateParameter();
        at.ParameterName = "@ProcessedAtUtc";
        at.DbType = DbType.DateTime2;
        at.Value = processedAtUtc;
        command.Parameters.Add(at);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }
}
