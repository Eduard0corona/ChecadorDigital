using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The permissions of the <c>outbox</c> schema (05 §4.4, §9.1; <c>db/security/030_outbox.sql</c>): the application inserts and reads messages, the worker
/// updates only their state and records deliveries in the inbox (it neither changes nor deletes them), and nobody deletes.
/// </summary>
public sealed class OutboxPermissionsTests(SqlServerFixture sql)
{
    private const string InsertMessage = """
        INSERT INTO outbox.OutboxMessage (MessageId, TenantId, Type, PayloadJson, OccurredAtUtc, AvailableAtUtc, Attempts)
        VALUES (NEWID(), NEWID(), 'SampleHappenedV1', N'{}', SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
        """;

    [Fact]
    public async Task SEC_004_the_application_writes_messages_the_worker_updates_their_state_and_records_deliveries_and_nobody_deletes()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withOutbox: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_worker", "jornada_worker_role");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, InsertMessage)).ShouldBe(1, "IOutbox writes in the transaction of a command of the API");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE outbox.OutboxMessage SET Attempts = 1;"))).Number
                .ShouldBe(229, "the API does not touch the state of a message");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, "INSERT INTO outbox.InboxMessage (MessageId, Handler, ProcessedAtUtc) VALUES (NEWID(), 'x', SYSUTCDATETIME());"))).Number.ShouldBe(229);
        }

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_worker"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE outbox.OutboxMessage SET Attempts = Attempts + 1, LastError = N'x', AvailableAtUtc = SYSUTCDATETIME(), ProcessedAtUtc = SYSUTCDATETIME();"))
                .ShouldBe(1, "the dispatcher records the outcome");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE outbox.OutboxMessage SET Type = 'Other';"))).Number
                .ShouldBe(230, "only the state columns, never the content of a message");
            (await AppendOnlyTests.ExecuteAsync(
                connection, "INSERT INTO outbox.InboxMessage (MessageId, Handler, ProcessedAtUtc) VALUES (NEWID(), 'x', SYSUTCDATETIME());")).ShouldBe(1);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM outbox.OutboxMessage;"))).Number
                .ShouldBe(229, "the cleanup of old messages arrives with its own job");

            // A delivery recorded in the inbox is what makes a second delivery skip the consumer: deleting or changing it would repeat the effect.
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM outbox.InboxMessage;"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE outbox.InboxMessage SET Handler = N'y';"))).Number.ShouldBe(229);
        }
    }
}
