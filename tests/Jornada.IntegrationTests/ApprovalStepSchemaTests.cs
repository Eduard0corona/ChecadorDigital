using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The table of the steps of the approvals (BLK-F1-019 part 19h-1; 06 §3.8 <c>req.ApprovalStep</c>): its check constraints keep the route whoever writes
/// it (each kind of assignee with its id, never the worker themselves, RN-201 and A-1; the vocabulary of 06; a decided step with who and when; JSON where
/// JSON goes), one pending step per subject even when two deliveries race, and row-level security as in every business table (TST-049).
/// </summary>
public sealed class ApprovalStepSchemaTests(SqlServerFixture sql)
{
    private const string Decided = "SYSUTCDATETIME()";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_201_the_table_takes_each_kind_of_assignee_with_its_id_and_refuses_any_other_shape_whoever_writes_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var worker = Guid.CreateVersion7();

        // The four kinds of 06 and the six statuses, each one with its shape (each of a subject of its own, so the unique index is not in question).
        var taken = new (string What, (string Column, string Value)[] Change)[]
        {
            ("a direct manager", []),
            ("the manager of the manager", [("AssigneeKind", "'ManagerOfManager'"), ("Level", "2")]),
            ("HR of the scope", [("AssigneeKind", "'HrOfScope'"), ("AssigneeEmployeeId", "NULL")]),
            ("a specific user", [("AssigneeKind", "'SpecificUser'"), ("AssigneeEmployeeId", "NULL"), ("AssigneeUserId", "NEWID()")]),
            ("approved", [("Status", "'Approved'"), ("DecidedByUserId", "NEWID()"), ("DecidedAtUtc", Decided), ("DecisionPayloadJson", "N'{\"changes\":{}}'")]),
            ("rejected", [("Status", "'Rejected'"), ("DecidedByUserId", "NEWID()"), ("DecidedAtUtc", Decided), ("NoteId", "NEWID()")]),
            ("skipped", [("Status", "'Skipped'")]),
            ("cancelled", [("Status", "'Cancelled'")]),
            ("superseded", [("Status", "'Superseded'")]),
        };
        foreach (var (what, change) in taken)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, Guid.CreateVersion7(), change))).ShouldBe(1, what);
        }

        // Anything else is refused by a check constraint (547).
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("RN-201: the worker never decides their own subject", [("AssigneeEmployeeId", $"'{worker}'")]),
            ("a manager without their employee", [("AssigneeEmployeeId", "NULL")]),
            ("the manager of the manager without their employee", [("AssigneeKind", "'ManagerOfManager'"), ("AssigneeEmployeeId", "NULL")]),
            ("a specific user without their user", [("AssigneeKind", "'SpecificUser'"), ("AssigneeEmployeeId", "NULL")]),
            ("HR of the scope is not one employee", [("AssigneeKind", "'HrOfScope'")]),
            ("a kind outside 06", [("AssigneeKind", "'Committee'")]),
            ("a status outside 06", [("Status", "'Escalated'")]),
            ("a pending step decided by someone", [("DecidedByUserId", "NEWID()")]),
            ("a pending step decided at an instant", [("DecidedAtUtc", Decided)]),
            ("an approval without who", [("Status", "'Approved'"), ("DecidedAtUtc", Decided)]),
            ("a rejection without when", [("Status", "'Rejected'"), ("DecidedByUserId", "NEWID()")]),
            ("level 0", [("Level", "0")]),
            ("a module outside the ones with approvals", [("SubjectModule", "'Payroll'")]),
            ("a subject outside the ones with approvals", [("SubjectType", "'Vacation'")]),
            ("a card that is not JSON", [("SummaryJson", "N'card'")]),
            ("a decision that is not JSON", [("Status", "'Approved'"), ("DecidedByUserId", "NEWID()"), ("DecidedAtUtc", Decided), ("DecisionPayloadJson", "N'{'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, Guid.CreateVersion7(), change)))).Number
                .ShouldBe(547, why);
        }

        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalStep;")).ShouldBe(taken.Length, "only the shapes of 06 were written");
    }

    [Fact]
    public async Task A_subject_has_one_pending_step_even_when_two_deliveries_race_and_a_closed_step_beside_it_is_fine()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var worker = Guid.CreateVersion7();
        var subject = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, subject))).ShouldBe(1);

        // The second delivery got past the read of the consumer: only the filtered unique index stops it, whatever its assignee.
        var hr = new[] { ("AssigneeKind", "'HrOfScope'"), ("AssigneeEmployeeId", "NULL") };
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, subject, hr)))).Number
            .ShouldBe(2601, "UQ_ApprovalStep_PendingPerSubject");

        (await AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, subject, [("Status", "'Superseded'")]))).ShouldBe(1, "a closed step of the subject");
        (await AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, Guid.CreateVersion7()))).ShouldBe(1, "a pending step of another subject");
        (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE req.ApprovalStep SET Status = 'Cancelled' WHERE SubjectId = '{subject}' AND Status = 'Pending';"))
            .ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, subject, hr))).ShouldBe(1, "once the pending step closed, the subject may wait again");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_a_step_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRequests: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var worker = Guid.CreateVersion7();
        var subject = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, subject))).ShouldBe(1, "control: A writes its step");
        (await CountAsync(connection, "SELECT COUNT(*) FROM req.ApprovalStep;")).ShouldBe(1, "control: A sees it");

        var tenantB = ("TenantId", $"'{TestDatabase.TenantB.Value}'");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, StepOf(worker, Guid.CreateVersion7(), [tenantB])))).Number
            .ShouldBe(33504, "A does not write a step of B");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection,
            $"UPDATE req.ApprovalStep SET TenantId = '{TestDatabase.TenantB.Value}' WHERE SubjectId = '{subject}';"))).Number
            .ShouldBe(33504, "A does not move its step to B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, "SELECT COUNT(*) FROM req.ApprovalStep;")).ShouldBe(0, "B does not see the step of A");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, StepOf(worker, Guid.CreateVersion7())))).Number
                .ShouldBe(33504, "B does not write a step of A");
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE req.ApprovalStep SET Status = 'Cancelled' WHERE SubjectId = '{subject}';"))
                .ShouldBe(0, "B does not decide the step of A");
            (await AppendOnlyTests.ExecuteAsync(other, $"DELETE FROM req.ApprovalStep WHERE SubjectId = '{subject}';")).ShouldBe(0, "B does not delete it");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM req.ApprovalStep;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        (await CountAsync(connection, $"SELECT COUNT(*) FROM req.ApprovalStep WHERE SubjectId = '{subject}' AND Status = 'Pending';"))
            .ShouldBe(1, "the step of A is still there and still pending");
    }

    /// <summary>
    /// An insert of a step of tenant A (from <c>@tenant</c>): a pending correction of <paramref name="worker"/> for their direct manager, changed by
    /// <paramref name="overrides"/>.
    /// </summary>
    private static string StepOf(Guid worker, Guid subject, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["SubjectModule"] = "'TimeTracking'",
            ["SubjectType"] = "'PunchCorrection'",
            ["SubjectId"] = $"'{subject}'",
            ["SubjectEmployeeId"] = $"'{worker}'",
            ["RequesterUserId"] = "NEWID()",
            ["Level"] = "1",
            ["AssigneeKind"] = "'DirectManager'",
            ["AssigneeEmployeeId"] = "NEWID()",
            ["AssigneeUserId"] = "NULL",
            ["Status"] = "'Pending'",
            ["DueAtUtc"] = "DATEADD(HOUR, 48, SYSUTCDATETIME())",
            ["DecidedByUserId"] = "NULL",
            ["DecidedAtUtc"] = "NULL",
            ["DecisionPayloadJson"] = "NULL",
            ["NoteId"] = "NULL",
            ["SummaryJson"] = "N'{\"kind\":\"ChangeTime\"}'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO req.ApprovalStep ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
