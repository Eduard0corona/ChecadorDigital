using Jornada.IntegrationTests.Support;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The tables of the corrections (BLK-F1-019 part 19b; 06 ENT-PunchCorrection, ENT-PunchCorrectionEvent): of a correction only its projected status
/// changes and its events are append-only (TST-046), and their check constraints keep RN-160 and RN-187 whoever writes them: each kind with exactly its
/// values, only the statuses its origin reaches, one open correction per punch, and each event the first one of its origin or a transition of RN-187 by
/// the part that transition asks for.
/// </summary>
public sealed partial class PunchCorrectionSchemaTests(SqlServerFixture sql)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_of_a_correction_only_its_projected_status_changes_and_its_events_are_append_only_for_the_application_and_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, _, correction) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, Expired))).ShouldBe(1, $"control: {role} records an event");
                (await AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchCorrection SET Status = 'NoResponse', StatusChangedAtUtc = SYSUTCDATETIME();"))
                    .ShouldBe(1, $"control: {role} projects the status");
                foreach (var column in new[] { "Kind", "TargetPunchId", "ReasonCode", "ReasonNoteId", "Origin", "ProposedByUserId", "ContentSha256", "TenantId" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE [time].PunchCorrection SET {column} = {column};")))
                        .Number.ShouldBe(230, $"{role}: the content of a correction is not a column the application may update: {column}");
                }

                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchCorrection;"))).Number
                    .ShouldBe(229, $"{role}: a correction is never deleted");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchCorrectionEvent SET ToStatus = 'Accepted';")))
                    .Number.ShouldBe(229, $"{role}: UPDATE of an event is denied");
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchCorrectionEvent;"))).Number
                    .ShouldBe(229, $"{role}: DELETE of an event is denied");
            }
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchCorrection SET ReasonCode = 'Other';"))).Number
            .ShouldBe(51001, "the trigger stops even the owner: the content of a correction never changes");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE [time].PunchCorrectionEvent SET ToStatus = 'Accepted';"))).Number
            .ShouldBe(51000, "the trigger stops even the owner");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM [time].PunchCorrectionEvent;"))).Number.ShouldBe(51000);
        (await CountAsync(connection, "SELECT COUNT(*) FROM [time].PunchCorrectionEvent;")).ShouldBe(3, "nothing changed: the one seeded and the two recorded");
        (await CountAsync(connection, "SELECT COUNT(*) FROM [time].PunchCorrection WHERE ReasonCode = 'DuplicatePunch' AND Kind = 'InvalidatePunch';")).ShouldBe(1);
    }

    [Fact]
    public async Task RN_160_the_table_takes_each_kind_with_exactly_its_values_and_refuses_any_other_shape()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch, _) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var self = Guid.CreateVersion7();

        // The five kinds of 06, each one with its values (withdrawn, so they do not count as open for the punch).
        var kinds = new (string Kind, (string Column, string Value)[] Values)[]
        {
            ("AddPunch", [("TargetPunchId", "NULL"), ("ProposedPunchType", "'ClockOut'"), ("ProposedOccurredAtUtc", HourAgo)]),
            ("ChangeTime", [("ProposedOccurredAtUtc", HourAgo)]),
            ("ChangeType", [("ProposedPunchType", "'BreakStart'")]),
            ("InvalidatePunch", []),
            ("ReassignWorkdayDate", [("ProposedWorkdayDate", "DATEADD(DAY, -1, CONVERT(date, SYSUTCDATETIME()))")]),
        };
        foreach (var (kind, values) in kinds)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, await NoteAsync(connection, employee), [("Kind", $"'{kind}'"), .. values])))
                .ShouldBe(1, kind);
        }

        // Anything else is refused by a check constraint or a foreign key (547), whoever writes it. They name a punch with no open correction, so the
        // unique index of RN-160 is not in question.
        var free = await TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, employee, Guid.CreateVersion7());
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("an added punch has no target", [("Kind", "'AddPunch'"), ("ProposedPunchType", "'ClockOut'"), ("ProposedOccurredAtUtc", HourAgo)]),
            ("an added punch has its type", [("Kind", "'AddPunch'"), ("TargetPunchId", "NULL"), ("ProposedOccurredAtUtc", HourAgo)]),
            ("a change of time has its time", [("Kind", "'ChangeTime'")]),
            ("a change of time does not change the type", [("Kind", "'ChangeTime'"), ("ProposedOccurredAtUtc", HourAgo), ("ProposedPunchType", "'ClockOut'")]),
            ("a change of type has its type", [("Kind", "'ChangeType'")]),
            ("an invalidation proposes nothing", [("ProposedOccurredAtUtc", HourAgo)]),
            ("a reassignment has its date", [("Kind", "'ReassignWorkdayDate'")]),
            ("a reassignment to the same day", [("Kind", "'ReassignWorkdayDate'"), ("ProposedWorkdayDate", "CONVERT(date, SYSUTCDATETIME())")]),
            ("a reassignment to D+2", [("Kind", "'ReassignWorkdayDate'"), ("ProposedWorkdayDate", "DATEADD(DAY, 2, CONVERT(date, SYSUTCDATETIME()))")]),
            ("a kind outside 06", [("Kind", "'DeletePunch'")]),
            ("a type outside 06", [("Kind", "'ChangeType'"), ("ProposedPunchType", "'Lunch'")]),
            ("a proposed time after the proposal", [("Kind", "'ChangeTime'"), ("ProposedOccurredAtUtc", "DATEADD(MINUTE, 1, SYSUTCDATETIME())")]),
            ("an origin outside 06", [("Origin", "'Robot'")]),
            ("a status outside 06", [("Status", "'Approved'")]),
            ("a request of the worker never waits for the worker", [("Origin", "'Employee'"), ("Status", "'PendingEmployee'")]),
            ("a request of the worker is never resolved by the employer", [("Origin", "'Employee'"), ("Status", "'EmployerResolved'"), ("AppliedAtUtc", "SYSUTCDATETIME()")]),
            ("a request of the worker never goes without response", [("Origin", "'Employee'"), ("Status", "'NoResponse'")]),
            ("a proposal of the employer never waits for approval", [("Status", "'PendingApproval'")]),
            ("an accepted correction has the instant it applied", [("Status", "'Accepted'")]),
            ("a withdrawn correction never applied", [("AppliedAtUtc", "SYSUTCDATETIME()")]),
            ("a correction of an objection carries its case", [("Origin", "'Objection'")]),
            ("only a correction of an objection carries a case", [("ObjectionCaseId", "NEWID()")]),
            ("only an added punch creates one", [("Status", "'Accepted'"), ("AppliedAtUtc", "SYSUTCDATETIME()"), ("CreatedPunchId", $"'{punch}'")]),
            (
                "an added punch creates its punch only when it applies",
                [("Kind", "'AddPunch'"), ("TargetPunchId", "NULL"), ("ProposedPunchType", "'ClockOut'"), ("ProposedOccurredAtUtc", HourAgo), ("CreatedPunchId", $"'{punch}'")]),
            ("a status changed before the proposal", [("StatusChangedAtUtc", "DATEADD(MINUTE, -1, SYSUTCDATETIME())")]),
            ("a reason without its code", [("ReasonCode", "''")]),
            ("a correction is not its own parent", [("Id", $"'{self}'"), ("ParentCorrectionId", $"'{self}'")]),
            ("a punch that does not exist", [("TargetPunchId", $"'{Guid.CreateVersion7()}'")]),
            ("a parent that does not exist", [("ParentCorrectionId", $"'{Guid.CreateVersion7()}'")]),
        };
        foreach (var (why, change) in refused)
        {
            var note = await NoteAsync(connection, employee);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, free, note, change)))).Number.ShouldBe(547, why);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, Guid.CreateVersion7())))).Number
            .ShouldBe(547, "a reason that does not exist");

        // RN-160: one open correction per punch (the seeded proposal waits for the worker); a closed one beside it, or an open one of another punch, is fine.
        var open = new[] { ("Status", "'PendingEmployee'") };
        var second = CorrectionOf(employee, punch, await NoteAsync(connection, employee), open);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, second))).Number.ShouldBe(2601, "UQ_PunchCorrection_OpenPerPunch");
        var request = CorrectionOf(employee, punch, await NoteAsync(connection, employee), [("Origin", "'Employee'"), ("Status", "'PendingApproval'")]);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, request))).Number.ShouldBe(2601, "a request of the worker is open as well");
        (await AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, free, await NoteAsync(connection, employee), open))).ShouldBe(1, "another punch");
        (await AppendOnlyTests.ExecuteAsync(
            connection,
            CorrectionOf(employee, punch, await NoteAsync(connection, employee), [("Status", "'Rejected'")]))).ShouldBe(1, "a closed correction of the punch");

        // A reason is the text of one correction only.
        var reason = await NoteAsync(connection, employee);
        (await AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, reason))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, reason)))).Number
            .ShouldBe(2601, "UQ_PunchCorrection_ReasonNoteId");
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = '{employee}';"))
            .ShouldBe(9, "the seeded one, the five kinds, the other punch, the closed one and the last one");
    }

    [Fact]
    public async Task RN_187_the_events_take_each_first_event_and_each_transition_by_its_part_and_refuse_any_other()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, _, correction) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var evidence = ("EvidenceAttachmentId", "NEWID()");

        // The first event of each origin and each transition of RN-187, by its part, with the note and the evidence it needs.
        var allowed = new (string? From, string Event, string To, string Role, (string Column, string Value)[] Others)[]
        {
            (null, "Requested", "PendingApproval", "Proposer", []),
            (null, "Proposed", "PendingEmployee", "Proposer", []),
            (null, "CounterProposed", "PendingApproval", "Proposer", []),
            (null, "CounterProposed", "PendingEmployee", "Proposer", []),
            ("PendingApproval", "ApprovedAsIs", "Accepted", "Approver", []),
            ("PendingApproval", "ApprovedWithChanges", "Withdrawn", "Approver", []),
            ("PendingApproval", "Rejected", "Rejected", "Approver", [Note()]),
            ("PendingApproval", "Withdrawn", "Withdrawn", "Proposer", []),
            ("PendingApproval", "Withdrawn", "Withdrawn", "Hr", []),
            ("PendingEmployee", "Accepted", "Accepted", "AffectedEmployee", [("ReauthAtUtc", "DATEADD(SECOND, -5, SYSUTCDATETIME())")]),
            ("PendingEmployee", "Rejected", "Rejected", "AffectedEmployee", [Note()]),
            ("PendingEmployee", "NoResponse", "NoResponse", "System", SystemActor),
            ("PendingEmployee", "Withdrawn", "Withdrawn", "Proposer", []),
            ("PendingEmployee", "Withdrawn", "Withdrawn", "Hr", []),
            ("Rejected", "EmployerResolved", "EmployerResolved", "Hr", [Note(), evidence]),
            ("NoResponse", "EmployerResolved", "EmployerResolved", "Hr", [Note(), evidence]),
            ("Rejected", "EmployerResolved", "EmployerResolved", "Hr", [Note(), Evidence()]),
            ("NoResponse", "EmployerResolved", "EmployerResolved", "Hr", [Note(), Evidence()]),
            ("Rejected", "Withdrawn", "Withdrawn", "Hr", []),
            ("NoResponse", "Withdrawn", "Withdrawn", "Hr", []),
        };
        foreach (var (from, type, to, role, others) in allowed)
        {
            var notes = await NotesAsync(connection, employee, correction, others);
            (await AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, [.. Transition(from, type, to, role), .. notes])))
                .ShouldBe(1, $"{from ?? "∅"} --{type} by {role}--> {to}");
        }

        // Anything else is refused by a check constraint or a foreign key (547), whoever writes it.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a request never waits for the worker", Transition(null, "Requested", "PendingEmployee", "Proposer")),
            ("a proposal never waits for approval", Transition(null, "Proposed", "PendingApproval", "Proposer")),
            ("the first event is of the one who proposes", Transition(null, "Proposed", "PendingEmployee", "Hr")),
            ("only the worker accepts a proposal", Transition("PendingEmployee", "Accepted", "Accepted", "Proposer")),
            ("HR does not accept in the place of the worker", Transition("PendingEmployee", "Accepted", "Accepted", "Hr")),
            ("a request is approved, not accepted", Transition("PendingApproval", "Accepted", "Accepted", "AffectedEmployee")),
            ("only the approver approves", Transition("PendingApproval", "ApprovedAsIs", "Accepted", "Hr")),
            ("the employer resolves only what the worker did not accept", [.. Transition("PendingEmployee", "EmployerResolved", "EmployerResolved", "Hr"), Note(), evidence]),
            ("only HR resolves", [.. Transition("Rejected", "EmployerResolved", "EmployerResolved", "Proposer"), Note(), evidence]),
            ("the time runs out only for the system", Transition("PendingEmployee", "NoResponse", "NoResponse", "Hr")),
            ("a terminal status does not change", Transition("Withdrawn", "Withdrawn", "Withdrawn", "Hr")),
            ("an accepted correction is not withdrawn", Transition("Accepted", "Withdrawn", "Withdrawn", "Hr")),
            ("an event outside 06", Transition("PendingEmployee", "Cancelled", "Withdrawn", "Proposer")),
            ("a rejection without its comment", Transition("PendingEmployee", "Rejected", "Rejected", "AffectedEmployee")),
            ("a resolution without its justification", [.. Transition("Rejected", "EmployerResolved", "EmployerResolved", "Hr"), evidence]),
            ("a resolution without its evidence", [.. Transition("Rejected", "EmployerResolved", "EmployerResolved", "Hr"), Note()]),
            ("the system acts with no user", [.. Transition("PendingEmployee", "NoResponse", "NoResponse", "System"), ("ActorKind", "'System'")]),
            ("a person always with their user", [("ActorUserId", "NULL")]),
            ("a person is not the system", [("ActorKind", "'System'")]),
            ("a reauthentication after the event", [("ReauthAtUtc", "DATEADD(MINUTE, 1, SYSUTCDATETIME())")]),
            ("a seq out of the chain", [("LedgerSeq", "0")]),
            ("a correction that does not exist", [("CorrectionId", $"'{Guid.CreateVersion7()}'")]),
            ("a note that does not exist", [("NoteId", $"'{Guid.CreateVersion7()}'")]),
            ("an evidence in words that does not exist", [.. Transition("Rejected", "EmployerResolved", "EmployerResolved", "Hr"), Note(), ("EvidenceNoteId", $"'{Guid.CreateVersion7()}'")]),
        };
        foreach (var (why, change) in refused)
        {
            var notes = await NotesAsync(connection, employee, correction, change);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, notes)))).Number.ShouldBe(547, why);
        }

        // A note is the text of one event only.
        var note = await NoteAsync(connection, employee, correction, "CorrectionResponse");
        (string Column, string Value)[] rejection = [.. Transition("PendingEmployee", "Rejected", "Rejected", "AffectedEmployee"), ("NoteId", $"'{note}'")];
        (await AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, rejection))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, rejection)))).Number
            .ShouldBe(2601, "UQ_PunchCorrectionEvent_NoteId");

        // So is the evidence described in words of a resolution (part 19g).
        (string Column, string Value)[] resolution =
            [.. Transition("Rejected", "EmployerResolved", "EmployerResolved", "Hr"), ("EvidenceNoteId", $"'{await NoteAsync(connection, employee, correction, "ResolutionEvidence")}'")];
        (await AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, await NotesAsync(connection, employee, correction, [.. resolution, Note()])))).ShouldBe(1);
        var again = await NotesAsync(connection, employee, correction, [.. resolution, Note()]);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, again)))).Number
            .ShouldBe(2601, "UQ_PunchCorrectionEvent_EvidenceNoteId");
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE CorrectionId = '{correction}';"))
            .ShouldBe(allowed.Length + 3, "the seeded one, the allowed ones, the rejection and the resolution");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_a_correction_or_an_event_of_another_tenant_fails_with_error_33504_and_is_not_seen_by_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, _, correction) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var tenantB = ("TenantId", $"'{TestDatabase.TenantB.Value}'");

        // Their foreign keys hold (checked without row-level security), so only the block predicate can refuse them.
        (string Column, string Value)[] added = [("Kind", "'AddPunch'"), ("TargetPunchId", "NULL"), ("ProposedPunchType", "'ClockOut'"), ("ProposedOccurredAtUtc", HourAgo), tenantB];
        var reason = await NoteAsync(connection, employee);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, Guid.Empty, reason, added)))).Number
            .ShouldBe(33504, "a correction of another tenant");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(employee, correction, [tenantB])))).Number
            .ShouldBe(33504, "an event of another tenant");

        await using var other = await database.OpenAsync(TestDatabase.TenantB);
        (await CountAsync(other, $"SELECT COUNT(*) FROM [time].PunchCorrection WHERE Id = '{correction}';")).ShouldBe(0, "B does not see the correction of A");
        (await CountAsync(other, $"SELECT COUNT(*) FROM [time].PunchCorrectionEvent WHERE CorrectionId = '{correction}';")).ShouldBe(0);
    }

    // An hour ago: a proposed time before the proposal (CK_PunchCorrection_ProposedNotFuture), so only the shape is in question.
    private const string HourAgo = "DATEADD(HOUR, -1, SYSUTCDATETIME())";

    // The actor of an expiry: the system, with no user.
    private static readonly (string Column, string Value)[] SystemActor = [("ActorKind", "'System'"), ("ActorUserId", "NULL")];

    // The time of the seeded proposal runs out (PendingEmployee → NoResponse, by the system).
    private static readonly (string Column, string Value)[] Expired = [.. Transition("PendingEmployee", "NoResponse", "NoResponse", "System"), .. SystemActor];

    // A provisional punch of a worker of A, with the rows beside it (a proposal of HR to invalidate it, waiting for the worker, among them).
    private static async Task<(Guid Employee, Guid Punch, Guid Correction)> SeededAsync(TestDatabase database)
    {
        var employee = Guid.CreateVersion7();
        var punch = await TestDatabase.AddPunchAsync(database.ConnectionString, TestDatabase.TenantA, employee, Guid.CreateVersion7());
        await TestDatabase.AddPunchCompanionsAsync(database.ConnectionString, TestDatabase.TenantA, employee, punch);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT Id FROM [time].PunchCorrection WHERE TargetPunchId = '{punch}';";
        return (employee, punch, (Guid)(await command.ExecuteScalarAsync(Token))!);
    }

    private static (string Column, string Value)[] Transition(string? from, string type, string to, string role) =>
        [("FromStatus", from is null ? "NULL" : $"'{from}'"), ("EventType", $"'{type}'"), ("ToStatus", $"'{to}'"), ("ActorRole", $"'{role}'")];

    // The placeholder of a note an event needs, replaced by a real note (NotesAsync).
    private static (string Column, string Value) Note() => ("NoteId", NotePlaceholder);

    private const string NotePlaceholder = "@note";

    // The placeholder of the evidence described in words of a resolution, replaced by a real note of its kind (part 19g).
    private static (string Column, string Value) Evidence() => ("EvidenceNoteId", EvidencePlaceholder);

    private const string EvidencePlaceholder = "@evidence";

    private static async Task<(string Column, string Value)[]> NotesAsync(SqlConnection connection, Guid employee, Guid correction, (string Column, string Value)[] change)
    {
        var result = new List<(string Column, string Value)>();
        foreach (var (column, value) in change)
        {
            result.Add(value switch
            {
                NotePlaceholder => (column, $"'{await NoteAsync(connection, employee, correction, "CorrectionResponse")}'"),
                EvidencePlaceholder => (column, $"'{await NoteAsync(connection, employee, correction, "ResolutionEvidence")}'"),
                _ => (column, value),
            });
        }

        return [.. result];
    }

    // A note of the corrections, with its text and its salt: the reason of a correction by default.
    private static async Task<Guid> NoteAsync(SqlConnection connection, Guid employee, Guid? subject = null, string kind = "CorrectionReason")
    {
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES ('{id}', @tenant, '{employee}', '{kind}', '{subject ?? id}', N'Texto de la corrección.', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), NEWID(),
                SYSUTCDATETIME());
            """)).ShouldBe(1);
        return id;
    }

    // A proposal of HR to invalidate the punch, withdrawn and proposed a second ago; each override replaces the SQL value of one column.
    private static string CorrectionOf(Guid employee, Guid punch, Guid reason, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["EmployeeId"] = $"'{employee}'",
            ["WorkdayDate"] = "CONVERT(date, SYSUTCDATETIME())",
            ["Kind"] = "'InvalidatePunch'",
            ["TargetPunchId"] = $"'{punch}'",
            ["ReasonCode"] = "'DuplicatePunch'",
            ["ReasonNoteId"] = $"'{reason}'",
            ["Origin"] = "'Hr'",
            ["ProposedByUserId"] = $"'{employee}'",
            ["ProposedAtUtc"] = "DATEADD(SECOND, -1, SYSUTCDATETIME())",
            ["IsExtemporaneous"] = "0",
            ["ContentSha256"] = "CRYPT_GEN_RANDOM(32)",
            ["Status"] = "'Withdrawn'",
            ["StatusChangedAtUtc"] = "SYSUTCDATETIME()",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].PunchCorrection ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // A withdrawal of the correction by its proposer, saved now; each override replaces the SQL value of one column.
    private static string EventOf(Guid employee, Guid correction, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["CorrectionId"] = $"'{correction}'",
            ["EmployeeId"] = $"'{employee}'",
            ["EventType"] = "'Withdrawn'",
            ["FromStatus"] = "'PendingEmployee'",
            ["ToStatus"] = "'Withdrawn'",
            ["ActorRole"] = "'Proposer'",
            ["ContentSha256"] = "CRYPT_GEN_RANDOM(32)",
            ["LedgerSeq"] = "6",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorUserId"] = $"'{employee}'",
            ["ActorKind"] = "'User'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].PunchCorrectionEvent ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    private static async Task<int> CountAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }
}
