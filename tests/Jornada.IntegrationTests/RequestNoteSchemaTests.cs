using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table of the comments of the decisions (BLK-F1-019 part 19h-3; 06 §3.8 <c>req.RequestNote</c>, class <c>Suppressible</c> of 06 §5.1): row-level
/// security as in every business table (TST-049), and the application inserts and reads a comment but never rewrites nor deletes it; only the retention
/// role suppresses its text, which goes with its salt and the instant of the suppression, and the commitment stays.
/// </summary>
public sealed class RequestNoteSchemaTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_a_note_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var note = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, NoteOf(note, "@tenant"))).ShouldBe(1, "control: A writes its note");
        (await CountAsync(connection, "SELECT COUNT(*) FROM req.RequestNote;")).ShouldBe(1, "control: A sees it");

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, NoteOf(Guid.CreateVersion7(), Literal(TestDatabase.TenantB)))))
            .Number.ShouldBe(33504, "A does not write a note of B");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, $"UPDATE req.RequestNote SET TenantId = {Literal(TestDatabase.TenantB)} WHERE Id = '{note}';"))).Number
            .ShouldBe(33504, "A does not move its note to B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, "SELECT COUNT(*) FROM req.RequestNote;")).ShouldBe(0, "B does not see the note of A");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, NoteOf(Guid.CreateVersion7(), "@tenant")))).Number
                .ShouldBe(33504, "B does not write a note of A");
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE req.RequestNote SET Text = N'Otro texto' WHERE Id = '{note}';"))
                .ShouldBe(0, "B does not rewrite the note of A");
            (await AppendOnlyTests.ExecuteAsync(other, $"DELETE FROM req.RequestNote WHERE Id = '{note}';")).ShouldBe(0, "B does not delete it");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM req.RequestNote;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        (await CountAsync(connection, $"SELECT COUNT(*) FROM req.RequestNote WHERE Id = '{note}' AND Text = N'Comentario sembrado';"))
            .ShouldBe(1, "the note of A is still there, as it was written");
    }

    [Fact]
    public async Task SEC_005_the_application_inserts_and_reads_a_note_the_retention_role_has_no_direct_dml_on_it_and_a_suppression_keeps_its_commitment()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        var note = Guid.CreateVersion7();

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, NoteOf(note, "@tenant"))).ShouldBe(1, "the API keeps the comment of a decision");
            (await CountAsync(connection, $"SELECT COUNT(*) FROM req.RequestNote WHERE Id = '{note}';")).ShouldBe(1, "and reads it");

            // Literals, never the column itself: whatever the column, the API has no UPDATE on the table.
            foreach (var (column, value) in (IEnumerable<(string, string)>)[
                ("Text", "N'Otro texto'"), ("Salt", "NULL"), ("SuppressedAtUtc", "SYSUTCDATETIME()"), ("Commitment", "CRYPT_GEN_RANDOM(32)"),
                ("AuthorUserId", "NEWID()"), ("SubjectId", "NEWID()")])
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                    connection, $"UPDATE req.RequestNote SET {column} = {value} WHERE Id = '{note}';"))).Number
                    .ShouldBe(229, "the API never rewrites a comment: " + column);
            }

            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM req.RequestNote WHERE Id = '{note}';"))).Number
                .ShouldBe(229, "nor deletes it");
        }

        // The cancellation and the dissociation fail closed until their signed procedure of retention, so nothing used the transitional grant of the role and
        // it left this table in part 33g-1f-2a (PA-107): the role has no direct DML on the note.
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            foreach (var statement in new[]
            {
                "SELECT TOP (1) Text FROM req.RequestNote;", $"UPDATE req.RequestNote SET Text = NULL, Salt = NULL, SuppressedAtUtc = SYSUTCDATETIME() WHERE Id = '{note}';",
                "DELETE FROM req.RequestNote;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        // The shape of the suppression, as a signed procedure (with the permissions of its certificate) will write it.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, $"UPDATE req.RequestNote SET Text = NULL WHERE Id = '{note}';"))).Number
            .ShouldBe(547, "the text goes with its salt and the instant of its suppression (CK_RequestNote_Suppression)");
        (await AppendOnlyTests.ExecuteAsync(
            connection, $"UPDATE req.RequestNote SET Text = NULL, Salt = NULL, SuppressedAtUtc = SYSUTCDATETIME() WHERE Id = '{note}';"))
            .ShouldBe(1, "the suppression erases the text");

        (await CountAsync(connection, $"""
            SELECT COUNT(*) FROM req.RequestNote
            WHERE Id = '{note}' AND Text IS NULL AND Salt IS NULL AND SuppressedAtUtc IS NOT NULL AND DATALENGTH(Commitment) = 32;
            """)).ShouldBe(1, "the commitment stays: the decision keeps the proof that its comment existed");
    }

    /// <summary>An insert of the comment of a decision of the tenant named by <paramref name="tenant"/> (a literal or <c>@tenant</c>, tenant A).</summary>
    private static string NoteOf(Guid id, string tenant) => $"""
        INSERT INTO req.RequestNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
        VALUES ('{id}', {tenant}, NEWID(), 'DecisionComment', NEWID(), N'Comentario sembrado', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), NEWID(),
            SYSUTCDATETIME());
        """;

    private static string Literal(Jornada.SharedKernel.TenantId tenant) => $"'{tenant.Value}'";

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
