using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Domain.Timesheets;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The events of the transitions of a case of objection and their notes (BLK-F1-028 part 28f-1b-1; 06 ENT-AttendanceEvent, ENT-AttendanceNote; 03 §10;
/// PA-028-15, PA-028-40): the check constraints written from the core of part 28a refuse an event it would not allow, whoever writes it; the events are
/// append-only (the application roles neither update nor delete them, and the trigger stops even the owner); a note is suppressible (its text goes with its
/// salt and its commitment stays, by a signed procedure of retention to come: the role has no direct DML on it); and row-level security and the filter of
/// EF Core keep both in their tenant. Nothing of the product writes in them yet.
/// </summary>
public sealed class AttendanceEventSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Worker = Guid.Parse("019a2800-0000-7000-8000-00000000001a");

    private static readonly Guid Hr = Guid.Parse("019a2800-0000-7000-8000-00000000001b");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PA_028_40_the_event_table_takes_each_transition_of_a_case_that_the_core_allows_HR_and_PA_028_46_a_close_with_its_explanation_and_refuses_any_other_shape()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        foreach (var (eventType, from, to, needsNote) in AttendanceEventChecks.CaseRows)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, EventOf(
                ("EventType", $"'{eventType}'"), ("FromStatus", $"'{from}'"), ("ToStatus", $"'{to}'"), ("NoteId", needsNote ? "NEWID()" : "NULL"))))
                .ShouldBe(1, $"{eventType} {from} -> {to}");
        }

        // PA-028-46 (part 28f-2a-2): the close as CorrectionsResolved may also carry its explanation; the command decides when it is required.
        (await AppendOnlyTests.ExecuteAsync(connection, EventOf(Resolution("CorrectionsResolved", note: true)))).ShouldBe(1, "CorrectionsResolved with its explanation");

        // A check constraint (547) refuses anything else.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a subject outside the vocabulary", [("SubjectType", "'Incident'")]),
            ("another case of the subject", [("SubjectType", "'timesheetobjectioncase'")]),
            ("an event outside the vocabulary", [("EventType", "'Reopened'")]),
            ("PA-028-15: NoChangeNeeded without its explanation", Resolution("NoChangeNeeded", note: false)),
            ("PA-028-40: the assignment carries no note", [("NoteId", "NEWID()")]),
            ("RN-188: a case nobody took does not close", [.. Resolution("CorrectionsResolved", note: false), ("FromStatus", "'Open'")]),
            ("a resolved case is never taken again", [("FromStatus", "'Resolved'")]),
            ("the assignment leaves the case InProgress, never Resolved", [("ToStatus", "'Resolved'")]),
            ("a closed case never reopens", [("FromStatus", "'Resolved'"), ("ToStatus", "'Open'")]),
            ("a transition of a case has the status it comes from", [("FromStatus", "NULL")]),
            ("and the one it goes to", [("ToStatus", "NULL")]),
            ("a status outside the vocabulary", [("FromStatus", "'Pending'")]),
            ("D14: the system takes no case", [("ActorKind", "'System'"), ("ActorUserId", "NULL")]),
            ("never a kiosk", [("ActorKind", "'Kiosk'")]),
            ("a person without their user", [("ActorUserId", "NULL")]),
            ("HR acts in its own name", [("OnBehalfOfUserId", $"'{Worker}'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, EventOf(change)))).Number.ShouldBe(547, why);
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.AttendanceEvent;")).ShouldBe(AttendanceEventChecks.CaseRows.Count + 1);
        (await ScalarAsync(connection, """
            SELECT COUNT(*) FROM sys.check_constraints
            WHERE name IN (N'CK_AttendanceEvent_Note', N'CK_AttendanceNote_Kind') AND is_not_trusted = 0 AND is_disabled = 0;
            """)).ShouldBe(2, "the two checks widened by part 28f-2a-2 are validated (WITH CHECK)");
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'att.AttendanceEvent');")).ShouldBe(
            [
                "CK_AttendanceEvent_SubjectType", "CK_AttendanceEvent_EventType", "CK_AttendanceEvent_FromStatus", "CK_AttendanceEvent_ToStatus",
                "CK_AttendanceEvent_Transition", "CK_AttendanceEvent_ActorKind", "CK_AttendanceEvent_Actor", "CK_AttendanceEvent_Note",
            ],
            ignoreOrder: true);
        await ShouldHaveItsIndexesAsync(connection, "att.AttendanceEvent", "CIX_AttendanceEvent (TenantId, SubjectType, SubjectId, RecordedAtUtc, Id)");
        await ShouldHaveItsTriggerAndClassAsync(connection, "att.AttendanceEvent", typeof(AttendanceEventRecord), ["TR_AttendanceEvent_AppendOnly"], TableClass.AppendOnly);
    }

    [Fact]
    public async Task PA_028_15_the_note_table_keeps_an_explanation_with_its_salt_until_the_retention_suppresses_both_and_refuses_any_other_shape()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await AppendOnlyTests.ExecuteAsync(connection, NoteOf(Guid.CreateVersion7()))).ShouldBe(1, "an explanation with its salt");
        (await AppendOnlyTests.ExecuteAsync(connection, NoteOf(Guid.CreateVersion7(), ("Kind", "'OperationReason'"))))
            .ShouldBe(1, "PA-028-47 (part 28f-2a-2): the reason of an operation of a case");
        (await AppendOnlyTests.ExecuteAsync(connection, NoteOf(Guid.CreateVersion7(), ("Text", "NULL"), ("Salt", "NULL"), ("SuppressedAtUtc", "SYSUTCDATETIME()"))))
            .ShouldBe(1, "a suppressed one: its commitment stays");

        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a kind outside the vocabulary", [("Kind", "'ReviewComment'")]),
            ("another kind", [("Kind", "'operationreason'")]),
            ("PA-028-15: an empty explanation", [("Text", "N''")]),
            ("a text without its salt", [("Salt", "NULL")]),
            ("a text suppressed and still there", [("SuppressedAtUtc", "SYSUTCDATETIME()")]),
            ("a salt without its text", [("Text", "NULL")]),
            ("suppressed without saying when", [("Text", "NULL"), ("Salt", "NULL")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, NoteOf(Guid.CreateVersion7(), change)))).Number.ShouldBe(547, why);
        }

        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'att.AttendanceNote');"))
            .ShouldBe(["CK_AttendanceNote_Kind", "CK_AttendanceNote_Suppression", "CK_AttendanceNote_Text"], ignoreOrder: true);
        await ShouldHaveItsIndexesAsync(connection, "att.AttendanceNote", "CIX_AttendanceNote (TenantId, SubjectId, CreatedAtUtc, Id)");
        await ShouldHaveItsTriggerAndClassAsync(connection, "att.AttendanceNote", typeof(AttendanceNoteRecord), [], TableClass.Suppressible);
    }

    [Fact]
    public async Task SEC_005_the_application_appends_an_event_and_a_note_and_never_rewrites_them_the_retention_role_has_no_direct_dml_on_the_note_and_the_trigger_stops_even_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_retention", "jornada_retention_role");
        var note = Guid.CreateVersion7();

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            (await AppendOnlyTests.ExecuteAsync(connection, NoteOf(note))).ShouldBe(1, "control: the API keeps the explanation");
            (await AppendOnlyTests.ExecuteAsync(connection, EventOf([.. Resolution("NoChangeNeeded", note: false), ("NoteId", $"'{note}'")])))
                .ShouldBe(1, "control: and the event that closes the case with it");
            (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.AttendanceEvent e JOIN att.AttendanceNote n ON n.Id = e.NoteId;")).ShouldBe(1, "and reads them");

            // Literals, never the column itself: whatever the column, the API has no UPDATE on either table.
            foreach (var statement in new[]
            {
                "UPDATE att.AttendanceEvent SET NoteId = NULL;", "UPDATE att.AttendanceEvent SET EventType = 'Assigned';", "DELETE FROM att.AttendanceEvent;",
                "UPDATE att.AttendanceNote SET Text = N'Otro texto';", "UPDATE att.AttendanceNote SET Text = NULL, Salt = NULL, SuppressedAtUtc = SYSUTCDATETIME();",
                "UPDATE att.AttendanceNote SET Commitment = CRYPT_GEN_RANDOM(32);", "DELETE FROM att.AttendanceNote;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        // The dissociation fails closed until its signed procedure of retention, so nothing used the transitional grant of the role and it left this table in
        // part 33g-1f-2a (PA-107): the role has no direct DML on the note.
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_retention"))
        {
            foreach (var statement in new[]
            {
                "SELECT TOP (1) Text FROM att.AttendanceNote;", $"UPDATE att.AttendanceNote SET Text = NULL, Salt = NULL, SuppressedAtUtc = SYSUTCDATETIME() WHERE Id = '{note}';",
                "DELETE FROM att.AttendanceNote;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        // The shape of the suppression, as a signed procedure (with the permissions of its certificate) will write it.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.AttendanceNote SET Text = NULL WHERE Id = '{note}';")))
            .Number.ShouldBe(547, "the text goes with its salt and the instant of its suppression (CK_AttendanceNote_Suppression)");
        (await AppendOnlyTests.ExecuteAsync(
            connection, $"UPDATE att.AttendanceNote SET Text = NULL, Salt = NULL, SuppressedAtUtc = SYSUTCDATETIME() WHERE Id = '{note}';"))
            .ShouldBe(1, "the suppression erases the text");

        // The owner of the database has every permission: the trigger keeps the transition.
        foreach (var statement in new[] { "UPDATE att.AttendanceEvent SET NoteId = NULL;", "DELETE FROM att.AttendanceEvent;" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(51000, statement);
        }

        (await ScalarAsync(connection, $"""
            SELECT COUNT(*) FROM att.AttendanceEvent e JOIN att.AttendanceNote n ON n.Id = e.NoteId
            WHERE e.EventType = 'NoChangeNeeded' AND n.Id = '{note}' AND n.Text IS NULL AND n.Salt IS NULL AND n.SuppressedAtUtc IS NOT NULL
                AND DATALENGTH(n.Commitment) = 32;
            """)).ShouldBe(1, "PA-028-15: the transition stays although the text was suppressed, and the commitment proves it existed");
    }

    [Fact]
    public async Task SEC_002_an_event_or_a_note_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var note = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, NoteOf(note))).ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, EventOf())).ShouldBe(1, "control: A writes its event and its note");

        var foreign = ("TenantId", $"'{TestDatabase.TenantB.Value}'");
        foreach (var statement in new[] { EventOf(foreign), NoteOf(Guid.CreateVersion7(), foreign) })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number
                .ShouldBe(33504, $"A does not write a row of B: {statement[..32]}");
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, $"UPDATE att.AttendanceNote SET TenantId = '{TestDatabase.TenantB.Value}' WHERE Id = '{note}';"))).Number
            .ShouldBe(33504, "A does not move its note to B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreach (var table in new[] { "att.AttendanceEvent", "att.AttendanceNote" })
            {
                (await ScalarAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"B does not see {table} of A");
            }

            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE att.AttendanceNote SET Text = N'Otro texto' WHERE Id = '{note}';")).ShouldBe(0, "nor rewrites it");
            (await AppendOnlyTests.ExecuteAsync(other, $"DELETE FROM att.AttendanceNote WHERE Id = '{note}';")).ShouldBe(0, "nor deletes it");
            foreach (var statement in new[] { EventOf(("TenantId", $"'{TestDatabase.TenantA.Value}'")), NoteOf(Guid.CreateVersion7(), ("TenantId", $"'{TestDatabase.TenantA.Value}'")) })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement))).Number
                    .ShouldBe(33504, $"B does not write a row of A: {statement[..32]}");
            }
        }

        await using (var none = await database.OpenAsync())
        {
            foreach (var table in new[] { "att.AttendanceEvent", "att.AttendanceNote" })
            {
                (await ScalarAsync(none, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: without SESSION_CONTEXT nothing is seen");
            }
        }

        (await ScalarAsync(connection, $"SELECT COUNT(*) FROM att.AttendanceNote WHERE Id = '{note}' AND Text = N'Los marcajes coinciden con el registro.';"))
            .ShouldBe(1, "the note of A is still there, as it was written");
    }

    [Fact]
    public async Task EF_Core_writes_an_event_and_its_note_for_the_tenant_of_the_scope_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withAttendance: true, configure: static services => services.AddTenantDbContext<AttendanceDbContext>(AttendanceModule.Schema));
        var closed = new DateTime(2027, 1, 22, 17, 0, 0, 7, DateTimeKind.Utc);
        var subject = Guid.CreateVersion7();
        var note = Guid.CreateVersion7();

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            context.AttendanceEvents.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            context.AttendanceNotes.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive);
            context.AttendanceNotes.Add(new AttendanceNoteRecord
            {
                Id = note,
                EmployeeId = EmployeeId.From(Worker),
                Kind = AttendanceVocabulary.CaseResolutionNote,
                SubjectId = subject,
                Text = "Los marcajes coinciden con el registro.",
                Salt = new byte[32],
                Commitment = Enumerable.Repeat((byte)0xc3, 32).ToArray(),
                AuthorUserId = UserId.From(Hr),
                CreatedAtUtc = closed,
            });
            context.AttendanceEvents.Add(new AttendanceEventRecord
            {
                Id = Guid.CreateVersion7(),
                SubjectType = AttendanceVocabulary.TimesheetObjectionCaseSubject,
                SubjectId = subject,
                EmployeeId = EmployeeId.From(Worker),
                EventType = nameof(TimesheetCaseResolution.NoChangeNeeded),
                FromStatus = nameof(TimesheetObjectionCaseStatus.InProgress),
                ToStatus = nameof(TimesheetObjectionCaseStatus.Resolved),
                NoteId = note,
                RecordedAtUtc = closed,
                ActorUserId = UserId.From(Hr),
                ActorKind = AttendanceVocabulary.UserActor,
            });
            await context.SaveChangesAsync(Token); // The event through the trigger of its class: EF saves without OUTPUT.
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            var stored = await context.AttendanceEvents.SingleAsync(Token);
            (stored.TenantId, stored.EventType, stored.NoteId, stored.RecordedAtUtc).ShouldBe((TestDatabase.TenantA, "NoChangeNeeded", note, closed));
            (await context.AttendanceNotes.SingleAsync(Token)).Text.ShouldBe("Los marcajes coinciden con el registro.");
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            (await context.AttendanceEvents.CountAsync(Token)).ShouldBe(0, "B does not read the events of A");
            (await context.AttendanceNotes.CountAsync(Token)).ShouldBe(0, "nor their notes");
        }
    }

    // The close of a case by HR from InProgress with its code, with or without a note.
    private static (string Column, string Value)[] Resolution(string code, bool note) =>
        [("EventType", $"'{code}'"), ("FromStatus", "'InProgress'"), ("ToStatus", "'Resolved'"), ("NoteId", note ? "NEWID()" : "NULL")];

    /// <summary>An insert of HR taking a case of objection of tenant A (from <c>@tenant</c>), changed by <paramref name="overrides"/>.</summary>
    private static string EventOf(params (string Column, string Value)[] overrides) => Insert("att.AttendanceEvent", new(StringComparer.Ordinal)
    {
        ["Id"] = $"'{Guid.CreateVersion7()}'",
        ["TenantId"] = "@tenant",
        ["SubjectType"] = "'TimesheetObjectionCase'",
        ["SubjectId"] = "NEWID()",
        ["EmployeeId"] = $"'{Worker}'",
        ["EventType"] = "'Assigned'",
        ["FromStatus"] = "'Open'",
        ["ToStatus"] = "'InProgress'",
        ["NoteId"] = "NULL",
        ["RecordedAtUtc"] = "SYSUTCDATETIME()",
        ["ActorUserId"] = $"'{Hr}'",
        ["ActorKind"] = "'User'",
        ["OnBehalfOfUserId"] = "NULL",
    }, overrides);

    /// <summary>An insert of the explanation of a case closed as <c>NoChangeNeeded</c> of tenant A, changed by <paramref name="overrides"/>.</summary>
    private static string NoteOf(Guid id, params (string Column, string Value)[] overrides) => Insert("att.AttendanceNote", new(StringComparer.Ordinal)
    {
        ["Id"] = $"'{id}'",
        ["TenantId"] = "@tenant",
        ["EmployeeId"] = $"'{Worker}'",
        ["Kind"] = "'CaseResolution'",
        ["SubjectId"] = "NEWID()",
        ["Text"] = "N'Los marcajes coinciden con el registro.'",
        ["Salt"] = "CRYPT_GEN_RANDOM(32)",
        ["Commitment"] = "CRYPT_GEN_RANDOM(32)",
        ["AuthorUserId"] = $"'{Hr}'",
        ["CreatedAtUtc"] = "SYSUTCDATETIME()",
        ["SuppressedAtUtc"] = "NULL",
    }, overrides);

    private static string Insert(string table, Dictionary<string, string> values, (string Column, string Value)[] overrides)
    {
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO {table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // The nonclustered primary key and the one clustered unique index of its reads, and no foreign key (SUPUESTO of the note, §9: the subject is in several
    // tables and the note is suppressible).
    private static async Task ShouldHaveItsIndexesAsync(SqlConnection connection, string table, string clustered)
    {
        var name = table["att.".Length..];
        (await NamesAsync(connection, $"""
            SELECT i.name COLLATE DATABASE_DEFAULT + N' ' + i.type_desc COLLATE DATABASE_DEFAULT + N' unique=' + CAST(i.is_unique AS nvarchar(1))
            FROM sys.indexes i WHERE i.object_id = OBJECT_ID(N'{table}') AND i.name IS NOT NULL;
            """)).ShouldBe([$"PK_{name} NONCLUSTERED unique=1", $"{clustered[..clustered.IndexOf(' ', StringComparison.Ordinal)]} CLUSTERED unique=1"], ignoreOrder: true);
        (await NamesAsync(connection, $"""
            SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id), N', ') WITHIN GROUP (ORDER BY ic.key_ordinal)
            FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            WHERE i.object_id = OBJECT_ID(N'{table}') AND i.type_desc = N'CLUSTERED';
            """)).ShouldBe([clustered[(clustered.IndexOf('(', StringComparison.Ordinal) + 1)..^1]], "the tenant first (06 §1.4)");
        (await ScalarAsync(connection, $"SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N'{table}');")).ShouldBe(0);
    }

    // The trigger of its class is the one its EF configuration declares (so EF saves without OUTPUT), and the class the product deploys is the tests'.
    private static async Task ShouldHaveItsTriggerAndClassAsync(SqlConnection connection, string table, Type record, string[] triggers, TableClass @class)
    {
        using var design = new AttendanceDesignTimeFactory().CreateDbContext([]);
        var declared = design.Model.FindEntityType(record).ShouldNotBeNull().GetDeclaredTriggers().Select(static declared => declared.GetDatabaseName()!).ToList();
        (await NamesAsync(connection, $"SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'{table}') AND is_disabled = 0;")).ShouldBe(declared, table);
        declared.ShouldBe(triggers);

        var deployed = TableClassification.Embedded.Rules[table];
        (deployed.Class, deployed.RetentionDelete).ShouldBe((@class, false), $"{table}: the class the product deploys");
        (deployed.MutableColumns ?? []).ShouldBeEmpty($"{table}: the application updates no column");
        var tested = TestDatabase.Classification.Rules[table];
        (tested.Class, tested.RetentionDelete).ShouldBe((deployed.Class, deployed.RetentionDelete), $"{table}: the tests build the database with the class of the product");
    }

    private static async Task<int> ScalarAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        return (int)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task<List<string>> NamesAsync(SqlConnection connection, string query)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
