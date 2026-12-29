using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Attendance;
using Jornada.Modules.Attendance.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The operations and the links of a case of objection (BLK-F1-028 part 28f-2a-2; ADR-IMP-014 step 6 and point 7; 06 ENT-TimesheetObjectionCaseOperation,
/// ENT-TimesheetObjectionCaseLink): the checks of 06 refuse any other shape, whoever writes it, each by its name; one operation per case and key, one link or
/// review per case and correction, one per case and earlier case, one originating case per correction; the case, the earlier case, the source case and the
/// operation of an origin are of the same tenant and worker (and case); the operation is content-immutable with the end of its propagation written once,
/// the link append-only (TST-046); both of their tenant only (TST-049). Nothing of the product writes them yet.
/// </summary>
public sealed class TimesheetCaseOperationSchemaTests(SqlServerFixture sql)
{
    private static readonly Guid Worker = Guid.Parse("019a2800-0000-7000-8000-00000000002a");

    private static readonly Guid Colleague = Guid.Parse("019a2800-0000-7000-8000-00000000002c");

    private static readonly Guid Hr = Guid.Parse("019a2800-0000-7000-8000-00000000002b");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ADR_IMP_014_an_operation_keeps_the_outcome_of_06_once_per_case_and_key_on_a_case_of_its_tenant_and_worker()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        var objectionCase = await CaseAsync(database, TestDatabase.TenantA, Worker, 1);
        var other = await CaseAsync(database, TestDatabase.TenantA, Worker, 2);
        var ofColleague = await CaseAsync(database, TestDatabase.TenantA, Colleague, 1);
        var inB = await CaseAsync(database, TestDatabase.TenantB, Worker, 1);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);

        // Anything outside 06 is refused (547) by the constraint that names the rule broken, before any row is in place.
        const string Correction = "CK_TimesheetObjectionCaseOperation_Correction";
        const string Propagated = "CK_TimesheetObjectionCaseOperation_Propagated";
        var refused = new (string Why, string Constraint, (string Column, string Value)[] Change)[]
        {
            ("a status outside 06", "CK_TimesheetObjectionCaseOperation_Status", [("Status", "'Cancelled'")]),
            ("confirmed without its correction", Correction, [("Status", "'Confirmed'")]),
            ("a correction before it is confirmed", Correction, [("CorrectionId", "NEWID()")]),
            ("rejected without the code of the port", "CK_TimesheetObjectionCaseOperation_OutcomeCode", [("Status", "'Rejected'")]),
            ("propagated while pending", Propagated, [("ReferencePropagatedAtUtc", "SYSUTCDATETIME()")]),
            ("propagated once rejected", Propagated, [("Status", "'Rejected'"), ("OutcomeCode", "'CorrectionAlreadyOpen'"), ("ReferencePropagatedAtUtc", "SYSUTCDATETIME()")]),
            ("a proposal that is not a JSON object", "CK_TimesheetObjectionCaseOperation_RequestJson", [("RequestJson", "N'[]'")]),
            ("a case that does not exist", "FK_TimesheetObjectionCaseOperation_Case", [("CaseId", "NEWID()")]),
            ("the case of another worker", "FK_TimesheetObjectionCaseOperation_Case", [("CaseId", $"'{ofColleague}'")]),
            ("a case of another tenant", "FK_TimesheetObjectionCaseOperation_Case", [("CaseId", $"'{inB}'")]),
        };
        foreach (var (why, constraint, change) in refused)
        {
            var error = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, OperationOf(objectionCase, change)));
            error.Number.ShouldBe(547, why);
            error.Message.ShouldContain(constraint, Case.Sensitive, why);
        }

        var accepted = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("admitted", []),
            ("without a definite answer", [("Status", "'Uncertain'")]),
            ("confirmed with its correction", [("Status", "'Confirmed'"), ("CorrectionId", "NEWID()"), ("CompletedAtUtc", "SYSUTCDATETIME()")]),
            ("and propagated", [("Status", "'Confirmed'"), ("CorrectionId", "NEWID()"), ("ReferencePropagatedAtUtc", "SYSUTCDATETIME()")]),
            ("rejected with its code", [("Status", "'Rejected'"), ("OutcomeCode", "'CorrectionAlreadyOpen'"), ("CompletedAtUtc", "SYSUTCDATETIME()")]),
        };
        foreach (var (why, change) in accepted)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, OperationOf(objectionCase, change))).ShouldBe(1, why);
        }

        // One operation per case and key of idempotency: a retry finds it. The same key on another case is another operation.
        var key = ("IdempotencyKeySha256", $"0x{new string('7', 64)}");
        (await AppendOnlyTests.ExecuteAsync(connection, OperationOf(objectionCase, key))).ShouldBe(1);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, OperationOf(objectionCase, key)))).Number
            .ShouldBe(2601, "UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_IdempotencyKeySha256");
        (await AppendOnlyTests.ExecuteAsync(connection, OperationOf(other, key))).ShouldBe(1, "the same key on another case");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCaseOperation;")).ShouldBe(accepted.Length + 2);

        (await NamesAsync(connection, Checks("att.TimesheetObjectionCaseOperation"))).ShouldBe(
            [
                "CK_TimesheetObjectionCaseOperation_Correction trusted=1", "CK_TimesheetObjectionCaseOperation_OutcomeCode trusted=1",
                "CK_TimesheetObjectionCaseOperation_Propagated trusted=1", "CK_TimesheetObjectionCaseOperation_RequestJson trusted=1",
                "CK_TimesheetObjectionCaseOperation_Status trusted=1",
            ],
            ignoreOrder: true);
        (await NamesAsync(connection, Indexes("att.TimesheetObjectionCaseOperation"))).ShouldBe(
            [
                "PK_TimesheetObjectionCaseOperation NONCLUSTERED unique=1 - (Id)",
                "UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_IdempotencyKeySha256 CLUSTERED unique=1 - (TenantId, CaseId, IdempotencyKeySha256)",
                "UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_Id NONCLUSTERED unique=1 - (TenantId, CaseId, Id)",
                "UQ_TimesheetObjectionCaseOperation_TenantId_CaseId_Id_CorrectionId_WorkdayDate NONCLUSTERED unique=1 - (TenantId, CaseId, Id, CorrectionId, WorkdayDate)",
                "IX_TimesheetObjectionCaseOperation_Unsettled NONCLUSTERED unique=0 ([Status]='Pending' OR [Status]='Uncertain') (TenantId, CaseId)",
                "IX_TimesheetObjectionCaseOperation_Unpropagated NONCLUSTERED unique=0 ([Status]='Confirmed' AND [ReferencePropagatedAtUtc] IS NULL) (TenantId, CaseId)",
                "IX_TimesheetObjectionCaseOperation_TenantId_EmployeeId_CaseId NONCLUSTERED unique=0 - (TenantId, EmployeeId, CaseId)",
            ],
            ignoreOrder: true,
            "06: the two filtered indexes of the close (a filtered index admits no OR across them); the target of the foreign key of an Origin, without a filter");
        (await NamesAsync(connection, ForeignKeys("att.TimesheetObjectionCaseOperation"))).ShouldBe(
            ["FK_TimesheetObjectionCaseOperation_Case trusted=1 (TenantId, EmployeeId, CaseId) -> att.TimesheetObjectionCase (TenantId, EmployeeId, Id)"]);
    }

    [Fact]
    public async Task ADR_IMP_014_a_link_has_the_shape_of_its_kind_once_per_case_and_correction_and_one_origin_per_correction()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        var prior = await CaseAsync(database, TestDatabase.TenantA, Worker, 1);
        var current = await CaseAsync(database, TestDatabase.TenantA, Worker, 2);
        var later = await CaseAsync(database, TestDatabase.TenantA, Worker, 3);
        var ofColleague = await CaseAsync(database, TestDatabase.TenantA, Colleague, 1);
        var inB = await CaseAsync(database, TestDatabase.TenantB, Worker, 1);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var correction = Guid.CreateVersion7();

        // Review 8200156070: an Origin names a Confirmed operation of its case with its very correction and workday (2027-01-12, as Origin writes it). The
        // operations each refused Origin points to break only FK_TimesheetObjectionCaseLink_Operation: pending (no correction), rejected, confirmed with
        // another correction.
        var (priorOperation, currentConfirmed, laterOperation) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var (currentPending, currentRejected, currentOther) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        foreach (var (objectionCase, id, change) in new (Guid Case, Guid Id, (string Column, string Value)[] Change)[]
        {
            (prior, priorOperation, Confirmed(correction)),
            (current, currentConfirmed, Confirmed(correction)),
            (later, laterOperation, Confirmed(correction)),
            (current, currentPending, []),
            (current, currentRejected, [("Status", "'Rejected'"), ("OutcomeCode", "'CorrectionAlreadyOpen'")]),
            (current, currentOther, Confirmed(Guid.CreateVersion7())),
        })
        {
            (await AppendOnlyTests.ExecuteAsync(connection, OperationOf(objectionCase, [.. change, ("Id", $"'{id}'")]))).ShouldBe(1);
        }

        // Anything else is refused (547) by the constraint that names the rule broken, before any link is in place.
        const string Shape = "CK_TimesheetObjectionCaseLink_Shape";
        const string Actor = "CK_TimesheetObjectionCaseLink_Actor";
        const string Operation = "FK_TimesheetObjectionCaseLink_Operation";
        var refused = new (string Why, string Constraint, (string Column, string Value)[] Change)[]
        {
            ("a kind outside 06", "CK_TimesheetObjectionCaseLink_LinkKind", [("LinkKind", "'Duplicate'")]),
            ("a role outside 06", "CK_TimesheetObjectionCaseLink_Role", [.. Reference(correction, prior), ("Role", "'Primary'")]),
            ("a provenance outside 06", "CK_TimesheetObjectionCaseLink_Provenance", [.. Reference(correction, prior), ("Provenance", "'Manual'")]),
            ("a reason outside 06", "CK_TimesheetObjectionCaseLink_ReviewReasonCode", [.. Review(correction, prior), ("ReviewReasonCode", "'Pending'")]),
            ("an earlier case without it", Shape, [("PriorCaseId", "NULL")]),
            ("an earlier case with a correction", Shape, [("CorrectionId", "NEWID()")]),
            ("an earlier case with a role", Shape, [("Role", "'Origin'")]),
            ("a correction without its role", Shape, [.. Origin(correction, currentConfirmed), ("Role", "NULL")]),
            ("an origin without its operation", Shape, [.. Origin(correction, currentConfirmed), ("OperationId", "NULL")]),
            ("an origin without its workday", Shape, [.. Origin(correction, currentConfirmed), ("WorkdayDate", "NULL")]),
            ("an origin with a source case", Shape, [.. Origin(correction, currentConfirmed), ("SourceCaseId", $"'{prior}'")]),
            ("a reference without its provenance", Shape, [.. Reference(correction, prior), ("Provenance", "NULL")]),
            ("a reference without its source case", Shape, [.. Reference(correction, prior), ("SourceCaseId", "NULL")]),
            ("a reference with a reason", Shape, [.. Reference(correction, prior), ("ReviewReasonCode", "'WorkdayChanged'")]),
            ("a review with a role", Shape, [.. Review(correction, prior), ("Role", "'Reference'")]),
            ("a review without its reason", Shape, [.. Review(correction, prior), ("ReviewReasonCode", "NULL")]),
            ("a review without its correction", Shape, [.. Review(correction, prior), ("CorrectionId", "NULL")]),
            ("a case is not its own earlier case", "CK_TimesheetObjectionCaseLink_PriorCase", [("PriorCaseId", $"'{current}'")]),
            ("nor the source of its own reference", "CK_TimesheetObjectionCaseLink_SourceCase", Reference(correction, current)),
            ("the system with a user", Actor, [("ActorKind", "'System'"), ("ActorUserId", "NEWID()")]),
            ("a person without their user", Actor, [("ActorUserId", "NULL")]),
            ("never a kiosk", Actor, [("ActorKind", "'Kiosk'")]),
            ("a case that does not exist", "FK_TimesheetObjectionCaseLink_Case", [("CaseId", "NEWID()")]),
            ("the earlier case of another worker", "FK_TimesheetObjectionCaseLink_PriorCase", [("PriorCaseId", $"'{ofColleague}'")]),
            ("an earlier case of another tenant", "FK_TimesheetObjectionCaseLink_PriorCase", [("PriorCaseId", $"'{inB}'")]),
            ("a source case that does not exist", "FK_TimesheetObjectionCaseLink_SourceCase", Reference(correction, Guid.CreateVersion7())),
            ("the operation of another case", Operation, Origin(correction, priorOperation)),
            ("an operation still pending, with no correction", Operation, Origin(correction, currentPending)),
            ("a rejected operation", Operation, Origin(correction, currentRejected)),
            ("an operation confirmed with another correction", Operation, Origin(correction, currentOther)),
            ("an operation confirmed for another workday", Operation, [.. Origin(correction, currentConfirmed), ("WorkdayDate", "'2027-01-13'")]),
        };
        foreach (var (why, constraint, change) in refused)
        {
            var error = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, LinkOf(current, prior, change)));
            error.Number.ShouldBe(547, why);
            error.Message.ShouldContain(constraint, Case.Sensitive, why);
        }

        // The four shapes of 06: the earlier case, the origin in the earlier case to its Confirmed operation with the same correction and workday (written
        // by the system in a reconciliation), its reference in the new case, and a review of another correction there.
        (await AppendOnlyTests.ExecuteAsync(connection, LinkOf(current, prior))).ShouldBe(1, "PriorCase");
        (await AppendOnlyTests.ExecuteAsync(connection, LinkOf(prior, prior, [.. Origin(correction, priorOperation), ("ActorKind", "'System'"), ("ActorUserId", "NULL")])))
            .ShouldBe(1, "Origin");
        (await AppendOnlyTests.ExecuteAsync(connection, LinkOf(current, prior, Reference(correction, prior)))).ShouldBe(1, "Reference");
        var reviewed = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, LinkOf(current, prior, Review(reviewed, prior)))).ShouldBe(1, "ReferenceReview");

        var duplicates = new (string Index, Guid Case, (string Column, string Value)[] Change)[]
        {
            ("UQ_TimesheetObjectionCaseLink_TenantId_CaseId_PriorCaseId", current, []),
            ("UQ_TimesheetObjectionCaseLink_TenantId_CaseId_CorrectionId", current, Review(correction, prior)),
            ("UQ_TimesheetObjectionCaseLink_TenantId_CaseId_CorrectionId", current, Reference(reviewed, prior)),
            ("UQ_TimesheetObjectionCaseLink_Origin", later, Origin(correction, laterOperation)),
        };
        foreach (var (index, objectionCase, change) in duplicates)
        {
            var error = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, LinkOf(objectionCase, prior, change)));
            error.Number.ShouldBe(2601, index);
            error.Message.ShouldContain(index, Case.Sensitive);
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCaseLink;")).ShouldBe(4);
        (await NamesAsync(connection, Checks("att.TimesheetObjectionCaseLink"))).ShouldBe(
            [
                "CK_TimesheetObjectionCaseLink_Actor trusted=1", "CK_TimesheetObjectionCaseLink_LinkKind trusted=1", "CK_TimesheetObjectionCaseLink_PriorCase trusted=1",
                "CK_TimesheetObjectionCaseLink_Provenance trusted=1", "CK_TimesheetObjectionCaseLink_ReviewReasonCode trusted=1",
                "CK_TimesheetObjectionCaseLink_Role trusted=1", "CK_TimesheetObjectionCaseLink_Shape trusted=1", "CK_TimesheetObjectionCaseLink_SourceCase trusted=1",
            ],
            ignoreOrder: true);
        (await NamesAsync(connection, Indexes("att.TimesheetObjectionCaseLink"))).ShouldBe(
            [
                "PK_TimesheetObjectionCaseLink NONCLUSTERED unique=1 - (Id)",
                "CIX_TimesheetObjectionCaseLink CLUSTERED unique=1 - (TenantId, CaseId, RecordedAtUtc, Id)",
                "UQ_TimesheetObjectionCaseLink_TenantId_CaseId_CorrectionId NONCLUSTERED unique=1 ([CorrectionId] IS NOT NULL) (TenantId, CaseId, CorrectionId)",
                "UQ_TimesheetObjectionCaseLink_TenantId_CaseId_PriorCaseId NONCLUSTERED unique=1 ([PriorCaseId] IS NOT NULL) (TenantId, CaseId, PriorCaseId)",
                "UQ_TimesheetObjectionCaseLink_Origin NONCLUSTERED unique=1 ([Role]='Origin') (TenantId, CorrectionId)",
                "IX_TimesheetObjectionCaseLink_TenantId_EmployeeId_CaseId NONCLUSTERED unique=0 - (TenantId, EmployeeId, CaseId)",
                "IX_TimesheetObjectionCaseLink_TenantId_EmployeeId_PriorCaseId NONCLUSTERED unique=0 - (TenantId, EmployeeId, PriorCaseId)",
                "IX_TimesheetObjectionCaseLink_TenantId_EmployeeId_SourceCaseId NONCLUSTERED unique=0 - (TenantId, EmployeeId, SourceCaseId)",
            ],
            ignoreOrder: true);
        (await NamesAsync(connection, ForeignKeys("att.TimesheetObjectionCaseLink"))).ShouldBe(
            [
                "FK_TimesheetObjectionCaseLink_Case trusted=1 (TenantId, EmployeeId, CaseId) -> att.TimesheetObjectionCase (TenantId, EmployeeId, Id)",
                "FK_TimesheetObjectionCaseLink_PriorCase trusted=1 (TenantId, EmployeeId, PriorCaseId) -> att.TimesheetObjectionCase (TenantId, EmployeeId, Id)",
                "FK_TimesheetObjectionCaseLink_SourceCase trusted=1 (TenantId, EmployeeId, SourceCaseId) -> att.TimesheetObjectionCase (TenantId, EmployeeId, Id)",
                "FK_TimesheetObjectionCaseLink_Operation trusted=1 (TenantId, CaseId, OperationId, CorrectionId, WorkdayDate) -> "
                + "att.TimesheetObjectionCaseOperation (TenantId, CaseId, Id, CorrectionId, WorkdayDate)",
            ],
            ignoreOrder: true);
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_the_application_settles_an_operation_once_never_rewrites_what_it_asked_never_rewrites_a_link_and_the_triggers_stop_even_the_owner()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        var prior = await CaseAsync(database, TestDatabase.TenantA, Worker, 1);
        var current = await CaseAsync(database, TestDatabase.TenantA, Worker, 2);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                var operation = Guid.CreateVersion7();
                var where = $"WHERE Id = '{operation}'";
                (await AppendOnlyTests.ExecuteAsync(connection, OperationOf(current, ("Id", $"'{operation}'")))).ShouldBe(1, $"control: {role} admits an operation");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.TimesheetObjectionCaseOperation SET Status = 'Uncertain' {where};")).ShouldBe(1);
                (await AppendOnlyTests.ExecuteAsync(connection, $"""
                    UPDATE att.TimesheetObjectionCaseOperation SET Status = 'Confirmed', CorrectionId = NEWID(), CompletedAtUtc = SYSUTCDATETIME(),
                        UpdatedAtUtc = SYSUTCDATETIME(), UpdatedByUserId = '{Hr}' {where};
                    """)).ShouldBe(1, $"control: {role} settles it");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.TimesheetObjectionCaseOperation SET ReferencePropagatedAtUtc = '2027-01-21T09:05:00' {where};"))
                    .ShouldBe(1, "the job writes the end of the propagation while it is null");
                (await AppendOnlyTests.ExecuteAsync(connection, $"UPDATE att.TimesheetObjectionCaseOperation SET ReferencePropagatedAtUtc = '2027-01-21T09:05:00' {where};"))
                    .ShouldBe(1, "the same value is not a change");
                foreach (var value in new[] { "'2027-01-21T10:00:00'", "NULL" })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                        connection, $"UPDATE att.TimesheetObjectionCaseOperation SET ReferencePropagatedAtUtc = {value} {where};"))).Number
                        .ShouldBe(51002, $"{role}: the end of the propagation is written once: {value}");
                }

                foreach (var column in new[]
                {
                    "Id", "TenantId", "CaseId", "EmployeeId", "IdempotencyKeySha256", "RequestSha256", "RequestJson", "ReasonNoteId", "WorkdayDate", "CreatedAtUtc",
                    "CreatedByUserId",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                        connection, $"UPDATE att.TimesheetObjectionCaseOperation SET {column} = {column};"))).Number
                        .ShouldBe(230, $"{role}: what the operation asked is not a column the application may update: {column}");
                }

                (await AppendOnlyTests.ExecuteAsync(connection, LinkOf(current, prior, ("Id", $"'{operation}'")))).ShouldBe(1, $"control: {role} appends a link");
                foreach (var statement in new[]
                {
                    "DELETE FROM att.TimesheetObjectionCaseOperation;", "UPDATE att.TimesheetObjectionCaseLink SET LinkKind = 'PriorCase';",
                    "DELETE FROM att.TimesheetObjectionCaseLink;",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, $"{role}: {statement}");
                }

                // The next role writes its own earlier-case link of another case.
                (prior, current) = (current, prior);
            }
        }

        // The owner of the database has every permission: the triggers keep what was asked and what was linked.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
            connection, "UPDATE att.TimesheetObjectionCaseOperation SET RequestJson = N'{}';"))).Number.ShouldBe(51001);
        foreach (var statement in new[] { "UPDATE att.TimesheetObjectionCaseLink SET ActorKind = 'System', ActorUserId = NULL;", "DELETE FROM att.TimesheetObjectionCaseLink;" })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(51000, statement);
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCaseLink WHERE ActorKind = 'User';")).ShouldBe(2, "both links as written");
        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCaseOperation WHERE ReferencePropagatedAtUtc = '2027-01-21T09:05:00';"))
            .ShouldBe(2, "and the first end of each propagation");

        // The triggers of their classes are the ones their EF configuration declares (so EF saves without OUTPUT), and the classes the product deploys are
        // the tests'.
        using var design = new AttendanceDesignTimeFactory().CreateDbContext([]);
        foreach (var (table, record, trigger, @class) in new[]
        {
            ("att.TimesheetObjectionCaseOperation", typeof(TimesheetObjectionCaseOperationRecord), "TR_TimesheetObjectionCaseOperation_ContentImmutable", TableClass.ContentImmutable),
            ("att.TimesheetObjectionCaseLink", typeof(TimesheetObjectionCaseLinkRecord), "TR_TimesheetObjectionCaseLink_AppendOnly", TableClass.AppendOnly),
        })
        {
            var declared = design.Model.FindEntityType(record).ShouldNotBeNull().GetDeclaredTriggers().Select(static declared => declared.GetDatabaseName()!).ToList();
            (await NamesAsync(connection, $"SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'{table}') AND is_disabled = 0;")).ShouldBe(declared, table);
            declared.ShouldBe([trigger]);
            var deployed = TableClassification.Embedded.Rules[table];
            (deployed.Class, deployed.RetentionDelete).ShouldBe((@class, false), $"{table}: 06 §5.1; R-LAB never deletes it");
            var tested = TestDatabase.Classification.Rules[table];
            (tested.Class, tested.RetentionDelete).ShouldBe((deployed.Class, deployed.RetentionDelete), $"{table}: the tests build the database with the class of the product");
            (tested.MutableColumns ?? []).ShouldBe(deployed.MutableColumns ?? [], table);
            (tested.SetOnceColumns ?? []).ShouldBe(deployed.SetOnceColumns ?? [], table);
        }

        var operationRule = TableClassification.Embedded.Rules["att.TimesheetObjectionCaseOperation"];
        (operationRule.MutableColumns ?? []).ShouldBe(["Status", "CorrectionId", "OutcomeCode", "CompletedAtUtc", "UpdatedAtUtc", "UpdatedByUserId"], "06 §5.1");
        (operationRule.SetOnceColumns ?? []).ShouldBe(["ReferencePropagatedAtUtc"], "the end of the propagation is written once (PA-028-41)");
        (TableClassification.Embedded.Rules["att.TimesheetObjectionCaseLink"].MutableColumns ?? []).ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_an_operation_or_a_link_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withAttendance: true);
        var prior = await CaseAsync(database, TestDatabase.TenantA, Worker, 1);
        var current = await CaseAsync(database, TestDatabase.TenantA, Worker, 2);
        var priorInB = await CaseAsync(database, TestDatabase.TenantB, Worker, 1);
        var currentInB = await CaseAsync(database, TestDatabase.TenantB, Worker, 2);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        (await AppendOnlyTests.ExecuteAsync(connection, OperationOf(current))).ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, LinkOf(current, prior))).ShouldBe(1, "control: A writes its operation and its link");

        // Rows of B on cases of B: their foreign keys hold, so only the block predicate refuses them.
        var foreign = ("TenantId", $"'{TestDatabase.TenantB.Value}'");
        foreach (var statement in new[] { OperationOf(currentInB, foreign), LinkOf(currentInB, priorInB, foreign) })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number
                .ShouldBe(33504, $"A does not write a row of B: {statement[..48]}");
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreach (var table in Tables)
            {
                (await ScalarAsync(other, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"B does not see {table} of A");
            }

            (await AppendOnlyTests.ExecuteAsync(other, "UPDATE att.TimesheetObjectionCaseOperation SET Status = 'Uncertain';")).ShouldBe(0, "nor settles it");

            // Rows of A on cases of A with no row yet in their unique indexes, so only the block predicate stands.
            foreach (var statement in new[] { OperationOf(prior), LinkOf(prior, current) })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(other, statement))).Number
                    .ShouldBe(33504, $"B does not write a row of A: {statement[..48]}");
            }
        }

        await using (var none = await database.OpenAsync())
        {
            foreach (var table in Tables)
            {
                (await ScalarAsync(none, $"SELECT COUNT(*) FROM {table};")).ShouldBe(0, $"{table}: without SESSION_CONTEXT nothing is seen");
            }
        }

        (await ScalarAsync(connection, "SELECT COUNT(*) FROM att.TimesheetObjectionCaseOperation WHERE Status = 'Pending';")).ShouldBe(1, "A's rows, as written");
    }

    [Fact]
    public async Task EF_Core_writes_an_operation_and_its_origin_for_the_tenant_of_the_scope_through_their_triggers_and_another_tenant_does_not_read_them()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withAttendance: true, configure: static services => services.AddTenantDbContext<AttendanceDbContext>(AttendanceModule.Schema));
        var objectionCase = await CaseAsync(database, TestDatabase.TenantA, Worker, 1);
        var (operation, correction) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var admitted = new DateTime(2027, 1, 21, 9, 0, 0, 7, DateTimeKind.Utc);
        byte[] key = [.. Enumerable.Repeat((byte)0x1d, 32)];

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            context.ObjectionCaseOperations.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            context.ObjectionCaseLinks.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive);
            context.ObjectionCaseOperations.Add(new TimesheetObjectionCaseOperationRecord
            {
                Id = operation,
                CaseId = objectionCase,
                EmployeeId = EmployeeId.From(Worker),
                IdempotencyKeySha256 = key,
                RequestSha256 = [.. Enumerable.Repeat((byte)0x2e, 32)],
                RequestJson = """{"type":"Invalidate","reasonCode":"WrongPunch"}""",
                ReasonNoteId = Guid.CreateVersion7(),
                WorkdayDate = new DateOnly(2027, 1, 12),
                Status = AttendanceVocabulary.OperationPending,
                CreatedAtUtc = admitted,
                CreatedByUserId = UserId.From(Hr),
            });
            await context.SaveChangesAsync(Token);
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            var stored = await context.ObjectionCaseOperations.SingleAsync(Token);
            (stored.TenantId, stored.Status, stored.CreatedAtUtc).ShouldBe((TestDatabase.TenantA, "Pending", admitted));
            stored.IdempotencyKeySha256.ShouldBe(key);
            stored.Status = AttendanceVocabulary.OperationConfirmed;
            stored.CorrectionId = correction;
            stored.CompletedAtUtc = admitted.AddSeconds(1);

            // The confirmation first: EF does not know FK_TimesheetObjectionCaseLink_Operation (the migration writes it), so it would not order the two.
            await context.SaveChangesAsync(Token);
            context.ObjectionCaseLinks.Add(new TimesheetObjectionCaseLinkRecord
            {
                Id = Guid.CreateVersion7(),
                CaseId = objectionCase,
                EmployeeId = EmployeeId.From(Worker),
                LinkKind = AttendanceVocabulary.CorrectionLink,
                CorrectionId = correction,
                Role = AttendanceVocabulary.OriginRole,
                WorkdayDate = new DateOnly(2027, 1, 12),
                OperationId = operation,
                RecordedAtUtc = admitted.AddSeconds(1),
                ActorUserId = UserId.From(Hr),
                ActorKind = AttendanceVocabulary.UserActor,
            });
            await context.SaveChangesAsync(Token); // Through the triggers of their classes: EF saves without OUTPUT, and the row version still guards.
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            (await context.ObjectionCaseOperations.SingleAsync(Token)).CorrectionId.ShouldBe(correction);
            var origin = await context.ObjectionCaseLinks.SingleAsync(Token);
            (origin.TenantId, origin.Role, origin.OperationId, origin.CorrectionId).ShouldBe((TestDatabase.TenantA, "Origin", (Guid?)operation, (Guid?)correction));
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<AttendanceDbContext>();
            (await context.ObjectionCaseOperations.CountAsync(Token)).ShouldBe(0, "B does not read the operations of A");
            (await context.ObjectionCaseLinks.CountAsync(Token)).ShouldBe(0, "nor their links");
        }
    }

    private static readonly string[] Tables = ["att.TimesheetObjectionCaseOperation", "att.TimesheetObjectionCaseLink"];

    // A case of the worker in the tenant given, taken by HR, on a version of the week of 11 January 2027 numbered as given.
    private static async Task<Guid> CaseAsync(TestDatabase database, TenantId tenant, Guid employee, int version)
    {
        var timesheet = await TestDatabase.AddTimesheetAsync(database.ConnectionString, tenant, employee, new DateOnly(2027, 1, 11), version: version);
        var objectionCase = await TestDatabase.AddTimesheetAnswerAsync(
            database.ConnectionString, tenant, timesheet, "Objected", """["2027-01-12"]""", caseStatus: "InProgress", assignee: Hr);
        return objectionCase.ShouldNotBeNull();
    }

    // An operation confirmed with the correction given.
    private static (string Column, string Value)[] Confirmed(Guid correction) =>
        [("Status", "'Confirmed'"), ("CorrectionId", $"'{correction}'"), ("CompletedAtUtc", "SYSUTCDATETIME()")];

    // The origin of a correction, confirmed by the operation given.
    private static (string Column, string Value)[] Origin(Guid correction, Guid operation) =>
    [
        ("LinkKind", "'Correction'"), ("Role", "'Origin'"), ("PriorCaseId", "NULL"), ("CorrectionId", $"'{correction}'"), ("WorkdayDate", "'2027-01-12'"),
        ("OperationId", $"'{operation}'"),
    ];

    // A reference to a correction whose origin is in the case given, from the scan at the opening.
    private static (string Column, string Value)[] Reference(Guid correction, Guid source) =>
    [
        ("LinkKind", "'Correction'"), ("Role", "'Reference'"), ("PriorCaseId", "NULL"), ("CorrectionId", $"'{correction}'"), ("WorkdayDate", "'2027-01-12'"),
        ("SourceCaseId", $"'{source}'"), ("Provenance", "'AutoOnNewVersion'"),
    ];

    // A review for HR of a correction whose origin is in the case given, from the propagation.
    private static (string Column, string Value)[] Review(Guid correction, Guid source) =>
    [
        ("LinkKind", "'ReferenceReview'"), ("PriorCaseId", "NULL"), ("CorrectionId", $"'{correction}'"), ("WorkdayDate", "'2027-01-12'"),
        ("SourceCaseId", $"'{source}'"), ("Provenance", "'AutoOnOriginConfirmed'"), ("ReviewReasonCode", "'WorkdayChanged'"),
    ];

    /// <summary>An insert of an operation admitted on the case given of the worker in tenant A, changed by <paramref name="overrides"/>.</summary>
    private static string OperationOf(Guid objectionCase, params (string Column, string Value)[] overrides) => Insert("att.TimesheetObjectionCaseOperation", new(StringComparer.Ordinal)
    {
        ["Id"] = $"'{Guid.CreateVersion7()}'",
        ["TenantId"] = "@tenant",
        ["CaseId"] = $"'{objectionCase}'",
        ["EmployeeId"] = $"'{Worker}'",
        ["IdempotencyKeySha256"] = "CRYPT_GEN_RANDOM(32)",
        ["RequestSha256"] = "CRYPT_GEN_RANDOM(32)",
        ["RequestJson"] = "N'{\"type\":\"Invalidate\",\"reasonCode\":\"WrongPunch\"}'",
        ["ReasonNoteId"] = "NEWID()",
        ["WorkdayDate"] = "'2027-01-12'",
        ["Status"] = "'Pending'",
        ["CorrectionId"] = "NULL",
        ["OutcomeCode"] = "NULL",
        ["CompletedAtUtc"] = "NULL",
        ["ReferencePropagatedAtUtc"] = "NULL",
        ["CreatedAtUtc"] = "SYSUTCDATETIME()",
        ["CreatedByUserId"] = $"'{Hr}'",
    }, overrides);

    /// <summary>
    /// An insert of the link of the case given with its earlier case, written by HR in tenant A, changed by <paramref name="overrides"/> (the other kinds null
    /// <c>PriorCaseId</c>).
    /// </summary>
    private static string LinkOf(Guid objectionCase, Guid prior, params (string Column, string Value)[] overrides) => Insert("att.TimesheetObjectionCaseLink", new(StringComparer.Ordinal)
    {
        ["Id"] = $"'{Guid.CreateVersion7()}'",
        ["TenantId"] = "@tenant",
        ["CaseId"] = $"'{objectionCase}'",
        ["EmployeeId"] = $"'{Worker}'",
        ["LinkKind"] = "'PriorCase'",
        ["PriorCaseId"] = $"'{prior}'",
        ["CorrectionId"] = "NULL",
        ["Role"] = "NULL",
        ["WorkdayDate"] = "NULL",
        ["OperationId"] = "NULL",
        ["SourceCaseId"] = "NULL",
        ["Provenance"] = "NULL",
        ["ReviewReasonCode"] = "NULL",
        ["RecordedAtUtc"] = "SYSUTCDATETIME()",
        ["ActorUserId"] = $"'{Hr}'",
        ["ActorKind"] = "'User'",
        ["OnBehalfOfUserId"] = "NULL",
    }, overrides);

    private static string Insert(string table, Dictionary<string, string> values, (string Column, string Value)[] overrides)
    {
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO {table} ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
    }

    // Each check of the table, and whether it is validated (WITH CHECK).
    private static string Checks(string table) => $"""
        SELECT CONCAT(name COLLATE DATABASE_DEFAULT, N' trusted=', 1 - is_not_trusted) FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'{table}');
        """;

    // Each index of the table: its kind, whether unique, its filter (- without one) and its key columns.
    private static string Indexes(string table) => $"""
        SELECT CONCAT(i.name COLLATE DATABASE_DEFAULT, N' ', i.type_desc COLLATE DATABASE_DEFAULT, N' unique=', CAST(i.is_unique AS int), N' ',
            ISNULL(i.filter_definition COLLATE DATABASE_DEFAULT, N'-'), N' (',
            (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N', ') WITHIN GROUP (ORDER BY ic.key_ordinal)
             FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0), N')')
        FROM sys.indexes i WHERE i.object_id = OBJECT_ID(N'{table}') AND i.name IS NOT NULL;
        """;

    // Each foreign key of the table, whether validated, its columns and those it references.
    private static string ForeignKeys(string table) => $"""
        SELECT CONCAT(fk.name COLLATE DATABASE_DEFAULT, N' trusted=', 1 - fk.is_not_trusted, N' (',
            (SELECT STRING_AGG(COL_NAME(fkc.parent_object_id, fkc.parent_column_id) COLLATE DATABASE_DEFAULT, N', ') WITHIN GROUP (ORDER BY fkc.constraint_column_id)
             FROM sys.foreign_key_columns fkc WHERE fkc.constraint_object_id = fk.object_id), N') -> ',
            OBJECT_SCHEMA_NAME(fk.referenced_object_id) COLLATE DATABASE_DEFAULT, N'.', OBJECT_NAME(fk.referenced_object_id) COLLATE DATABASE_DEFAULT, N' (',
            (SELECT STRING_AGG(COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) COLLATE DATABASE_DEFAULT, N', ')
                WITHIN GROUP (ORDER BY fkc.constraint_column_id)
             FROM sys.foreign_key_columns fkc WHERE fkc.constraint_object_id = fk.object_id), N')')
        FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'{table}');
        """;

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
