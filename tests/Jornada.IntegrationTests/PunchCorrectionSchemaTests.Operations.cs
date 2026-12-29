using Jornada.DbMigrator;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.TimeTracking;
using Jornada.Modules.TimeTracking.Corrections;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The operation of the port of the objection on a correction and the outcome of each operation (BLK-F1-028 part 28f-2a-3; ADR-IMP-014 step 6.2; 06
/// ENT-PunchCorrection <c>ObjectionOperationId</c> and ENT-PunchCorrectionOperationOutcome): the operation only with its case and always on a correction of
/// an objection, validated (WITH CHECK); one correction and one outcome per operation and tenant; a created outcome with its correction (of its tenant, its
/// worker and its very operation, by the composite foreign key) and a rejection with its code, nothing else; the outcomes append-only (TST-046) and of their
/// tenant only (TST-049).
/// </summary>
public sealed partial class PunchCorrectionSchemaTests
{
    [Fact]
    public async Task ADR_IMP_014_a_correction_carries_its_operation_only_with_its_case_every_correction_of_an_objection_has_one_and_one_per_operation()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch, _) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var operation = Guid.CreateVersion7();

        // A correction of an objection, with its case and its operation; and others with neither (the default: of HR, withdrawn), as many as there are.
        (string Column, string Value)[] objection = [("Origin", "'Objection'"), ("ObjectionCaseId", "NEWID()"), ("ObjectionOperationId", $"'{operation}'")];
        (await AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, await NoteAsync(connection, employee), objection)))
            .ShouldBe(1, "a correction of an objection enters through the port with its operation");
        (await AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, await NoteAsync(connection, employee)))).ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, await NoteAsync(connection, employee)))).ShouldBe(1, "no operation, many times");

        // Anything else is refused by a check constraint (547), whoever writes it.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("an operation without its case", [("ObjectionOperationId", "NEWID()")]),
            ("a correction of an objection without its operation", [("Origin", "'Objection'"), ("ObjectionCaseId", "NEWID()")]),
            ("an operation of a correction of another origin", [("ObjectionCaseId", "NEWID()"), ("ObjectionOperationId", "NEWID()")]),
        };
        foreach (var (why, change) in refused)
        {
            var note = await NoteAsync(connection, employee);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, note, change)))).Number.ShouldBe(547, why);
        }

        // One correction per operation: a retry with the same id never creates another (ADR-IMP-014).
        (string Column, string Value)[] again = [("Origin", "'Objection'"), ("ObjectionCaseId", "NEWID()"), ("ObjectionOperationId", $"'{operation}'")];
        var note2 = await NoteAsync(connection, employee);
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(employee, punch, note2, again)))).Number
            .ShouldBe(2601, "UQ_PunchCorrection_ObjectionOperation");
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrection WHERE ObjectionOperationId = '{operation}';")).ShouldBe(1);
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrection WHERE EmployeeId = '{employee}' AND ObjectionOperationId IS NULL;"))
            .ShouldBe(3, "the seeded one and the two without an operation");

        // 06: the check validated (WITH CHECK), so it holds for every row; the unique index by tenant and operation, only where there is one.
        (await NamesAsync(connection, """
            SELECT CONCAT(name COLLATE DATABASE_DEFAULT, N' trusted=', 1 - is_not_trusted, N' enabled=', 1 - is_disabled) FROM sys.check_constraints
            WHERE parent_object_id = OBJECT_ID(N'[time].PunchCorrection') AND name IN (N'CK_PunchCorrection_ObjectionOperation', N'CK_PunchCorrection_Objection');
            """)).ShouldBe(["CK_PunchCorrection_Objection trusted=1 enabled=1", "CK_PunchCorrection_ObjectionOperation trusted=1 enabled=1"], ignoreOrder: true);
        (await NamesAsync(connection, """
            SELECT CONCAT(i.name COLLATE DATABASE_DEFAULT, N' ', i.type_desc COLLATE DATABASE_DEFAULT, N' unique=', CAST(i.is_unique AS int), N' ',
                i.filter_definition COLLATE DATABASE_DEFAULT, N' (',
                (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N', ') WITHIN GROUP (ORDER BY ic.key_ordinal)
                 FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0), N')')
            FROM sys.indexes i WHERE i.object_id = OBJECT_ID(N'[time].PunchCorrection') AND i.name = N'UQ_PunchCorrection_ObjectionOperation';
            """)).ShouldBe(["UQ_PunchCorrection_ObjectionOperation NONCLUSTERED unique=1 ([ObjectionOperationId] IS NOT NULL) (TenantId, ObjectionOperationId)"]);
    }

    [Fact]
    public async Task ADR_IMP_014_the_outcome_of_an_operation_is_its_correction_or_its_code_once_per_operation_and_tenant_and_refuses_any_other_shape()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch, _) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var created = Guid.CreateVersion7();
        var correction = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, created);

        // The correction created at the call of a person, the rejection by a rule of RN-160…RN-166 (a code of 07 §1.3 with no check of the catalogue), and a
        // rejection the system decided in a reconciliation.
        var taken = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("created, with its correction", Created(correction, created)),
            ("rejected, with its code", []),
            ("a code outside any catalogue of the database", [("RejectionCode", "'SomeFutureCode'")]),
            ("rejected by the system", SystemCall),
            ("at the call of a person for another", [("OnBehalfOfUserId", "NEWID()")]),
        };
        foreach (var (why, change) in taken)
        {
            (await AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, change))).ShouldBe(1, why);
        }

        // Anything else is refused by a check constraint or a foreign key (547), whoever writes it, and by the one that names the rule broken (review
        // 5088979489): the two mixed shapes point to a correction that carries their operation, so the foreign key holds and only the check can refuse them.
        var mixed = Guid.CreateVersion7();
        var mixedCorrection = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, mixed);
        const string Shape = "CK_PunchCorrectionOperationOutcome_Outcome";
        const string Actor = "CK_PunchCorrectionOperationOutcome_Actor";
        var refused = new (string Why, string Constraint, (string Column, string Value)[] Change)[]
        {
            ("created without its correction", Shape, [("Outcome", "'Created'")]),
            ("created with a code", Shape, [.. Created(mixedCorrection, mixed), ("RejectionCode", "'CorrectionAlreadyOpen'")]),
            ("rejected without its code", Shape, [("RejectionCode", "NULL")]),
            ("rejected with a correction", Shape, [("CorrectionId", $"'{mixedCorrection}'"), ("ObjectionOperationId", $"'{mixed}'")]),
            ("an outcome outside 06", Shape, [("Outcome", "'Pending'")]),
            ("a correction that does not exist", "FK_PunchCorrectionOperationOutcome_Correction", Created(Guid.CreateVersion7(), Guid.CreateVersion7())),
            ("the system with a user", Actor, [.. SystemCall, ("ActorUserId", "NEWID()")]),
            ("the system for nobody", Actor, [.. SystemCall, ("OnBehalfOfUserId", "NEWID()")]),
            ("a person always with their user", Actor, [("ActorUserId", "NULL")]),
            ("never a kiosk", Actor, [("ActorKind", "'Kiosk'")]),
        };
        foreach (var (why, constraint, change) in refused)
        {
            var error = await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, change)));
            error.Number.ShouldBe(547, why);
            error.Message.ShouldContain(constraint, Case.Sensitive, why);
        }

        // One id, one outcome (two simultaneous calls: the one that loses reads the outcome of the other), whatever the outcome; in each tenant. The
        // correction of the second outcome carries the operation, so only the unique index is in question.
        var operation = Guid.CreateVersion7();
        var later = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, operation);
        (await AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, [("ObjectionOperationId", $"'{operation}'")]))).ShouldBe(1);
        foreach (var (why, change) in new (string Why, (string Column, string Value)[] Change)[]
        {
            ("the same id again", [("ObjectionOperationId", $"'{operation}'")]),
            ("the same id with another outcome", Created(later, operation)),
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, change)))).Number
                .ShouldBe(2601, $"UQ_PunchCorrectionOperationOutcome_TenantId_ObjectionOperationId: {why}");
        }

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await AppendOnlyTests.ExecuteAsync(other, OutcomeOf(employee, [("TenantId", $"'{TestDatabase.TenantB.Value}'"), ("ObjectionOperationId", $"'{operation}'")])))
                .ShouldBe(1, "the same id in another tenant is another operation");
        }

        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome WHERE EmployeeId = '{employee}';"))
            .ShouldBe(taken.Length + 2, "the seeded one, the shapes of 06 and the first of the operation");
        (await NamesAsync(connection, "SELECT name FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'[time].PunchCorrectionOperationOutcome');"))
            .ShouldBe(["CK_PunchCorrectionOperationOutcome_Outcome", "CK_PunchCorrectionOperationOutcome_Actor"], ignoreOrder: true);
        (await NamesAsync(connection, """
            SELECT CONCAT(i.name COLLATE DATABASE_DEFAULT, N' ', i.type_desc COLLATE DATABASE_DEFAULT, N' unique=', CAST(i.is_unique AS int), N' (',
                (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N', ') WITHIN GROUP (ORDER BY ic.key_ordinal)
                 FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0), N')')
            FROM sys.indexes i WHERE i.object_id = OBJECT_ID(N'[time].PunchCorrectionOperationOutcome') AND i.name IS NOT NULL;
            """)).ShouldBe(
            [
                "PK_PunchCorrectionOperationOutcome NONCLUSTERED unique=1 (Id)",
                "UQ_PunchCorrectionOperationOutcome_TenantId_ObjectionOperationId CLUSTERED unique=1 (TenantId, ObjectionOperationId)",
            ],
            ignoreOrder: true,
            "clustered by the tenant and the operation, as 06 writes it");
        (await NamesAsync(connection, """
            SELECT CONCAT(fk.name COLLATE DATABASE_DEFAULT, N' trusted=', 1 - fk.is_not_trusted, N' (',
                (SELECT STRING_AGG(COL_NAME(fkc.parent_object_id, fkc.parent_column_id) COLLATE DATABASE_DEFAULT, N', ')
                    WITHIN GROUP (ORDER BY fkc.constraint_column_id)
                 FROM sys.foreign_key_columns fkc WHERE fkc.constraint_object_id = fk.object_id), N') -> ',
                OBJECT_SCHEMA_NAME(fk.referenced_object_id) COLLATE DATABASE_DEFAULT, N'.', OBJECT_NAME(fk.referenced_object_id) COLLATE DATABASE_DEFAULT, N' (',
                (SELECT STRING_AGG(COL_NAME(fkc.referenced_object_id, fkc.referenced_column_id) COLLATE DATABASE_DEFAULT, N', ')
                    WITHIN GROUP (ORDER BY fkc.constraint_column_id)
                 FROM sys.foreign_key_columns fkc WHERE fkc.constraint_object_id = fk.object_id), N')')
            FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'[time].PunchCorrectionOperationOutcome');
            """)).ShouldBe(
            [
                "FK_PunchCorrectionOperationOutcome_Correction trusted=1 (TenantId, EmployeeId, CorrectionId, ObjectionOperationId) -> "
                + "time.PunchCorrection (TenantId, EmployeeId, Id, ObjectionOperationId)",
            ]);
        (await NamesAsync(connection, """
            SELECT CONCAT(i.name COLLATE DATABASE_DEFAULT, N' ', i.type_desc COLLATE DATABASE_DEFAULT, N' unique=', CAST(i.is_unique AS int),
                N' filtered=', CAST(i.has_filter AS int), N' (',
                (SELECT STRING_AGG(COL_NAME(ic.object_id, ic.column_id) COLLATE DATABASE_DEFAULT, N', ') WITHIN GROUP (ORDER BY ic.key_ordinal)
                 FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0), N')')
            FROM sys.indexes i
            WHERE i.object_id = OBJECT_ID(N'[time].PunchCorrection') AND i.name = N'UQ_PunchCorrection_TenantId_EmployeeId_Id_ObjectionOperationId';
            """)).ShouldBe(
            ["UQ_PunchCorrection_TenantId_EmployeeId_Id_ObjectionOperationId NONCLUSTERED unique=1 filtered=0 (TenantId, EmployeeId, Id, ObjectionOperationId)"],
            "the target of the composite foreign key: a foreign key cannot reference a filtered index");
    }

    [Fact]
    public async Task ADR_IMP_014_a_created_outcome_names_only_a_correction_of_its_tenant_its_worker_and_its_very_operation()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch, seeded) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var (operation, colleagueOperation, other) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var correction = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, operation);
        var ofColleague = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, Guid.CreateVersion7(), punch, colleagueOperation);
        var otherOperation = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, other);

        // Of the same worker and with the same operation, in another tenant: written in its own session (its foreign keys hold without row-level security).
        var foreignOperation = Guid.CreateVersion7();
        Guid foreign;
        await using (var tenantB = await database.OpenAsync(TestDatabase.TenantB))
        {
            foreign = await ObjectionCorrectionAsync(tenantB, TestDatabase.TenantB, employee, punch, foreignOperation);
        }

        // The correction created with exactly that operation, of the same tenant and worker.
        (await AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, Created(correction, operation)))).ShouldBe(1, "its correction, with its operation");

        // Anything else is refused by the composite foreign key (547), whoever writes it; each differs from its correction in one column only, and the
        // outcome is of the worker given and of the tenant of the session.
        var refused = new (string Why, (string Column, string Value)[] Change)[]
        {
            ("a correction of another tenant, with its operation", Created(foreign, foreignOperation)),
            ("a correction of another worker, with its operation", Created(ofColleague, colleagueOperation)),
            ("a correction that carries another operation", Created(otherOperation, Guid.CreateVersion7())),
            ("a correction with no operation (not of an objection)", Created(seeded, Guid.CreateVersion7())),
            ("a second operation on a correction that already has its outcome", Created(correction, Guid.CreateVersion7())),
        };
        foreach (var (why, change) in refused)
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, change)))).Number.ShouldBe(547, why);
        }

        // A rejection names no correction: the foreign key, with a null column, is not checked.
        (await AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee))).ShouldBe(1, "a rejection");
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome WHERE CorrectionId IS NOT NULL;"))
            .ShouldBe(1, "only the created outcome of its own correction");
        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome WHERE CorrectionId = '{correction}' AND ObjectionOperationId = '{operation}';"))
            .ShouldBe(1);
    }

    [Fact]
    [Trait("TST", "TST-046")]
    public async Task SEC_005_an_outcome_is_append_only_for_the_application_and_its_trigger_stops_even_the_owner_as_its_class_says()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch, _) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var corrections = new List<Guid>();
        foreach (var (user, role) in new[] { ("test_api", "jornada_app_role"), ("test_worker", "jornada_worker_role") })
        {
            // One correction of an objection per operation (the composite foreign key): each role records the outcome of its own.
            var operation = Guid.CreateVersion7();
            var correction = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, operation);
            corrections.Add(correction);
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, user, role);
            await using (DatabasePermissionsTests.ImpersonateAsync(connection, user))
            {
                (await AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, Created(correction, operation)))).ShouldBe(1, $"control: {role} records an outcome");
                (await CountAsync(connection, "SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome;")).ShouldBeGreaterThan(0, $"control: {role} reads it");

                // Literals, never the column itself: whatever the column, the application has no UPDATE nor DELETE.
                foreach (var statement in new[]
                {
                    "UPDATE [time].PunchCorrectionOperationOutcome SET Outcome = 'Rejected', CorrectionId = NULL, RejectionCode = 'CorrectionAlreadyOpen';",
                    "UPDATE [time].PunchCorrectionOperationOutcome SET RequestSha256 = CRYPT_GEN_RANDOM(32);",
                    "DELETE FROM [time].PunchCorrectionOperationOutcome;",
                })
                {
                    (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, $"{role}: {statement}");
                }
            }
        }

        // The owner of the database has every permission: the trigger keeps the outcome of each id.
        foreach (var statement in new[]
        {
            "UPDATE [time].PunchCorrectionOperationOutcome SET RequestSha256 = CRYPT_GEN_RANDOM(32);", "DELETE FROM [time].PunchCorrectionOperationOutcome;",
        })
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(51000, statement);
        }

        (await CountAsync(connection, $"""
            SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome WHERE CorrectionId IN ('{corrections[0]}', '{corrections[1]}') AND Outcome = 'Created';
            """)).ShouldBe(2, "nothing changed: the two recorded");

        // The trigger of its class is the one its EF configuration declares (so EF saves without OUTPUT), and the class the product deploys is the tests'.
        using var design = new TimeTrackingDesignTimeFactory().CreateDbContext([]);
        var declared = design.Model.FindEntityType(typeof(PunchCorrectionOperationOutcome)).ShouldNotBeNull().GetDeclaredTriggers()
            .Select(static trigger => trigger.GetDatabaseName()!).ToList();
        (await NamesAsync(connection, "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'[time].PunchCorrectionOperationOutcome') AND is_disabled = 0;"))
            .ShouldBe(declared);
        declared.ShouldBe(["TR_PunchCorrectionOperationOutcome_AppendOnly"]);
        var deployed = TableClassification.Embedded.Rules["time.PunchCorrectionOperationOutcome"];
        (deployed.Class, deployed.RetentionDelete).ShouldBe((TableClass.AppendOnly, false), "06: class AppendOnly; R-LAB never deletes it");
        (deployed.MutableColumns ?? []).ShouldBeEmpty("the application updates no column");
        var tested = TestDatabase.Classification.Rules["time.PunchCorrectionOperationOutcome"];
        (tested.Class, tested.RetentionDelete).ShouldBe((deployed.Class, deployed.RetentionDelete), "the tests build the database with the class of the product");
    }

    [Fact]
    [Trait("TST", "TST-049")]
    public async Task SEC_002_an_outcome_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withPunches: true);
        var (employee, punch, _) = await SeededAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        var operation = Guid.CreateVersion7();
        var correction = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, operation);
        var outcome = Guid.CreateVersion7();
        (await AppendOnlyTests.ExecuteAsync(connection, OutcomeOf(employee, [.. Created(correction, operation), ("Id", $"'{outcome}'")])))
            .ShouldBe(1, "control: A writes its outcome");

        // A rejection names no correction, so no foreign key is in question and only the block predicate can refuse it.
        (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                connection, OutcomeOf(employee, [("TenantId", $"'{TestDatabase.TenantB.Value}'")])))).Number
            .ShouldBe(33504, "A does not write an outcome of B");

        await using (var other = await database.OpenAsync(TestDatabase.TenantB))
        {
            (await CountAsync(other, $"SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome WHERE Id = '{outcome}' OR EmployeeId = '{employee}';"))
                .ShouldBe(0, "B does not see the outcomes of A");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(
                    other, OutcomeOf(employee, [("TenantId", $"'{TestDatabase.TenantA.Value}'")])))).Number
                .ShouldBe(33504, "B does not write an outcome of A");
        }

        await using (var none = await database.OpenAsync())
        {
            (await CountAsync(none, "SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome;")).ShouldBe(0, "without SESSION_CONTEXT nothing is seen");
        }

        (await CountAsync(connection, $"SELECT COUNT(*) FROM [time].PunchCorrectionOperationOutcome WHERE Id = '{outcome}' AND CorrectionId = '{correction}';"))
            .ShouldBe(1, "the outcome of A is still there, as it was written");
    }

    [Fact]
    public async Task EF_Core_writes_an_outcome_for_the_tenant_of_the_scope_through_its_trigger_and_another_tenant_does_not_read_it()
    {
        await using var database = await TestDatabase.CreateAsync(
            sql, withPunches: true, configure: static services => services.AddTenantDbContext<TimeTrackingDbContext>(TimeTrackingModule.Schema));
        var (employee, punch, _) = await SeededAsync(database);
        var decided = new DateTime(2027, 1, 22, 17, 0, 0, 7, DateTimeKind.Utc);
        var operation = Guid.CreateVersion7();
        Guid correction;
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            correction = await ObjectionCorrectionAsync(connection, TestDatabase.TenantA, employee, punch, operation);
        }
        byte[] request = [.. Enumerable.Repeat((byte)0xa7, 32)];

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TimeTrackingDbContext>();
            context.PunchCorrectionOperationOutcomes.ToQueryString().ShouldContain("[TenantId] = @", Case.Sensitive, "the filter of EF Core, before row-level security");
            context.PunchCorrectionOperationOutcomes.Add(new PunchCorrectionOperationOutcome
            {
                Id = Guid.CreateVersion7(),
                EmployeeId = EmployeeId.From(employee),
                ObjectionOperationId = operation,
                RequestSha256 = request,
                Outcome = CorrectionVocabulary.CreatedOutcome,
                CorrectionId = correction,
                DecidedAtUtc = decided,
                RecordedAtUtc = decided,
                ActorUserId = UserId.From(employee),
                ActorKind = "User",
            });
            await context.SaveChangesAsync(Token); // Through the trigger of its class: EF saves without OUTPUT.
        }

        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TimeTrackingDbContext>();
            var stored = await context.PunchCorrectionOperationOutcomes.SingleAsync(row => row.ObjectionOperationId == operation, Token);
            (stored.TenantId, stored.Outcome, stored.CorrectionId, stored.RejectionCode, stored.DecidedAtUtc).ShouldBe(
                (TestDatabase.TenantA, CorrectionVocabulary.CreatedOutcome, (Guid?)correction, (string?)null, decided));
            stored.RequestSha256.ShouldBe(request);
        }

        using (TenantScope.Begin(TestDatabase.TenantB))
        {
            await using var scope = database.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TimeTrackingDbContext>();
            (await context.PunchCorrectionOperationOutcomes.CountAsync(Token)).ShouldBe(0, "B does not read the outcomes of A");
        }
    }

    // The actor of a reconciliation: the system, with no user.
    private static readonly (string Column, string Value)[] SystemCall = [("ActorKind", "'System'"), ("ActorUserId", "NULL")];

    // The correction created by the operation given, instead of the default rejection.
    private static (string Column, string Value)[] Created(Guid correction, Guid operation) =>
        [("Outcome", "'Created'"), ("CorrectionId", $"'{correction}'"), ("RejectionCode", "NULL"), ("ObjectionOperationId", $"'{operation}'")];

    // A correction of an objection of the worker in the tenant given (written in a session of that tenant), with its reason, its case and the operation
    // given, withdrawn; returns its id.
    private static async Task<Guid> ObjectionCorrectionAsync(SqlConnection connection, TenantId tenant, Guid employee, Guid punch, Guid operation)
    {
        var (id, note, literal) = (Guid.CreateVersion7(), Guid.CreateVersion7(), $"'{tenant.Value}'");
        (await AppendOnlyTests.ExecuteAsync(connection, $"""
            INSERT INTO [time].PunchNote (Id, TenantId, EmployeeId, Kind, SubjectId, Text, Salt, Commitment, AuthorUserId, CreatedAtUtc)
            VALUES ('{note}', {literal}, '{employee}', 'CorrectionReason', '{id}', N'Texto de la corrección.', CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), NEWID(),
                SYSUTCDATETIME());
            """)).ShouldBe(1);
        (await AppendOnlyTests.ExecuteAsync(connection, CorrectionOf(
            employee,
            punch,
            note,
            ("Id", $"'{id}'"),
            ("TenantId", literal),
            ("Origin", "'Objection'"),
            ("ObjectionCaseId", "NEWID()"),
            ("ObjectionOperationId", $"'{operation}'")))).ShouldBe(1);
        return id;
    }

    // An operation of the port rejected because the punch already has an open correction, at the call of a person, decided and saved now; each override
    // replaces the SQL value of one column.
    private static string OutcomeOf(Guid employee, params (string Column, string Value)[] overrides)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = $"'{Guid.CreateVersion7()}'",
            ["TenantId"] = "@tenant",
            ["EmployeeId"] = $"'{employee}'",
            ["ObjectionOperationId"] = $"'{Guid.CreateVersion7()}'",
            ["RequestSha256"] = "CRYPT_GEN_RANDOM(32)",
            ["Outcome"] = "'Rejected'",
            ["CorrectionId"] = "NULL",
            ["RejectionCode"] = "'CorrectionAlreadyOpen'",
            ["DecidedAtUtc"] = "SYSUTCDATETIME()",
            ["RecordedAtUtc"] = "SYSUTCDATETIME()",
            ["ActorUserId"] = $"'{employee}'",
            ["ActorKind"] = "'User'",
        };
        foreach (var (column, value) in overrides)
        {
            values[column] = value;
        }

        return $"INSERT INTO [time].PunchCorrectionOperationOutcome ({string.Join(", ", values.Keys)}) VALUES ({string.Join(", ", values.Values)});";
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
