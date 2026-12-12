using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table of the changes of the status of a punch (BLK-F1-006 part 6i-1; 06 ENT-PunchStatusChange, RN-180): append-only for the application and the
/// owner (TST-046), and its check constraints keep RN-180 whoever writes it: only the transitions of the machine, each one by its kind of actor, with the
/// reference and the note it needs, about a punch and a note that exist.
/// </summary>
public sealed class PunchStatusChangeSchemaTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_a_change_of_status_is_append_only_for_the_application_and_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch) = await PunchAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, ChangeOf(employee, punch))).ShouldBe(1, $"control: {role} records a change");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchStatusChange SET ToStatus = 'Valid';")))
                    .Number.ShouldBe(229, $"{role}: UPDATE of a change is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchStatusChange;"))).Number
                    .ShouldBe(229, $"{role}: DELETE of a change is denied");
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchStatusChange SET ToStatus = 'Valid';"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchStatusChange;"))).Number.ShouldBe(51000);
        (await CountAsync(connection, "SELECT COUNT(*) FROM [time].PunchStatusChange WHERE ToStatus = 'UnderReview';"))
            .ShouldBe(3, "nothing changed: the one seeded and the two recorded");
    }

    [Fact]
    public async Task RN_180_the_table_takes_each_transition_of_the_machine_by_its_actor_and_refuses_any_other_change()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch) = await PunchAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var reference = $"'{Guid.CreateVersion7()}'";

        // The six transitions of RN-180, each one with what it needs: a person validates or reopens (with its note), the system revalidates (with its
        // approval) or escalates, and a correction invalidates (with its reference).
        var transitions = new (string From, string Reason, string To, (string Column, string Value)[] Others)[]
        {
            ("UnderReview", "ReviewValidated", "Valid", User(employee)),
            ("UnderReview", "AutoRevalidated", "Valid", [("ReferenceId", reference)]),
            ("UnderReview", "InvalidatedByCorrection", "Invalidated", [.. User(employee), ("ReferenceId", reference)]),
            ("Valid", "InvalidatedByCorrection", "Invalidated", [.. User(employee), ("ReferenceId", reference)]),
            ("Valid", "ReviewReopened", "UnderReview", [.. User(employee), ("NoteId", $"'{await NoteAsync(connection, employee, punch)}'")]),
            ("Valid", "AsyncSignalEscalation", "UnderReview", []),
        };
        foreach (var (from, reason, to, others) in transitions)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, ChangeOf(employee, punch, [("FromStatus", $"'{from}'"), ("Reason", $"'{reason}'"), ("ToStatus", $"'{to}'"), .. others])))
                .ShouldBe(1, $"{from} --{reason}--> {to}");
        }

        // Anything else is refused by a check constraint (547), whoever writes it.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a status that does not change", [("FromStatus", "'Valid'"), ("ToStatus", "'Valid'")]),
            ("Invalidated is terminal", [("FromStatus", "'Invalidated'"), ("Reason", "'AsyncSignalEscalation'"), ("ToStatus", "'UnderReview'")]),
            ("a valid punch is not validated", [("FromStatus", "'Valid'"), ("Reason", "'ReviewValidated'"), ("ToStatus", "'Valid'"), .. User(employee)]),
            ("a review is reopened only on a valid punch", [("FromStatus", "'UnderReview'"), ("Reason", "'ReviewReopened'"), ("ToStatus", "'UnderReview'"), .. User(employee)]),
            ("a reason outside 06", [("Reason", "'ReviewedByManager'")]),
            ("a status outside RN-180", [("ToStatus", "'Rejected'")]),
            ("the system does not validate", [("FromStatus", "'UnderReview'"), ("Reason", "'ReviewValidated'"), ("ToStatus", "'Valid'")]),
            ("a person does not escalate a signal", User(employee)),
            ("a person without their id", [("FromStatus", "'UnderReview'"), ("Reason", "'ReviewValidated'"), ("ToStatus", "'Valid'"), ("ActorKind", "'User'")]),
            ("a revalidation without its approval", [("FromStatus", "'UnderReview'"), ("Reason", "'AutoRevalidated'"), ("ToStatus", "'Valid'")]),
            ("an invalidation without its correction", [("Reason", "'InvalidatedByCorrection'"), ("ToStatus", "'Invalidated'"), .. User(employee)]),
            ("a review reopened without its reason", [("Reason", "'ReviewReopened'"), .. User(employee)]),
            ("a seq out of the chain", [("LedgerSeq", "0")]),
            ("a punch that does not exist", [("PunchId", $"'{Guid.CreateVersion7()}'")]),
            ("a note that does not exist", [("NoteId", $"'{Guid.CreateVersion7()}'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ChangeOf(employee, punch, change)))).Number.ShouldBe(547, why);
        }

        // A note is the text of one change only.
        var note = await NoteAsync(connection, employee, punch);
        var reopen = new[] { ("Reason", "'ReviewReopened'"), ("NoteId", $"'{note}'") }.Concat(User(employee)).ToArray();
        (await AppendOnlyTests.ExecuteAsync(connection, ChangeOf(employee, punch, reopen))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, ChangeOf(employee, punch, reopen)))).Number
            .ShouldBe(2601, "UQ_PunchStatusChange_NoteId");
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchStatusChange WHERE PunchId = '{punch}';")).ShouldBe(8, "the seeded one, the six and the reopening");
    }

    // A provisional punch of a worker of A, with the rows beside it (one change of status among them).
    private static async Task<(Guid Employee, Guid Punch)> PunchAsync(TestDatabase database)
    {
        var employee = Guid.CreateVersion7();
        var punch = await TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, employee, Guid.CreateVersion7());
        await TestDatabase.AddPunchCompanionsAsync(database.ConnectionString, TestDatabase.TenantA, employee, punch);
        return (employee, punch);
    }

    // The columns of a change made by a person: the worker stands in for the reviewer, which only the domain tells apart (RN-170).
    private static (string Column, string Value)[] User(Guid employee) => [("ActorKind", "'User'"), ("ActorUserId", $"'{employee}'")];

    // A note of a reviewer about the punch, with its text and its salt.
    private static async Task<Guid> NoteAsync(SqlConnection connection, Guid employee, Guid punch)
    {
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES ('{id}', @tenant, '{employee}', 'ReviewComment', '{punch}', N'Revisé la evidencia.', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), NEWID(),
                SYSUTCDATETIME());
            """)).ShouldBe(1);
        return id;
    }

    // An escalation of the system (Valid → UnderReview, AsyncSignalEscalation) of the punch, saved now; each override replaces the SQL value of one column.
    private static string ChangeOf(Guid employee, Guid punch, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["PunchId"] = $"'{punch}'",
            ["EmployeeId"] = $"'{employee}'",
            ["FromStatus"] = "'Valid'",
            ["ToStatus"] = "'UnderReview'",
            ["Reason"] = "'AsyncSignalEscalation'",
            ["LedgerSeq"] = "5",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorKind"] = "'System'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].PunchStatusChange ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
