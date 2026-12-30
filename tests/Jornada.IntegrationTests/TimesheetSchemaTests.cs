using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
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
/// The schema of the weekly summary (BLK-F1-028 part 28b; 06 ENT-Timesheet, ENT-TimesheetAcknowledgement, ENT-TimesheetObjectionCase): the check
/// constraints written from the core of part 28a refuse what it would not write, whoever writes it; a version keeps the compressed bytes whose SHA-256 it
/// names; the answers are append-only and a version or a case changes only its status (the application roles update nothing else, and the triggers stop
/// even the owner); and row-level security and the filter of EF Core keep the three in their tenant. Nothing of the product writes in them yet.
/// </summary>
public sealed class TimesheetSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Worker = Guid.Parse("019a2800-0000-7000-8000-00000000000a");

    private static readonly Guid Hr = Guid.Parse("019a2800-0000-7000-8000-00000000000b");

    /// <summary>The UTF-8 of a canonical document (its shape is part 28a's; here only its bytes matter).</summary>
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("""{"schema":"jornada-timesheet/v1","weekStart":"2027-01-11"}""");

    private static readonly string ContentHash = $"0x{Convert.ToHexString(SHA256.HashData(Content))}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RN_169_a_version_keeps_the_compressed_bytes_whose_SHA_256_it_names_in_each_status_and_the_table_refuses_any_other_shape()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        var version = 0;
        foreach (var status in Enum.GetValues<TimesheetStatus>())
        {
            (await AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(
                ("Version", $"{++version}"),
                ("Status", $"'{status}'"),
                ("SupersededById", status == TimesheetStatus.Superseded ? "NEWID()" : "NULL")))).ShouldBe(1, $"{status}");
        }

        (await AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(("Version", $"{++version}"), ("ChainHeadsJson", "N'{}'"))))
            .ShouldBe(1, "no chain yet: an empty object (PA-028-14)");
        (await AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(("Version", $"{++version}"), ("DeliveredAtUtc", "'2027-01-18T06:00:00'"))))
            .ShouldBe(1, "delivered as it is generated");

        // A check constraint (547) refuses anything else; bytes that are not a COMPRESS fail in DECOMPRESS (9826); the unique index (2601) a version twice.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a status outside 06", [("Status", "'Draft'")]),
            ("another case: case-sensitive although the database collation is not", [("Status", "'pending'")]),
            ("version 0: the versions of a week are numbered from 1", [("Version", "0")]),
            ("a hash that is not the one of its bytes", [("ContentSha256", $"0x{Convert.ToHexString(SHA256.HashData("{}"u8))}")]),
            ("a content that differs from the one hashed", [("ContentJson", "COMPRESS(CAST('{}' AS varbinary(max)))")]),
            ("an empty content", [("ContentJson", "0x"), ("ContentSha256", $"0x{Convert.ToHexString(SHA256.HashData([]))}")]),
            (
                "a gzip of nothing with its header (20 bytes, as other writers than COMPRESS(0x) and GZipStream write it, which give back 0x)",
                [("ContentJson", "0x1F8B08000000000002FF03000000000000000000"), ("ContentSha256", $"0x{Convert.ToHexString(SHA256.HashData([]))}")]),
            ("heads that are not JSON", [("ChainHeadsJson", "N'seq 42'")]),
            ("heads as a bare null: a head is an object, {} without a chain (PA-028-14)", [("ChainHeadsJson", "N'null'")]),
            ("heads as an empty array: one chain per worker gives one head, an object (PA-028-8)", [("ChainHeadsJson", "N'[]'")]),
            ("a head inside an array", [("ChainHeadsJson", "N'[{\"seq\":42,\"entryHash\":\"7f3a\"}]'")]),
            ("a head as a bare number", [("ChainHeadsJson", "N'42'")]),
            ("delivered before it was generated", [("DeliveredAtUtc", "'2027-01-18T05:59:59.999'")]),
            ("a term that ends when it is delivered", [("ResponseDueAtUtc", "'2027-01-19T06:00:00'")]),
            ("superseded without the version that took its place", [("Status", "'Superseded'")]),
            ("pending and naming a successor", [("SupersededById", "NEWID()")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, TimesheetOf([("Version", "99"), .. change])))).Number
                .ShouldBe(547, why);
        }

        var itself = Guid.CreateVersion7();
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(
            ("Id", $"'{itself}'"), ("Version", "99"), ("Status", "'Superseded'"), ("SupersededById", $"'{itself}'"))))).Number
            .ShouldBe(547, "superseded by itself");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(
            ("Version", "99"), ("ContentJson", $"0x{Convert.ToHexString(Content)}"))))).Number
            .ShouldBe(9826, "the plain bytes: what is kept is their COMPRESS");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(("Version", "1"))))).Number
            .ShouldBe(2601, "UQ_Timesheet_TenantId_EmployeeId_WeekStart_Version: a version of a week once");
        (await AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(("Version", "1"), ("WeekStart", "'2027-01-18'")))).ShouldBe(1, "control: version 1 of another week");

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.Timesheet;")).ShouldBe(version + 1, "only the shapes of the core were written");
        (await ScalarAsync(connection, $"SELECT COUNT(*) FROM att.Timesheet WHERE DECOMPRESS(ContentJson) = 0x{Convert.ToHexString(Content)};"))
            .ShouldBe(version + 1, "DECOMPRESS gives back the bytes hashed");
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'att.Timesheet');")).ShouldBe(
            ["CK_Timesheet_Status", "CK_Timesheet_Version", "CK_Timesheet_ContentJson", "CK_Timesheet_ChainHeadsJson", "CK_Timesheet_Times", "CK_Timesheet_Superseded"],
            ignoreOrder: true);
        (await NamesAsync(connection, """
            SELECT name COLLATE DATABASE_DEFAULT + N' ' + type_desc COLLATE DATABASE_DEFAULT + N' unique=' + CAST(is_unique AS nvarchar(1))
                + ISNULL(N' ' + filter_definition COLLATE DATABASE_DEFAULT, N'')
            FROM sys.indexes WHERE object_id = OBJECT_ID(N'att.Timesheet') AND name IS NOT NULL;
            """)).ShouldBe(
            [
                "PK_Timesheet NONCLUSTERED unique=1",
                "UQ_Timesheet_TenantId_Id NONCLUSTERED unique=1",
                "UQ_Timesheet_TenantId_EmployeeId_WeekStart_Version CLUSTERED unique=1",
                "IX_Timesheet_TenantId_ResponseDueAtUtc NONCLUSTERED unique=0 ([Status]='Pending')",
            ],
            ignoreOrder: true,
            "06 §1.4: clustered by its tenant first; the key the answers and the cases point to; the pending versions for the job of the term");
        await ShouldHaveItsTriggerAndClassAsync(
            connection, "att.Timesheet", typeof(TimesheetRecord), "TR_Timesheet_ContentImmutable", TableClass.ContentImmutable,
            "Status", "SupersededById", "UpdatedAtUtc", "UpdatedByUserId");
    }

    [Fact]
    public async Task D14_the_answer_table_takes_the_answers_of_the_worker_and_the_NoResponse_of_the_system_once_per_version_and_refuses_an_acceptance_by_silence()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var ofTenantB = await AddTimesheetOfTenantBAsync(database);

        var version = 0;
        foreach (var (actorKind, response) in TimesheetChecks.AnswerRows)
        {
            var timesheet = await AddTimesheetAsync(connection, ++version);
            (await AppendOnlyTests.ExecuteAsync(connection, AnswerOf(timesheet, Answer(actorKind, response)))).ShouldBe(1, $"{actorKind} {response}");
        }

        var answered = await AddTimesheetAsync(connection, ++version);
        (await AppendOnlyTests.ExecuteAsync(connection, AnswerOf(answered, ("NoteId", "NEWID()"), ("DeviceId", "NEWID()"),
            ("IpCommitment", $"0x{Convert.ToHexString(SHA256.HashData("203.0.113.7"u8))}")))).ShouldBe(1, "with its note, its device and its network");

        // A check constraint (547) or a foreign key (547) refuses anything else.
        var open = await AddTimesheetAsync(connection, ++version);
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("D14: the system acknowledges", Answer("System", TimesheetResponse.Acknowledged)),
            ("D14: the system objects", Answer("System", TimesheetResponse.Objected)),
            ("the worker writes the NoResponse of the system", Answer("User", TimesheetResponse.NoResponse)),
            ("the system acts for a user", [.. Answer("System", TimesheetResponse.NoResponse), ("ActorUserId", $"'{Worker}'")]),
            ("the worker without their user", [("ActorUserId", "NULL")]),
            ("on behalf of the worker: nobody answers for them", [("OnBehalfOfUserId", $"'{Hr}'")]),
            ("an actor outside the vocabulary: never a kiosk", [("ActorKind", "'Kiosk'")]),
            ("another case", [("ActorKind", "'user'")]),
            ("an answer outside 06", [("Response", "'Accepted'")]),
            ("an objection without its dates", [("Response", "'Objected'")]),
            ("an acknowledgement with dates", [("ObjectedDatesJson", "N'[\"2027-01-11\"]'")]),
            ("dates that are not JSON", [("Response", "'Objected'"), ("ObjectedDatesJson", "N'2027-01-11'")]),
            ("an objection without any day: UX-024 asks for at least one", [("Response", "'Objected'"), ("ObjectedDatesJson", "N'[]'")]),
            ("the dates of an objection outside an array", [("Response", "'Objected'"), ("ObjectedDatesJson", "N'{\"date\":\"2027-01-11\"}'")]),
            ("seq 0 of the chain", [("LedgerSeq", "0")]),
            ("a version that does not exist", [("TimesheetId", "NEWID()")]),
            ("a version of another tenant: the foreign key carries the tenant, as row-level security does not check it", [("TimesheetId", $"'{ofTenantB}'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, AnswerOf(open, change)))).Number.ShouldBe(547, why);
        }

        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, AnswerOf(answered, Answer("System", TimesheetResponse.NoResponse)))))
            .Number.ShouldBe(2601, "UQ_TimesheetAcknowledgement_TenantId_TimesheetId: a version is answered once (RN-188)");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetAcknowledgement;")).ShouldBe(TimesheetChecks.AnswerRows.Count + 1);

        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'att.TimesheetAcknowledgement');")).ShouldBe(
            [
                "CK_TimesheetAcknowledgement_Response", "CK_TimesheetAcknowledgement_ActorKind", "CK_TimesheetAcknowledgement_Actor",
                "CK_TimesheetAcknowledgement_Objection", "CK_TimesheetAcknowledgement_ObjectedDatesJson", "CK_TimesheetAcknowledgement_LedgerSeq",
            ],
            ignoreOrder: true);
        await ShouldPointToItsVersionAsync(connection, "att.TimesheetAcknowledgement", "FK_TimesheetAcknowledgement_Timesheet");
        await ShouldHaveItsTriggerAndClassAsync(
            connection, "att.TimesheetAcknowledgement", typeof(TimesheetAcknowledgementRecord), "TR_TimesheetAcknowledgement_AppendOnly", TableClass.AppendOnly);
    }

    [Fact]
    public async Task D29_the_case_opens_without_anyone_names_who_took_it_closes_with_when_and_how_and_is_one_per_version()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var ofTenantB = await AddTimesheetOfTenantBAsync(database);

        (string Why, (string Column, string Value)[] Change)[] accepted =
        [
            ("open", []),
            ("taken", [("Status", "'InProgress'"), ("AssignedToUserId", $"'{Hr}'")]),
            .. Enum.GetNames<TimesheetCaseResolution>().Select(code => (
                $"resolved: {code}",
                new[] { ("Status", "'Resolved'"), ("AssignedToUserId", $"'{Hr}'"), ("ResolvedAtUtc", "SYSUTCDATETIME()"), ("ResolutionCode", $"'{code}'") })),
        ];
        var version = 0;
        foreach (var (why, change) in accepted)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, CaseOf(await AddTimesheetAsync(connection, ++version), change))).ShouldBe(1, why);
        }

        var open = await AddTimesheetAsync(connection, ++version);
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a status outside 06", [("Status", "'Closed'")]),
            ("another case", [("Status", "'open'")]),
            ("an open case with somebody", [("AssignedToUserId", $"'{Hr}'")]),
            ("a case in progress without anyone", [("Status", "'InProgress'")]),
            ("resolved without a code", [("Status", "'Resolved'"), ("AssignedToUserId", $"'{Hr}'"), ("ResolvedAtUtc", "SYSUTCDATETIME()")]),
            ("resolved without when", [("Status", "'Resolved'"), ("AssignedToUserId", $"'{Hr}'"), ("ResolutionCode", "'NoChangeNeeded'")]),
            ("resolved without anyone", [("Status", "'Resolved'"), ("ResolvedAtUtc", "SYSUTCDATETIME()"), ("ResolutionCode", "'NoChangeNeeded'")]),
            ("a code before it is resolved", [("Status", "'InProgress'"), ("AssignedToUserId", $"'{Hr}'"), ("ResolutionCode", "'NoChangeNeeded'")]),
            ("a code outside 06", [("Status", "'Resolved'"), ("AssignedToUserId", $"'{Hr}'"), ("ResolvedAtUtc", "SYSUTCDATETIME()"), ("ResolutionCode", "'Withdrawn'")]),
            ("dates that are not JSON", [("ObjectedDatesJson", "N'2027-01-11'")]),
            ("a case without any day", [("ObjectedDatesJson", "N'[]'")]),
            ("the dates of a case outside an array", [("ObjectedDatesJson", "N'{\"date\":\"2027-01-11\"}'")]),
            ("a version that does not exist", [("TimesheetId", "NEWID()")]),
            ("a version of another tenant", [("TimesheetId", $"'{ofTenantB}'")]),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CaseOf(open, change)))).Number.ShouldBe(547, why);
        }

        (await AppendOnlyTests.ExecuteAsync(connection, CaseOf(open))).ShouldBe(1, "control");
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CaseOf(open)))).Number
            .ShouldBe(2601, "UQ_TimesheetObjectionCase_TenantId_TimesheetId: an objection opens one case (D29)");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCase;")).ShouldBe(accepted.Length + 1);

        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'att.TimesheetObjectionCase');")).ShouldBe(
            [
                "CK_TimesheetObjectionCase_Status", "CK_TimesheetObjectionCase_ResolutionCode", "CK_TimesheetObjectionCase_Resolution",
                "CK_TimesheetObjectionCase_Assigned", "CK_TimesheetObjectionCase_ObjectedDatesJson",
            ],
            ignoreOrder: true);
        await ShouldPointToItsVersionAsync(
            connection, "att.TimesheetObjectionCase", "FK_TimesheetObjectionCase_Timesheet", "UQ_TimesheetObjectionCase_TenantId_EmployeeId_Id NONCLUSTERED unique=1");
        await ShouldHaveItsTriggerAndClassAsync(
            connection, "att.TimesheetObjectionCase", typeof(TimesheetObjectionCaseRecord), "TR_TimesheetObjectionCase_ContentImmutable",
            TableClass.ContentImmutable, "Status", "AssignedToUserId", "ResolvedAtUtc", "ResolutionCode", "UpdatedAtUtc", "UpdatedByUserId");
        TableClassification.Embedded.Rules["att.TimesheetObjectionCase"].SetOnceColumns.ShouldBe(
            ["ReferenceScanCompletedAtUtc"], "06: the end of the scan of references is written once, by a job (ADR-IMP-014 point 7.6)");
    }

    [Fact]
    public async Task SEC_005_the_application_roles_append_an_answer_and_change_only_the_status_of_a_version_and_of_its_case_and_the_triggers_stop_even_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var version = 0;
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                var timesheet = await AddTimesheetAsync(connection, ++version);
                var successor = await AddTimesheetAsync(connection, ++version);
                (await AppendOnlyTests.ExecuteAsync(connection, AnswerOf(timesheet, ("Response", "'Objected'"), ("ObjectedDatesJson", "N'[\"2027-01-11\"]'"))))
                    .ShouldBe(1, $"control: {role} appends an answer");
                (await AppendOnlyTests.ExecuteAsync(connection, CaseOf(timesheet))).ShouldBe(1, $"control: {role} opens the case");

                // The life of a version and of its case: the answer moves its status and a new version supersedes it; HR takes the case and resolves it.
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE att.Timesheet SET Status = 'Objected', UpdatedAtUtc = SYSUTCDATETIME(), UpdatedByUserId = '{Worker}' WHERE Id = '{timesheet}';
                    """)).ShouldBe(1, $"control: {role} records the answer in the version");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.Timesheet SET Status = 'Superseded', SupersededById = '{successor}' WHERE Id = '{timesheet}';"))
                    .ShouldBe(1, $"control: {role} supersedes it");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE att.TimesheetObjectionCase SET Status = 'InProgress', AssignedToUserId = '{Hr}', UpdatedAtUtc = SYSUTCDATETIME(), UpdatedByUserId = '{Hr}'
                    WHERE TimesheetId = '{timesheet}';
                    """)).ShouldBe(1, $"control: {role} assigns the case");
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE att.TimesheetObjectionCase SET Status = 'Resolved', ResolvedAtUtc = SYSUTCDATETIME(), ResolutionCode = 'NoChangeNeeded'
                    WHERE TimesheetId = '{timesheet}';
                    """)).ShouldBe(1, $"control: {role} resolves it");

                foreach (var column in new[]
                {
                    "Id", "TenantId", "EmployeeId", "WeekStart", "Version", "ContentJson", "ContentSha256", "ChainHeadsJson", "GeneratedAtUtc", "DeliveredAtUtc",
                    "ResponseDueAtUtc", "CreatedAtUtc", "CreatedByUserId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.Timesheet SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: what a version shows is not a column the application may update: {column}");
                }

                foreach (var column in new[] { "Id", "TenantId", "TimesheetId", "EmployeeId", "WeekStart", "ObjectedDatesJson", "CreatedAtUtc", "CreatedByUserId" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.TimesheetObjectionCase SET {column} = {column};")))
                        .Number.ShouldBe(230, $"{role}: what the objection asked is not a column the application may update: {column}");
                }

                foreach (var statement in new[]
                {
                    "DELETE FROM att.Timesheet;", "DELETE FROM att.TimesheetObjectionCase;", "UPDATE att.TimesheetAcknowledgement SET NoteId = NULL;",
                    "DELETE FROM att.TimesheetAcknowledgement;",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, $"{role}: {statement}");
                }
            }
        }

        // The owner of the database has every permission: the triggers keep what was shown and what was answered.
        foreach (var statement in new[] { "UPDATE att.Timesheet SET ChainHeadsJson = N'{}';", "UPDATE att.TimesheetObjectionCase SET ObjectedDatesJson = N'[\"2027-01-12\"]';" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(51001, statement);
        }

        foreach (var statement in new[] { "UPDATE att.TimesheetAcknowledgement SET Response = 'Acknowledged';", "DELETE FROM att.TimesheetAcknowledgement;" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(51000, statement);
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetAcknowledgement WHERE Response = 'Objected';")).ShouldBe(2, "both answers as they were written");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.Timesheet WHERE Status = 'Superseded' AND ChainHeadsJson LIKE N'{\"seq\"%';")).ShouldBe(2);
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCase WHERE Status = 'Resolved' AND ObjectedDatesJson = N'[\"2027-01-11\"]';"))
            .ShouldBe(2);
    }

    [Fact]
    public async Task ADR_IMP_014_the_end_of_the_scan_of_references_is_written_once_and_the_trigger_refuses_another_value_or_null_even_to_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, "test_api", "jornada_app_role");
        var timesheet = await AddTimesheetAsync(connection, 1);
        (await AppendOnlyTests.ExecuteAsync(connection, CaseOf(timesheet))).ShouldBe(1);
        var where = $"WHERE TimesheetId = '{timesheet}'";
        (await ScalarAsync(connection, $"SELECT COUNT(*) FROM att.TimesheetObjectionCase {where} AND ReferenceScanCompletedAtUtc IS NULL;"))
            .ShouldBe(1, "a case opens unscanned: nothing in this part writes the column (8192799434)");

        await using (DatabasePermissionsTests.ImpersonateAsync(connection, "test_api"))
        {
            // The application keeps its GRANT UPDATE on the column: the job writes it while it is null, and writing the same value again changes nothing.
            (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.TimesheetObjectionCase SET ReferenceScanCompletedAtUtc = '2027-01-18T10:00:00' {where};"))
                .ShouldBe(1, "control: from null to a value");
            (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.TimesheetObjectionCase SET ReferenceScanCompletedAtUtc = '2027-01-18T10:00:00' {where};"))
                .ShouldBe(1, "the same value is not a change");
            (await AppendOnlyTests.ExecuteAsync(connection, $"""
                UPDATE att.TimesheetObjectionCase SET Status = 'InProgress', AssignedToUserId = '{Hr}', UpdatedAtUtc = SYSUTCDATETIME(), UpdatedByUserId = '{Hr}' {where};
                """)).ShouldBe(1, "control: the status of a scanned case still changes");

            foreach (var value in new[] { "'2027-01-18T11:00:00'", "NULL" })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                    connection, $"UPDATE att.TimesheetObjectionCase SET ReferenceScanCompletedAtUtc = {value} {where};"))).Number
                    .ShouldBe(51002, $"the application cannot write it a second time: {value}");
            }
        }

        // The owner of the database has every permission: the trigger still keeps the first value, also when one row of several changes.
        var other = await AddTimesheetAsync(connection, 2);
        (await AppendOnlyTests.ExecuteAsync(connection, CaseOf(other))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, "UPDATE att.TimesheetObjectionCase SET ReferenceScanCompletedAtUtc = '2027-01-19T09:00:00';"))).Number
            .ShouldBe(51002, "one case already scanned stops the whole statement");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCase WHERE ReferenceScanCompletedAtUtc IS NULL;"))
            .ShouldBe(1, "the statement rolled back: the other case is still unscanned");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCase WHERE ReferenceScanCompletedAtUtc = '2027-01-18T10:00:00';"))
            .ShouldBe(1, "the first value stays");
        (await AppendOnlyTests.ExecuteAsync(
            connection, $"UPDATE att.TimesheetObjectionCase SET ReferenceScanCompletedAtUtc = '2027-01-19T09:00:00' WHERE TimesheetId = '{other}';"))
            .ShouldBe(1, "control: the case still unscanned takes its value");
    }

    [Fact]
    public void ADR_IMP_014_the_generator_grants_a_column_written_once_guards_it_by_the_key_and_refuses_a_rule_that_cannot_hold()
    {
        var shape = new TableShape(["Id", "TenantId", "Status", "ScannedAtUtc", "Body", "RowVersion"], ["Id"], IsHistory: false, ["RowVersion"]);
        var catalog = new Dictionary<string, TableShape>(StringComparer.OrdinalIgnoreCase) { ["s.Case"] = shape };

        var script = PermissionScriptBuilder.Build(
            new TableClassification([new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Status"], SetOnceColumns: ["ScannedAtUtc"])]), catalog);
        script.ShouldContain("GRANT UPDATE ([Status], [ScannedAtUtc]) ON [s].[Case] TO [jornada_app_role];");
        script.ShouldContain("UPDATE([Id]) OR UPDATE([TenantId]) OR UPDATE([Body])", Case.Sensitive, "the column written once is not content");
        script.ShouldNotContain("UPDATE([ScannedAtUtc])");
        script.ShouldContain("JOIN deleted AS d ON d.[Id] = i.[Id]");
        script.ShouldContain("(d.[ScannedAtUtc] IS NOT NULL AND (i.[ScannedAtUtc] IS NULL OR i.[ScannedAtUtc] <> d.[ScannedAtUtc]))");
        PermissionScriptBuilder.Build(new TableClassification([new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Status"])]), catalog)
            .ShouldNotContain("THROW 51002", Case.Sensitive, "a table without columns written once keeps the trigger it had");

        foreach (var (rule, reason) in new[]
        {
            (new TableRule("s.Case", TableClass.Mutable, SetOnceColumns: ["ScannedAtUtc"]), "only a content-immutable table has a trigger to guard it"),
            (new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Status", "ScannedAtUtc"], SetOnceColumns: ["ScannedAtUtc"]), "both lists"),
            (new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Status"], SetOnceColumns: ["Missing"]), "a column the table does not have"),
            (new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Id", "Status"], SetOnceColumns: ["ScannedAtUtc"]), "a mutable key leaves rows unpaired"),
            (new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Status"], SetOnceColumns: ["Id"]), "the key written once"),
            (new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Status"], SetOnceColumns: ["RowVersion"]), "SQL Server changes a rowversion"),
        })
        {
            Should.Throw<InvalidOperationException>(() => PermissionScriptBuilder.Build(new TableClassification([rule]), catalog), reason);
        }

        var keyless = new Dictionary<string, TableShape>(StringComparer.OrdinalIgnoreCase) { ["s.Case"] = shape with { KeyColumns = [] } };
        Should.Throw<InvalidOperationException>(() => PermissionScriptBuilder.Build(
            new TableClassification([new TableRule("s.Case", TableClass.ContentImmutable, MutableColumns: ["Status"], SetOnceColumns: ["ScannedAtUtc"])]), keyless))
            .Message.ShouldContain("primary key");
        TableClassification.FromJson("""{ "tables": { "s.Case": { "class": "ContentImmutable", "mutableColumns": ["Status"], "setOnceColumns": ["ScannedAtUtc"] } } }""")
            .Rules["s.Case"].SetOnceColumns.ShouldBe(["ScannedAtUtc"], "table-classes.json names them setOnceColumns");
    }

    [Fact]
    public async Task SEC_002_a_version_an_answer_or_a_case_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var timesheet = await AddTimesheetAsync(connection, 1);
        (await AppendOnlyTests.ExecuteAsync(connection, AnswerOf(timesheet, ("Response", "'Objected'"), ("ObjectedDatesJson", "N'[\"2027-01-11\"]'")))).ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, CaseOf(timesheet))).ShouldBe(1, "control: A writes its version, its answer and its case");

        var unanswered = await AddTimesheetAsync(connection, 2);
        var ofTenantB = await AddTimesheetOfTenantBAsync(database);
        var foreign = ("TenantId", $"'{TestDatabase.TenantB.Value}'");
        foreach (var statement in new[] { TimesheetOf(("Version", "3"), foreign), AnswerOf(ofTenantB, foreign), CaseOf(ofTenantB, foreign) })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number
                .ShouldBe(33504, $"A does not write a row of B, even of a version of B: {statement[..40]}");
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreach (var table in new[] { "att.Timesheet", "att.TimesheetAcknowledgement", "att.TimesheetObjectionCase" })
            {
                (await ScalarAsync(other, $"SELECT COUNT(*) FROM {table} WHERE TenantId = '{TestDatabase.TenantA.Value}';")).ShouldBe(0, $"B does not see {table} of A");
            }

            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE att.Timesheet SET Status = 'NoResponse' WHERE Id = '{timesheet}';")).ShouldBe(0, "nor changes it");
            (await AppendOnlyTests.ExecuteAsync(other, $"UPDATE att.TimesheetObjectionCase SET Status = 'InProgress', AssignedToUserId = '{Hr}';")).ShouldBe(0);
            // A version of A not answered yet, so neither unique index stands before the block predicate.
            foreach (var statement in new[] { AnswerOf(unanswered), CaseOf(unanswered) })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement))).Number
                    .ShouldBe(33504, $"B does not write a row of A: {statement[..40]}");
            }
        }

        await using (var none = await database.OpenAsync())
        {
            foreach (var table in new[] { "att.Timesheet", "att.TimesheetAcknowledgement", "att.TimesheetObjectionCase" })
            {
                (await ScalarAsync(none, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: without SESSION_CONTEXT nothing is seen");
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.Timesheet WHERE Status = 'Pending';")).ShouldBe(2, "A has its two versions, as they were");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCase WHERE Status = 'Open';")).ShouldBe(1, "and its case");
    }

    [Fact]
    public async Task EF_Core_writes_a_version_compressed_in_NET_its_answer_and_its_case_for_the_tenant_of_the_scope_detects_a_stale_version_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withAttendance: true, configure: static services => services.AddTenantDbContext<AttendanceDbContext>(AttendanceModule.Schema));
        var delivered = new DateTime(2027, 1, 19, 6, 0, 0, DateTimeKind.Utc);
        var id = Guid.CreateVersion7();

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            context.Timesheets.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            context.TimesheetAcknowledgements.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive);
            context.ObjectionCases.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive);
            context.Timesheets.Add(new TimesheetRecord
            {
                Id = id,
                EmployeeId = EmployeeId.From(Worker),
                WeekStart = new DateOnly(2027, 1, 11),
                Version = 1,
                ContentJson = Compressed(Content),
                ContentSha256 = SHA256.HashData(Content),
                ChainHeadsJson = """{"seq":42,"entryHash":"7f3a"}""",
                Status = nameof(TimesheetStatus.Pending),
                GeneratedAtUtc = delivered.AddHours(-1),
                DeliveredAtUtc = delivered,
                ResponseDueAtUtc = new DateTime(2027, 1, 25, 5, 59, 59, 999, DateTimeKind.Utc),
            });
            context.TimesheetAcknowledgements.Add(new TimesheetAcknowledgementRecord
            {
                Id = Guid.CreateVersion7(),
                TimesheetId = id,
                EmployeeId = EmployeeId.From(Worker),
                Response = nameof(TimesheetResponse.Objected),
                ContentSha256 = SHA256.HashData(Content),
                ObjectedDatesJson = """["2027-01-11"]""",
                LedgerSeq = 43,
                RecordedAtUtc = delivered.AddDays(1),
                ActorUserId = UserId.From(Worker),
                ActorKind = AttendanceVocabulary.UserActor,
            });
            context.ObjectionCases.Add(new TimesheetObjectionCaseRecord
            {
                Id = Guid.CreateVersion7(),
                TimesheetId = id,
                EmployeeId = EmployeeId.From(Worker),
                WeekStart = new DateOnly(2027, 1, 11),
                ObjectedDatesJson = """["2027-01-11"]""",
                Status = nameof(TimesheetObjectionCaseStatus.Open),
            });
            await context.SaveChangesAsync(Token);
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var first = database.Services.CreateAsyncScope();
            await using var second = database.Services.CreateAsyncScope();
            var context = first.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            var stale = second.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            var version = await context.Timesheets.SingleAsync(timesheet => timesheet.Id == id, Token);
            var staleVersion = await stale.Timesheets.SingleAsync(timesheet => timesheet.Id == id, Token);

            version.Status = nameof(TimesheetStatus.Objected);
            version.UpdatedAtUtc = delivered.AddDays(1);
            await context.SaveChangesAsync(Token); // Through the trigger of its class: EF saves without OUTPUT.

            staleVersion.Status = nameof(TimesheetStatus.NoResponse);
            await Should.ThrowAsync<DbUpdateConcurrencyException>(() => stale.SaveChangesAsync(Token)); // The answer and the term: the first wins.
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            var stored = await context.Timesheets.SingleAsync(timesheet => timesheet.Id == id, Token);
            (stored.TenantId, stored.Status, stored.RowVersion.Length).ShouldBe((TestDatabase.TenantA, nameof(TimesheetStatus.Objected), 8));
            SHA256.HashData(Decompressed(stored.ContentJson)).ShouldBe(stored.ContentSha256, "what is kept is what was hashed");
            (await context.TimesheetAcknowledgements.SingleAsync(Token)).LedgerSeq.ShouldBe(43);
            (await context.ObjectionCases.SingleAsync(Token)).Status.ShouldBe(nameof(TimesheetObjectionCaseStatus.Open));
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            (await context.Timesheets.CountAsync(Token)).ShouldBe(0, "B does not read the versions of A");
            (await context.TimesheetAcknowledgements.CountAsync(Token)).ShouldBe(0, "nor their answers");
            (await context.ObjectionCases.CountAsync(Token)).ShouldBe(0, "nor their cases");
        }
    }

    // The answer of an actor: the worker with their user, the system for none; an objection with its dates.
    private static (string Column, string Value)[] Answer(string actorKind, TimesheetResponse response) =>
    [
        ("Response", $"'{response}'"),
        ("ActorKind", $"'{actorKind}'"),
        ("ActorUserId", actorKind == AttendanceVocabulary.SystemActor ? "NULL" : $"'{Worker}'"),
        ("ObjectedDatesJson", response == TimesheetResponse.Objected ? "N'[\"2027-01-11\"]'" : "NULL"),
    ];

    private static byte[] Compressed(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
        {
            gzip.Write(bytes);
        }

        return output.ToArray();
    }

    private static byte[] Decompressed(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress))
        {
            gzip.CopyTo(output);
        }

        return output.ToArray();
    }

    private static async Task<Guid> AddTimesheetAsync(SqlConnection connection, int version)
    {
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(("Id", $"'{id}'"), ("Version", $"{version}")))).ShouldBe(1);
        return id;
    }

    private static async Task<Guid> AddTimesheetOfTenantBAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(TestDatabase.TenantB);
        var id = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, TimesheetOf(("Id", $"'{id}'"), ("TenantId", $"'{TestDatabase.TenantB.Value}'")))).ShouldBe(1);
        return id;
    }

    /// <summary>
    /// An insert of version 1 of the week of 11 January 2027 of tenant A (from <c>@tenant</c>), pending, delivered on Tuesday 19 at 00:00 in Mexico City
    /// and due on Sunday 24 at 23:59:59.999, changed by <paramref name="overrides"/>.
    /// </summary>
    private static string TimesheetOf(params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["EmployeeId"] = $"'{Worker}'",
            ["WeekStart"] = "'2027-01-11'",
            ["Version"] = "1",
            ["ContentJson"] = $"COMPRESS(0x{Convert.ToHexString(Content)})",
            ["ContentSha256"] = ContentHash,
            ["ChainHeadsJson"] = "N'{\"seq\":42,\"entryHash\":\"7f3a\"}'",
            ["Status"] = "'Pending'",
            ["GeneratedAtUtc"] = "'2027-01-18T06:00:00'",
            ["DeliveredAtUtc"] = "'2027-01-19T06:00:00'",
            ["ResponseDueAtUtc"] = "'2027-01-25T05:59:59.999'",
            ["SupersededById"] = "NULL",
        };
        return Insert("att.Timesheet", values, overrides);
    }

    /// <summary>An insert of the acknowledgement by the worker of <paramref name="timesheet"/> of tenant A, changed by <paramref name="overrides"/>.</summary>
    private static string AnswerOf(Guid timesheet, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["TimesheetId"] = $"'{timesheet}'",
            ["EmployeeId"] = $"'{Worker}'",
            ["Response"] = "'Acknowledged'",
            ["ContentSha256"] = ContentHash,
            ["ObjectedDatesJson"] = "NULL",
            ["NoteId"] = "NULL",
            ["DeviceId"] = "NULL",
            ["IpCommitment"] = "NULL",
            ["LedgerSeq"] = "43",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorUserId"] = $"'{Worker}'",
            ["ActorKind"] = "'User'",
            ["OnBehalfOfUserId"] = "NULL",
        };
        return Insert("att.TimesheetAcknowledgement", values, overrides);
    }

    /// <summary>An insert of the open case of an objection of one day to <paramref name="timesheet"/> of tenant A, changed by <paramref name="overrides"/>.</summary>
    private static string CaseOf(Guid timesheet, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["TimesheetId"] = $"'{timesheet}'",
            ["EmployeeId"] = $"'{Worker}'",
            ["WeekStart"] = "'2027-01-11'",
            ["ObjectedDatesJson"] = "N'[\"2027-01-11\"]'",
            ["Status"] = "'Open'",
            ["AssignedToUserId"] = "NULL",
            ["ResolvedAtUtc"] = "NULL",
            ["ResolutionCode"] = "NULL",
        };
        return Insert("att.TimesheetObjectionCase", values, overrides);
    }

    private static string Insert(string table, Dictionary<string, string> values, (string Column, string Value)[] overrides)
    {
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO {table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // The foreign key to the version of the same tenant (UQ_Timesheet_TenantId_Id), and the one clustered unique index by tenant and version, beside the
    // other indexes given (the key of a case by tenant, worker and id that its operations and links reference, part 28f-2a-2).
    private static async Task ShouldPointToItsVersionAsync(SqlConnection connection, string table, string foreignKey, params string[] others)
    {
        (await NamesAsync(connection, $"""
            SELECT COL_NAME(parent_object_id, parent_column_id) + N'->' + COL_NAME(referenced_object_id, referenced_column_id)
            FROM sys.foreign_key_columns WHERE parent_object_id = OBJECT_ID(N'{table}') ORDER BY constraint_column_id;
            """)).ShouldBe(["TenantId->TenantId", "TimesheetId->Id"], $"{table}: the version of the same tenant");
        (await NamesAsync(connection, $"SELECT name FROM sys.foreign_keys WHERE parent_object_id = OBJECT_ID(N'{table}');")).ShouldBe([foreignKey]);
        var name = table["att.".Length..];
        (await NamesAsync(connection, $"""
            SELECT name COLLATE DATABASE_DEFAULT + N' ' + type_desc COLLATE DATABASE_DEFAULT + N' unique=' + CAST(is_unique AS nvarchar(1))
            FROM sys.indexes WHERE object_id = OBJECT_ID(N'{table}') AND name IS NOT NULL;
            """)).ShouldBe([$"PK_{name} NONCLUSTERED unique=1", $"UQ_{name}_TenantId_TimesheetId CLUSTERED unique=1", .. others], ignoreOrder: true);
    }

    // The trigger of its class is the one its EF configuration declares (so EF saves without OUTPUT), and the class the product deploys is the tests'.
    private static async Task ShouldHaveItsTriggerAndClassAsync(
        SqlConnection connection, string table, Type record, string trigger, TableClass @class, params string[] mutableColumns)
    {
        using var design = new AttendanceDesignTimeFactory().CreateDbContext([]);
        var declared = design.Model.FindEntityType(record).ShouldNotBeNull().GetDeclaredTriggers().Select(static declared => declared.GetDatabaseName()!).ToList();
        (await NamesAsync(connection, $"SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'{table}') AND is_disabled = 0;")).ShouldBe(declared, table);
        declared.ShouldBe([trigger]);

        var deployed = TableClassification.Embedded.Rules[table];
        (deployed.Class, deployed.RetentionDelete).ShouldBe((@class, false), $"{table}: the class the product deploys");
        (deployed.MutableColumns ?? []).ShouldBe(mutableColumns, $"{table}: what the application may update");
        var tested = TestDatabase.Classification.Rules[table];
        (tested.Class, tested.RetentionDelete).ShouldBe((deployed.Class, deployed.RetentionDelete), $"{table}: the tests build the database with the class of the product");
        (tested.MutableColumns ?? []).ShouldBe(deployed.MutableColumns ?? []);
        (tested.SetOnceColumns ?? []).ShouldBe(deployed.SetOnceColumns ?? [], $"{table}: the tests build the database with the columns written once of the product");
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
