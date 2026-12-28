using System.Text.Json;
using Jornada.Application.Authorization;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Employees;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The application of the rows of a confirmation by <c>ImportCommitJob</c>, against SQL Server with a controlled clock (06 ENT-ImportJob: Confirmación y
/// reanudación, Turno liberado y conflicto de claves, Efectos parciales o inciertos, Recibo de aplicación; BLK-F1-009 part 9g-3b-1):
/// <list type="bullet">
///   <item><c>ValidOnly</c> registers each valid row in its own transaction with the rules of <c>POST /employees</c>; a row the registration refuses stays as
///   an error and the job goes on; a worker that falls in the middle is taken back and applies only what was missing, never twice; reconciled, the job
///   reaches <c>Committed</c> with its <c>ImportReceipt</c> and <c>ImportCommitted</c> in the same transaction;</item>
///   <item><c>AllOrNothing</c> registers every row or none: a refused row, or a row with an error since the validation, leaves zero workers and a halt;</item>
///   <item>a row with the key of a row of a confirmation admitted before and still in <c>Committing</c> is <c>Isolated</c> without effects, and the job halts
///   with <c>KeyConflict</c> (in <c>AllOrNothing</c>, with zero effects in the same transaction);</item>
///   <item>at each take it revalidates the agreement, who confirms and their scope, the file against <c>FileSha256</c> and each row with its key recomputed
///   and compared, never rewritten; whatever does not pass halts before any effect or marks the row as an error;</item>
///   <item>never <c>Failed</c> in this cut, and no log carries a value of the file (TST-076).</item>
/// </list>
/// </summary>
public sealed partial class ImportValidationTests
{
    private const string CurpHeader = Header + ",curp";

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task RF_ADM_007_valid_only_registers_each_row_on_its_own_a_fallen_worker_applies_only_what_was_missing_and_commits_with_its_receipt()
    {
        await using var world = await WorldAsync();
        var job = await world.ValidatedAsync(
            TestDatabase.TenantA,
            T0,
            CurpHeader,
            "E-201,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,VTA,,HEGG560427MVZRRL04",
            "E-202,ALF990101AB1,Bruno,Ríos,2026-02-01,quincenal,CDMX-01,,,",
            "E-203,ALF990101AB1,Carla,Soto,2026-03-01,semanal,CDMX-01,,,",
            "E-204,ZZZ990101AB1,Dora,Paz,2026-03-01,semanal,CDMX-01,,,");
        await world.AdmitAsync(TestDatabase.TenantA, job, sequence: 1, "ValidOnly");

        // E-203 still belongs to a relation ending on 2026-12-31 (a termination programmed): the validation does not see it, the registration refuses it.
        await world.TakeNumberAsync(TestDatabase.TenantA, "E-203");
        (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static row => row.Status).ShouldBe(["Valid", "Valid", "Valid", "Error"]);

        // The worker falls when it sends the second row: the first stays applied with its progress, the second never reached SQL. The job gives its turn up.
        world.FailApplyAt = 2;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", null, true, 0, 1));
        (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static row => row.Status).ShouldBe(["Applied", "Valid", "Valid", "Error"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber IN ('E-201', 'E-202');")).ShouldBe(1);
        world.CommitJobs.Scheduled.ShouldHaveSingleItem();

        // Its take back applies only the rows still pending (never E-201 twice): E-202, and E-203 refused by the registration (its number is taken) stays
        // as an error in its column, without the value; then the reconciliation and Committed with its receipt and ImportCommitted, in one transaction.
        // (The same instance: the keys of the encryption of the test are of each instance, as Key Vault is of each environment.)
        world.Clock.Now = world.CommitJobs.Scheduled[0].At;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committed", null, false, 0, 2));
        var rows = await world.RowsAsync(TestDatabase.TenantA, job);
        rows.Select(static row => (row.Number, row.Status)).ShouldBe([(2, "Applied"), (3, "Applied"), (4, "Error"), (5, "Error")]);
        var refusal = JsonDocument.Parse(rows[2].Errors!).RootElement.EnumerateArray().ShouldHaveSingleItem();
        refusal.GetProperty("column").GetString().ShouldBe("numero_empleado");
        rows[2].Errors!.ShouldNotContain("E-203");
        (await world.JobAsync(TestDatabase.TenantA, job)).ShouldBe((4, 2, 2, (short)0, false), "the counts follow the rows");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber IN ('E-201', 'E-202') AND TerminationDate IS NULL;")).ShouldBe(2);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber IN ('E-203', 'E-204');")).ShouldBe(1, "only the relation that held E-203");

        // The evidence of each applied row: the ids it created, versioned, never a personal value (resolution of the owner 8073872451).
        var evidence = await world.EvidenceAsync(TestDatabase.TenantA, job, 2);
        evidence.GetProperty("v").GetString().ShouldBe("import-applied/v1");
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.Employment WHERE Id = '{evidence.GetProperty("employmentId").GetGuid()}' AND EmployeeNumber = 'E-201';"))
            .ShouldBe(1);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.EmployeeAssignment WHERE Id = '{evidence.GetProperty("assignmentId").GetGuid()}' AND DepartmentId IS NOT NULL;"))
            .ShouldBe(1, "the area VTA resolved");
        (await world.TextOfAsync(TestDatabase.TenantA, $"SELECT STRING_AGG(NormalizedJson, '') FROM org.ImportJobRow WHERE ImportJobId = '{job}';"))
            .ShouldNotContain("HEGG");

        // SEC-034 (MINOR 5065289530 of #559, 5065617574 of #560): the CURP of this row of the file is kept sealed, never in clear; it decrypts to that
        // value and its blind index is the one of that value (not any CURP, nor another column of the row).
        (await world.ScalarAsync(
                TestDatabase.TenantA,
                $"SELECT COUNT(*) FROM org.Employee WHERE Id = '{evidence.GetProperty("employeeId").GetGuid()}' AND CHARINDEX(CAST('HEGG560427MVZRRL04' AS varbinary(max)), CurpCipher) = 0;"))
            .ShouldBe(1);
        (await world.CurpAsync(world.One, TestDatabase.TenantA, evidence.GetProperty("employeeId").GetGuid())).ShouldBe(("HEGG560427MVZRRL04", true));

        // Provenance (06 ENT-ImportJob, Procedencia de los efectos; P-09, opción A): each registration of the job carries it in its three rows, set in the
        // insert (an employee of POST /employees has none: StructureEndpointsTests.Employees, MINOR 5070479243 of #566). The coverage here is the one AdmitAsync writes, as the admission does; the
        // admission itself fixes it in StructureEndpointsTests.ImportsCommit (MINOR 5070300905 of #566).
        foreach (var table in new[] { "Employee", "Employment", "EmployeeAssignment" })
        {
            (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.{table} WHERE SourceImportJobId = '{job}';")).ShouldBe(2, table);
        }

        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND ProvenanceVersion = {ImportVocabulary.ProvenanceVersion};"))
            .ShouldBe(1);

        // The SQL boundary keeps it (db/security/090_import_provenance.sql), with the owner's connection and with a login of the application role (MINOR
        // 5070939773 of #567): no row loses, changes or gains it, and the coverage is never rewritten. Each refusal undoes its whole statement (THROW, not
        // RAISERROR): afterwards the provenance and the coverage are as they were (MINOR 5070941719 of #567).
        var validated = await world.ValidatedAsync(TestDatabase.TenantA, T0, CurpHeader, "E-299,ALF990101AB1,Uma,Vela,2026-01-01,mensual,CDMX-01,,,");
        const string E203 = "SELECT EmployeeId FROM org.Employment WHERE EmployeeNumber = 'E-203'";
        var jobs = await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob;");
        var assignmentsOf203 = await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.EmployeeAssignment WHERE EmployeeId IN ({E203});");
        var provenance = new[]
        {
            $"UPDATE org.Employee SET SourceImportJobId = NULL WHERE SourceImportJobId = '{job}';",
            $"UPDATE org.Employment SET SourceImportJobId = NEWID() WHERE SourceImportJobId = '{job}';",
            $"UPDATE org.EmployeeAssignment SET SourceImportJobId = NULL WHERE SourceImportJobId = '{job}';",
            $"UPDATE org.Employee SET SourceImportJobId = '{job}' WHERE Id IN ({E203});",
            $"UPDATE org.Employment SET SourceImportJobId = '{job}' WHERE EmployeeNumber = 'E-203';",

            // A seeded adscription of E-203 gains it; the refusal undoes the seed too (one transaction).
            $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, ValidFrom, CreatedAtUtc, CreatedByUserId)
            SELECT NEWID(), e.TenantId, e.EmployeeId, a.WorkSiteId, '2026-01-01', SYSUTCDATETIME(), e.CreatedByUserId
            FROM org.Employment AS e CROSS JOIN (SELECT TOP (1) WorkSiteId FROM org.EmployeeAssignment WHERE SourceImportJobId = '{job}') AS a
            WHERE e.EmployeeNumber = 'E-203';
            UPDATE org.EmployeeAssignment SET SourceImportJobId = '{job}' WHERE EmployeeId IN ({E203});
            COMMIT;
            """,

            // Multi-row: one row of the statement breaks the rule and the whole statement is undone.
            "UPDATE org.Employee SET SourceImportJobId = CASE WHEN SourceImportJobId IS NULL THEN SourceImportJobId ELSE NEWID() END;",
        };
        var coverage = new[]
        {
            $"UPDATE org.ImportJob SET ProvenanceVersion = 2 WHERE Id = '{job}';",
            $"UPDATE org.ImportJob SET ProvenanceVersion = NULL WHERE Id = '{job}';",
            $"UPDATE org.ImportJob SET ProvenanceVersion = 1 WHERE Id = '{validated}';",
            $"""
            INSERT INTO org.ImportJob (Id, TenantId, Kind, FileSha256, BlobPath, Status, TotalRows, ValidRows, ErrorRows, AppliedRows, RetakeCount, FileCleanupAttempts, QueuedAtUtc, CreatedAtUtc, CreatedByUserId, ProvenanceVersion)
            SELECT NEWID(), TenantId, Kind, CRYPT_GEN_RANDOM(32), BlobPath, 'Uploaded', 0, 0, 0, 0, 0, 0, QueuedAtUtc, CreatedAtUtc, CreatedByUserId, 1 FROM org.ImportJob WHERE Id = '{job}';
            """,

            // A MERGE that updates one job and inserts another with coverage in the same statement (MINOR 5070939699 of #567).
            $"""
            MERGE org.ImportJob AS t
            USING (SELECT j.TenantId, j.Kind, j.BlobPath, j.QueuedAtUtc, j.CreatedAtUtc, j.CreatedByUserId, k.Id
                   FROM org.ImportJob AS j CROSS JOIN (VALUES (CONVERT(uniqueidentifier, '{validated}')), (NEWID())) AS k(Id)
                   WHERE j.Id = '{job}') AS s
            ON t.Id = s.Id
            WHEN MATCHED THEN UPDATE SET RetakeCount = t.RetakeCount
            WHEN NOT MATCHED THEN INSERT (Id, TenantId, Kind, FileSha256, BlobPath, Status, TotalRows, ValidRows, ErrorRows, AppliedRows, RetakeCount, FileCleanupAttempts, QueuedAtUtc, CreatedAtUtc, CreatedByUserId, ProvenanceVersion)
                VALUES (s.Id, s.TenantId, s.Kind, CRYPT_GEN_RANDOM(32), s.BlobPath, 'Uploaded', 0, 0, 0, 0, 0, 0, s.QueuedAtUtc, s.CreatedAtUtc, s.CreatedByUserId, 1);
            """,
        };
        foreach (var (connection, run) in new (string, Func<string, Task<int>>)[]
                 {
                     ("owner", statement => world.ScalarAsync(TestDatabase.TenantA, statement)),
                     ("application", statement => world.AppScalarAsync(TestDatabase.TenantA, statement)),
                 })
        {
            foreach (var (statements, number) in new[] { (provenance, 52010), (coverage, 52011) })
            {
                foreach (var statement in statements)
                {
                    (await Should.ThrowAsync<Microsoft.Data.SqlClient.SqlException>(() => run(statement + " SELECT 0;"))).Number.ShouldBe(number, $"{connection}: {statement}");
                }
            }

            foreach (var table in new[] { "Employee", "Employment", "EmployeeAssignment" })
            {
                (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.{table} WHERE SourceImportJobId = '{job}';")).ShouldBe(2, $"{connection}: {table}");

                // The control: an imported row is still edited (only its provenance is fixed), and its provenance to the same value is no change (MINOR
                // 5071385906 of #567). A trigger wider than the rule (IF UPDATE(SourceImportJobId), or any update of a marked row) would refuse these.
                (await run($"UPDATE org.{table} SET UpdatedAtUtc = UpdatedAtUtc WHERE SourceImportJobId = '{job}'; SELECT @@ROWCOUNT;")).ShouldBe(2, $"{connection}: {table}");
                (await run($"UPDATE org.{table} SET SourceImportJobId = SourceImportJobId WHERE SourceImportJobId = '{job}'; SELECT @@ROWCOUNT;"))
                    .ShouldBe(2, $"{connection}: {table}");
            }

            (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.Employee WHERE Id IN ({E203}) AND SourceImportJobId IS NULL;")).ShouldBe(1, connection);
            (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-203' AND SourceImportJobId IS NULL;")).ShouldBe(1, connection);
            (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.EmployeeAssignment WHERE EmployeeId IN ({E203});")).ShouldBe(assignmentsOf203, connection);
            (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND ProvenanceVersion = {ImportVocabulary.ProvenanceVersion};")).ShouldBe(1, connection);
            (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{validated}' AND ProvenanceVersion IS NULL;")).ShouldBe(1, connection);
            (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob;")).ShouldBe(jobs, connection);
        }

        // The receipt and ImportCommitted: mode and rows applied, nothing of the file; each worker audited as created.
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportReceipt WHERE ImportJobId = '{job}' AND Kind = 'Employees' AND CommitMode = 'ValidOnly' AND AppliedRows = 2 AND CommittedAtUtc = '{world.Clock.Now.UtcDateTime:yyyy-MM-ddTHH:mm:ss}';"))
            .ShouldBe(1);
        var (action, scope) = (await world.CommitAuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem();
        action.ShouldBe("ImportCommitted");
        var payload = JsonDocument.Parse(scope).RootElement;
        (payload.GetProperty("mode").GetString(), payload.GetProperty("appliedRows").GetInt32()).ShouldBe(("ValidOnly", 2));
        payload.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal).ShouldBe(["appliedRows", "mode"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitted' AND (ActorKind <> 'System' OR ActorUserId IS NOT NULL);"))
            .ShouldBe(0, "the actor is the system");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'EmployeeCreated';")).ShouldBe(2);

        // Delivered again, a committed confirmation changes nothing.
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committed", null, false, 0, 2));
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(1);
        world.Logs.Text().ShouldContain("|3927|");
        world.Logs.ShouldNotLeak(world.Files, "E-201", "E-202", "E-203", "HEGG560427MVZRRL04", "Zamora");
    }

    [Fact]
    public async Task RF_ADM_007_all_or_nothing_registers_every_row_or_none_and_fails_without_effects_when_a_row_is_not_valid_or_halts_with_them()
    {
        await using var world = await WorldAsync();

        // c1: the second worker is refused by the registration (its number is taken until 2026-12-31): no worker of the job is registered.
        var c1 = await world.ValidatedAsync(
            TestDatabase.TenantA,
            T0,
            CurpHeader,
            "E-301,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,,HEGG560427MVZRRL04",
            "E-302,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,,");

        // c2: a row with an error since the validation: none applies; with an effect marked with the job, the proof of zero effects does not pass.
        var c2 = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-311,ALF990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,", "E-312,ZZZ990101AB1,Iván,Mar,2026-01-01,mensual,CDMX-01,,");

        // c3: every row valid: all of them, in one transaction.
        var c3 = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(2), Header, "E-321,ALF990101AB1,Olga,Sol,2026-01-01,mensual,CDMX-01,,", "E-322,ALF990101AB1,Raúl,Mar,2026-01-01,mensual,CDMX-01,,");
        await world.TakeNumberAsync(TestDatabase.TenantA, "E-302");
        await world.AdmitAsync(TestDatabase.TenantA, c1, sequence: 1, "AllOrNothing");
        await world.AdmitAsync(TestDatabase.TenantA, c2, sequence: 2, "AllOrNothing");
        await world.AdmitAsync(TestDatabase.TenantA, c3, sequence: 3, "AllOrNothing");

        // c1 fails (06, Fallo de la confirmación; P-10): nothing applied, nothing isolated and nothing marked with the job, proven in the transaction.
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).ShouldBe(new CommitState("Failed", null, false, 0, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, c1)).ShouldBe("RowsNotValid");

        // GET /imports/{id} keeps the counts of diagnosis with none applied, and /errors pages the row with errors next to the reason (07 §3; P-10).
        var view = await world.ViewAsync(TestDatabase.TenantA, c1);
        (view.Status, view.TotalRows, view.ValidRows, view.ErrorRows, view.AppliedRows, view.FailureCode, view.HaltReason)
            .ShouldBe(("Failed", 2, 1, 1, 0, "RowsNotValid", (string?)null));
        view.FailureMessage.ShouldNotBeNull().ShouldContain("todo o nada");
        var errors = await world.ErrorsAsync(TestDatabase.TenantA, c1);
        errors.FileProblem.ShouldNotBeNull().Code.ShouldBe("RowsNotValid", "the reason next to the rows (8146250372 on #570)");
        errors.Items.Select(static item => item.RowNumber).ShouldBe([3]);
        errors.NextCursor.ShouldBeNull();
        (await world.RowsAsync(TestDatabase.TenantA, c1)).Select(static row => (row.Number, row.Status)).ShouldBe([(2, "Valid"), (3, "Error")], "the refused row, the other kept");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employee WHERE FamilyName IN (N'Zamora', N'Ríos');")).ShouldBe(0, "every row or none");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employee WHERE CurpBlindIndex IS NOT NULL;")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'EmployeeCreated';")).ShouldBe(0, "rolled back with its worker");
        var (action, scope) = (await world.CommitAuditAsync(TestDatabase.TenantA, c1)).ShouldHaveSingleItem();
        (action, JsonDocument.Parse(scope).RootElement.GetProperty("reason").GetString()).ShouldBe(("ImportCommitFailed", "RowsNotValid"));

        // c2 has an effect marked with the job (a closed historical relation inserted with its provenance): never Failed. The reconciliation of the take
        // already sees an effect without evidence and halts before any row (06, Procedencia de los efectos, condition 5); the proof of zero effects of the
        // failure (FailOrHaltAsync) would refuse it too (06, Transiciones: "si la comprobación no pasa ... queda detenida").
        await world.ExecuteAsync(
            TestDatabase.TenantA,
            $"""
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency, CreatedAtUtc, SourceImportJobId)
            SELECT NEWID(), TenantId, EmployeeId, EmployerId, 'X-001', '2020-01-01', '2020-01-01', '2020-12-31', 'EmployerTransfer', 0, PayPeriodFrequency, CreatedAtUtc, '{c2}'
            FROM org.Employment WHERE EmployeeNumber = 'J-001';
            """);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.Employment WHERE SourceImportJobId = '{c2}';")).ShouldBe(1);
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, c2)).ShouldBe(new CommitState("Committing", "EffectsNotReconciled", false, 0, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, c2)).ShouldBeNull();
        (await world.CommitAuditAsync(TestDatabase.TenantA, c2)).ShouldHaveSingleItem().Action.ShouldBe("ImportCommitHalted");
        (await world.RowsAsync(TestDatabase.TenantA, c2)).Select(static row => row.Status).ShouldBe(["Valid", "Error"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-311';")).ShouldBe(0);

        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c3)).ShouldBe(new CommitState("Committed", null, false, 0, 2));
        (await world.RowsAsync(TestDatabase.TenantA, c3)).Select(static row => row.Status).ShouldBe(["Applied", "Applied"]);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportReceipt WHERE ImportJobId = '{c3}' AND CommitMode = 'AllOrNothing' AND AppliedRows = 2;")).ShouldBe(1);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(1);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Failed' AND FailureCode = 'RowsNotValid' AND HaltReason IS NULL AND Id = '{c1}';"))
            .ShouldBe(1);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Failed';")).ShouldBe(1, "only c1");

        // Failed leaves the deduplication (CA2): the same file is uploaded and validated again as a new import.
        var again = await world.ValidatedAsync(
            TestDatabase.TenantA,
            T0.AddMinutes(3),
            CurpHeader,
            "E-301,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,,HEGG560427MVZRRL04",
            "E-302,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,,");
        again.ShouldNotBe(c1);
    }

    [Fact]
    public async Task RF_ADM_007_a_row_with_the_key_of_an_earlier_confirmation_is_isolated_without_effects_and_the_job_halts_with_key_conflict()
    {
        await using var world = await WorldAsync();

        // c1 (position 1) halts before any effect (its row names a manager) and stays in Committing with E-501.
        var c1 = await world.ValidatedAsync(TestDatabase.TenantA, T0, Header, "E-501,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,J-001");
        var c2 = await world.ValidatedAsync(
            TestDatabase.TenantA,
            T0.AddMinutes(1),
            Header,
            "E-501,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,",
            "E-502,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,",
            "E-504,ALF990101AB1,Dora,Paz,2026-01-01,mensual,CDMX-01,,");
        var c3 = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(2), Header, "E-503,ALF990101AB1,Carla,Soto,2026-01-01,mensual,CDMX-01,,", "E-501,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");

        // c4 (position 4, admitted after c2 and never taken) shares E-504 with c2: only a confirmation admitted before isolates a row, never one after.
        var c4 = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(3), Header, "E-504,ALF990101AB1,Dora,Paz,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, c1, sequence: 1, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, c2, sequence: 2, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, c3, sequence: 3, "AllOrNothing");
        await world.AdmitAsync(TestDatabase.TenantA, c4, sequence: 4, "ValidOnly");
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).HaltReason.ShouldBe("ApplyNotAvailable");

        // ValidOnly: E-501 isolated (06, point 4), E-502 applied, and E-504 applied although c4, admitted after, also has it; at the end the job halts with
        // KeyConflict, keeping its effects and its progress.
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, c2)).ShouldBe(new CommitState("Committing", "KeyConflict", false, 0, 2));
        (await world.RowsAsync(TestDatabase.TenantA, c2)).Select(static row => row.Status).ShouldBe(["Isolated", "Applied", "Applied"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-504';")).ShouldBe(1);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-501';")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-502';")).ShouldBe(1);
        var payload = JsonDocument.Parse((await world.CommitAuditAsync(TestDatabase.TenantA, c2)).ShouldHaveSingleItem().Scope).RootElement;
        (payload.GetProperty("reason").GetString(), payload.GetProperty("appliedRows").GetInt32()).ShouldBe(("KeyConflict", 2));

        // AllOrNothing: with a row in conflict, only the evidence and the control in one transaction: E-501 isolated, E-503 not registered.
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c3)).ShouldBe(new CommitState("Committing", "KeyConflict", false, 0, 0));
        (await world.RowsAsync(TestDatabase.TenantA, c3)).Select(static row => row.Status).ShouldBe(["Valid", "Isolated"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-503';")).ShouldBe(0, "zero effects");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_a_row_in_conflict_is_isolated_before_its_revalidation_decides_even_when_it_stopped_being_valid()
    {
        // 06, Turno liberado y conflicto de claves, point 4: the conflict first, and only without it the revalidation; point 5: in AllOrNothing, with a
        // row in conflict, KeyConflict although another row stopped being valid (MINOR 5065294465 of #559).
        await using var world = await WorldAsync();
        var c1 = await world.ValidatedAsync(TestDatabase.TenantA, T0, Header, "E-601,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,J-001");
        var c2 = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-602,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,", "E-603,ALF990101AB1,Carla,Soto,2026-01-01,mensual,CDMX-01,,");
        var c3 = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(2), Header, "E-604,ALF990101AB1,Dora,Paz,2026-01-01,mensual,CDMX-01,,", "E-605,ALF990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, c1, sequence: 1, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, c2, sequence: 2, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, c3, sequence: 3, "AllOrNothing");
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).HaltReason.ShouldBe("ApplyNotAvailable");

        // The first row of c2 and of c3 carries the key of E-601 (c1, admitted before and still in Committing) and no longer revalidates: its key is
        // not the one recomputed from the file.
        foreach (var job in new[] { c2, c3 })
        {
            await world.ExecuteAsync(
                TestDatabase.TenantA,
                $"UPDATE org.ImportJobRow SET BusinessKeySha256 = (SELECT BusinessKeySha256 FROM org.ImportJobRow WHERE ImportJobId = '{c1}' AND RowNumber = 2) WHERE ImportJobId = '{job}' AND RowNumber = 2;");
        }

        // ValidOnly: the row is isolated, never an error; the other applies and the job halts with KeyConflict.
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c2)).ShouldBe(new CommitState("Committing", "KeyConflict", false, 0, 1));
        (await world.RowsAsync(TestDatabase.TenantA, c2)).Select(static row => row.Status).ShouldBe(["Isolated", "Applied"]);

        // AllOrNothing: KeyConflict with zero effects, never RowsNotValid (which 9g-3b-2 turns into Failed).
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c3)).ShouldBe(new CommitState("Committing", "KeyConflict", false, 0, 0));
        (await world.RowsAsync(TestDatabase.TenantA, c3)).Select(static row => row.Status).ShouldBe(["Isolated", "Valid"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber IN ('E-602', 'E-604', 'E-605');")).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_a_resumed_confirmation_revalidates_who_resumed_it_and_not_who_asked_for_it_first()
    {
        // 06, Confirmación y reanudación: "revalida ... a quien confirma"; in a resumption that is who resumed it (MINOR 5065349455 of #559).
        await using var world = await WorldAsync();
        var asker = UserId.From(Guid.CreateVersion7());
        var resumer = UserId.From(Guid.CreateVersion7());
        var refused = await world.ValidatedAsync(TestDatabase.TenantA, T0, Header, "E-651,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");
        var allowed = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-652,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, refused, sequence: 1, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, allowed, sequence: 2, "ValidOnly");
        await world.ExecuteAsync(
            TestDatabase.TenantA,
            $"UPDATE org.ImportJob SET CommitRequestedByUserId = '{asker.Value}', CommitResumedByUserId = '{resumer.Value}' WHERE Id IN ('{refused}', '{allowed}');");

        // Who resumed it is suspended, who asked for it is active: the take halts before any effect.
        world.Authors.ByUser[resumer] = new PersonAccess(TenantMemberStatus.Suspended, null, []);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, refused)).HaltReason.ShouldBe("AuthorNotAllowed");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-651';")).ShouldBe(0);

        // The other way round: who asked for it is suspended, who resumed it is active, and the take applies.
        world.Authors.ByUser.Clear();
        world.Authors.ByUser[asker] = new PersonAccess(TenantMemberStatus.Suspended, null, []);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, allowed)).ShouldBe(new CommitState("Committed", null, false, 0, 1));
    }

    [Fact]
    public async Task RF_ADM_007_each_take_revalidates_the_agreement_the_author_and_their_scope_the_file_and_the_key_of_each_row_before_any_effect()
    {
        await using var world = await WorldAsync();
        static string Row(int number) => $"E-60{number},ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,";
        var noDpa = await world.ValidatedAsync(TestDatabase.TenantA, T0, Header, Row(1));
        var revoked = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(1), Header, Row(2));
        var elsewhere = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(2), Header, Row(3));
        var changed = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(3), Header, Row(4));
        var rekeyed = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(4), Header, Row(5));
        string[] modes = ["ValidOnly", "ValidOnly", "ValidOnly", "ValidOnly", "AllOrNothing"];
        Guid[] jobs = [noDpa, revoked, elsewhere, changed, rekeyed];
        for (var index = 0; index < jobs.Length; index++)
        {
            await world.AdmitAsync(TestDatabase.TenantA, jobs[index], sequence: index + 1, modes[index]);
        }

        // The tenant no longer has the agreement in force (PRV-001).
        world.Authors.DpaAccepted = false;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, noDpa)).HaltReason.ShouldBe("DpaNotAccepted");
        world.Authors.DpaAccepted = true;

        // Who asked for it is no longer an active member.
        world.Authors.Access = new PersonAccess(TenantMemberStatus.Suspended, null, []);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, revoked)).HaltReason.ShouldBe("AuthorNotAllowed");

        // Their scope (HR of another work site) does not reach the row: the registration refuses it as out of scope and the job halts, not the row alone.
        world.Authors.Access = new PersonAccess(TenantMemberStatus.Active, null, [new AssignedRole(Roles.HrGeneralist, AssignmentScope.WorkSite, Guid.NewGuid())]);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, elsewhere)).HaltReason.ShouldBe("AuthorNotAllowed");
        (await world.RowsAsync(TestDatabase.TenantA, elsewhere)).ShouldHaveSingleItem().Status.ShouldBe("Valid", "kept for a resumption");
        world.Authors.Access = Authors.WholeTenant;

        // The file is no longer the version validated: without effects it fails with ImportFileChanged (06 ENT-ImportJob, Fallo de la confirmación; P-11),
        // with ImportCommitFailed and its rows kept.
        world.Files.Replace(changed, File("E-604,ALF990101AB1,Otra,Persona,2026-01-01,mensual,CDMX-01,,"));
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, changed)).ShouldBe(new CommitState("Failed", null, false, 0, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, changed)).ShouldBe("ImportFileChanged");
        var (fileAction, fileScope) = (await world.CommitAuditAsync(TestDatabase.TenantA, changed)).ShouldHaveSingleItem();
        (fileAction, JsonDocument.Parse(fileScope).RootElement.GetProperty("reason").GetString()).ShouldBe(("ImportCommitFailed", "ImportFileChanged"));
        (await world.RowsAsync(TestDatabase.TenantA, changed)).ShouldNotBeEmpty("the rows stay (P-10)");

        // The key the validation wrote is not the one recomputed now: the row is refused, never its hash rewritten (resolution 8073872451).
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJobRow SET BusinessKeySha256 = 0x{new string('0', 64)} WHERE ImportJobId = '{rekeyed}';");
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, rekeyed)).Status.ShouldBe("Failed", "an AllOrNothing without effects (P-10)");
        (await world.FailureCodeAsync(TestDatabase.TenantA, rekeyed)).ShouldBe("RowsNotValid");
        var refused = (await world.RowsAsync(TestDatabase.TenantA, rekeyed)).ShouldHaveSingleItem();
        refused.Status.ShouldBe("Error");
        JsonDocument.Parse(refused.Errors.ShouldNotBeNull()).RootElement[0].GetProperty("message").GetString().ShouldNotBeNull().ShouldContain("ya no es la que se validó");
        (await world.KeyAsync(TestDatabase.TenantA, rekeyed, 2)).ShouldBe(new byte[32], "the hash kept as it was");

        // None of them registered anybody nor wrote a receipt. Only the definitive failures failed without effects: the AllOrNothing whose row stopped being
        // valid (P-10) and the file that changed (P-11); a block of policy or of authority (the agreement, the author, their scope) halts, never Failed
        // (06, Política vigente).
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber LIKE 'E-60%';")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Failed' AND Id = '{rekeyed}';")).ShouldBe(1);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Failed' AND Id = '{changed}';")).ShouldBe(1);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Failed';")).ShouldBe(2, "only rekeyed and changed");
        world.Logs.ShouldNotLeak(world.Files, "E-601", "E-605", "Zamora");
    }

    [Fact]
    public async Task RF_ADM_007_the_reconciliation_never_commits_an_effect_it_cannot_show_and_a_stale_attempt_writes_nothing()
    {
        await using var world = await WorldAsync();
        var lost = await world.ValidatedAsync(
            TestDatabase.TenantA, T0, Header, "E-701,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,", "E-702,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,");
        var miscounted = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-711,ALF990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,", "E-712,ALF990101AB1,Iván,Mar,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, lost, sequence: 1, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, miscounted, sequence: 2, "ValidOnly");

        // A stale attempt neither marks a row nor closes (the compare-and-set on its AttemptId, 06).
        var taken = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, lost);
        var stale = Guid.NewGuid();
        (await World.SendAsync(world.One, TestDatabase.TenantA, new RefuseImportRowsCommand(lost, stale, "Employees", 1, [new(2, "[]")])))
            .Error!.Code.ShouldBe("ImportAttemptLost");
        (await World.SendAsync(world.One, TestDatabase.TenantA, new CloseImportCommitCommand(lost, stale))).Error!.Code
            .ShouldBe("ImportAttemptLost");

        // Nor registers a worker: neither one row (ValidOnly) nor every row (AllOrNothing), with a real row of the file (06: compare-and-set on AttemptId first).
        var site = Guid.Parse(await world.TextOfAsync(TestDatabase.TenantA, "SELECT CONVERT(nvarchar(36), Id) FROM org.WorkSite WHERE Code = 'CDMX-01';"));
        var work = new ImportRowWork(
            2,
            ImportBusinessKey.Employees(TestDatabase.TenantA, Alfa, "E-701"),
            new NewEmployeeDraft(
                new PersonDraft("Ana", "Zamora", null, "Ana", null, null, true, null, null, null, null, null, false),
                new EmploymentDraft(Alfa, "E-701", "2026-01-01", null, false, "Monthly"),
                new AssignmentDraft(site, null, null)));
        var author = UserId.From(Guid.NewGuid());
        (await World.SendAsync(world.One, TestDatabase.TenantA, new ApplyImportRowCommand(lost, stale, "Employees", 1, author, EmployeeScope.WholeTenant, work)))
            .Error!.Code.ShouldBe("ImportAttemptLost");
        (await World.SendAsync(world.One, TestDatabase.TenantA, new ApplyAllImportRowsCommand(lost, stale, "Employees", 1, author, EmployeeScope.WholeTenant, [work], [])))
            .Error!.Code.ShouldBe("ImportAttemptLost");
        (await World.SendAsync(world.One, TestDatabase.TenantA, new ApplyAllImportRowsCommand(lost, stale, "Employees", 1, author, EmployeeScope.WholeTenant, [work], [new(3, "[]")])))
            .Error!.Code.ShouldBe("ImportAttemptLost", "nor halts it");
        (await world.RowsAsync(TestDatabase.TenantA, lost)).Select(static row => row.Status).ShouldBe(["Valid", "Valid"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber LIKE 'E-70%';")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'EmployeeCreated';")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT AppliedRows FROM org.ImportJob WHERE Id = '{lost}';")).ShouldBe(0);
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET AttemptId = NULL, LastProgressAtUtc = NULL WHERE Id = '{lost}' AND AttemptId = '{taken.AttemptId}';");

        // The worker falls after E-701; then its evidence no longer names a relation that exists. 06, Confirmación y reanudación: the take back reconciles
        // the effects already applied before any row more, so it halts without registering E-702.
        world.FailApplyAt = 2;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, lost)).AppliedRows.ShouldBe(1);
        await world.ExecuteAsync(TestDatabase.TenantA, $$"""UPDATE org.ImportJobRow SET NormalizedJson = N'{"v":"import-applied/v1","employmentId":"{{Guid.NewGuid()}}"}' WHERE ImportJobId = '{{lost}}' AND RowNumber = 2;""");
        world.Clock.Now = world.CommitJobs.Scheduled[^1].At;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, lost)).ShouldBe(new CommitState("Committing", "EffectsNotReconciled", false, 1, 1), "a take back without progress: RetakeCount stays");
        (await world.RowsAsync(TestDatabase.TenantA, lost)).Select(static row => row.Status).ShouldBe(["Applied", "Valid"], "no row more");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-702';")).ShouldBe(0);

        // AppliedRows that does not square with the rows applied: the take back registers nobody more and never commits.
        world.FailApplyAt = world.RowsSent + 2;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, miscounted)).AppliedRows.ShouldBe(1);
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET AppliedRows = 7 WHERE Id = '{miscounted}';");
        world.Clock.Now = world.CommitJobs.Scheduled[^1].At;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, miscounted)).ShouldBe(new CommitState("Committing", "EffectsNotReconciled", false, 1, 7));
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-712';")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'EmployeeCreated';")).ShouldBe(2, "only E-701 and E-711");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitted';")).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_the_reconciliation_proves_each_effect_for_its_own_worker_and_a_legitimate_move_does_not_undo_it()
    {
        await using var world = await WorldAsync();
        var borrowed = await world.ValidatedAsync(
            TestDatabase.TenantA, T0, Header, "E-801,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,", "E-802,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,");
        var moved = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-811,ALF990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,", "E-812,ALF990101AB1,Iván,Mar,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, borrowed, sequence: 1, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, moved, sequence: 2, "ValidOnly");

        // The evidence of E-801 names a valid relation of another worker of the tenant (J-001): it is not the effect of that row, so nothing more applies
        // (owner technical resolution 8115711330 on #559).
        world.FailApplyAt = 2;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, borrowed)).AppliedRows.ShouldBe(1);
        var boss = await world.TextOfAsync(TestDatabase.TenantA, "SELECT CONVERT(nvarchar(36), Id) FROM org.Employment WHERE EmployeeNumber = 'J-001';");
        await world.ExecuteAsync(
            TestDatabase.TenantA,
            $"UPDATE org.ImportJobRow SET NormalizedJson = JSON_MODIFY(NormalizedJson, '$.employmentId', '{boss}') WHERE ImportJobId = '{borrowed}' AND RowNumber = 2;");
        world.Clock.Now = world.CommitJobs.Scheduled[^1].At;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, borrowed)).HaltReason.ShouldBe("EffectsNotReconciled");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-802';")).ShouldBe(0, "no row more");

        // E-811 applied, then moved legitimately: its first adscription is closed and a new one opens. The adscription the registration created still
        // proves the effect, so the take back applies E-812 and commits with its receipt.
        world.FailApplyAt = world.RowsSent + 2;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, moved)).AppliedRows.ShouldBe(1);
        await world.ExecuteAsync(
            TestDatabase.TenantA,
            $"""
            DECLARE @assignment uniqueidentifier = CONVERT(uniqueidentifier, JSON_VALUE((SELECT NormalizedJson FROM org.ImportJobRow WHERE ImportJobId = '{moved}' AND RowNumber = 2), '$.assignmentId'));
            UPDATE org.EmployeeAssignment SET ValidTo = '2026-06-01' WHERE Id = @assignment;
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, DepartmentId, Position, ValidFrom, ValidTo, CreatedAtUtc)
            SELECT NEWID(), TenantId, EmployeeId, WorkSiteId, NULL, N'Supervisión', '2026-06-01', NULL, CreatedAtUtc FROM org.EmployeeAssignment WHERE Id = @assignment;
            """);
        world.Clock.Now = world.CommitJobs.Scheduled[^1].At;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, moved)).ShouldBe(new CommitState("Committed", null, false, 0, 2));
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber IN ('E-811', 'E-812');")).ShouldBe(2, "never twice");
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportReceipt WHERE ImportJobId = '{moved}' AND AppliedRows = 2;")).ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_007_the_reconciliation_squares_in_both_directions_and_the_fence_of_version_halts_a_job_without_coverage()
    {
        await using var world = await WorldAsync();
        var orphan = await world.ValidatedAsync(
            TestDatabase.TenantA, T0, Header, "E-901,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,", "E-902,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,");
        var uncovered = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-921,ALF990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,", "E-922,ALF990101AB1,Iván,Mar,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, orphan, sequence: 1, "ValidOnly");

        // 06, Procedencia de los efectos, condition 3: a row marked with the job that no evidence names (an INSERT the triggers of 090 do not authenticate)
        // is an effect without evidence; the evidence still squares by itself, so only the other direction catches it. The take back halts before E-902.
        world.FailApplyAt = 2;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, orphan)).AppliedRows.ShouldBe(1);
        await world.ExecuteAsync(
            TestDatabase.TenantA,
            $"""
            INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, DepartmentId, Position, ValidFrom, ValidTo, CreatedAtUtc, SourceImportJobId)
            SELECT TOP (1) NEWID(), TenantId, EmployeeId, WorkSiteId, NULL, NULL, '2025-01-01', '2025-06-01', CreatedAtUtc, '{orphan}'
            FROM org.EmployeeAssignment WHERE SourceImportJobId = '{orphan}';
            """);
        world.Clock.Now = world.CommitJobs.Scheduled[^1].At;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, orphan)).ShouldBe(new CommitState("Committing", "EffectsNotReconciled", false, 1, 1));
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-902';")).ShouldBe(0, "no row more");

        // Condition 6: a job admitted without the coverage of this writer (a NULL, as an earlier writer leaves it, or another version, as a later one would)
        // is uncertain coverage. A write that applies rows never passes the fence, with the attempt that holds the turn; the take of the Worker reconciles
        // it and halts before any row; the coverage is never filled in nor rewritten (MINOR 5072136539 of #569: a fence weakened to "not null" fails here).
        var site = Guid.Parse(await world.TextOfAsync(TestDatabase.TenantA, "SELECT CONVERT(nvarchar(36), Id) FROM org.WorkSite WHERE Code = 'CDMX-01';"));
        var author = UserId.From(Guid.NewGuid());
        var later = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(2), Header, "E-931,ALF990101AB1,Olga,Sol,2026-01-01,mensual,CDMX-01,,", "E-932,ALF990101AB1,Raúl,Mar,2026-01-01,mensual,CDMX-01,,");
        foreach (var (job, sequence, coverage, number, given) in new (Guid, long, byte?, string, string)[]
                 {
                     (uncovered, 2, null, "E-921", "Eva"),
                     (later, 3, ImportVocabulary.ProvenanceVersion + 1, "E-931", "Olga"),
                 })
        {
            await world.AdmitAsync(TestDatabase.TenantA, job, sequence, "ValidOnly", coverage);
            var taken = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job);
            var work = new ImportRowWork(
                2,
                ImportBusinessKey.Employees(TestDatabase.TenantA, Alfa, number),
                new NewEmployeeDraft(
                    new PersonDraft(given, "Luna", null, given, null, null, true, null, null, null, null, null, false),
                    new EmploymentDraft(Alfa, number, "2026-01-01", null, false, "Monthly"),
                    new AssignmentDraft(site, null, null)));
            (await World.SendAsync(world.One, TestDatabase.TenantA, new ApplyImportRowCommand(job, taken.AttemptId!.Value, "Employees", sequence, author, EmployeeScope.WholeTenant, work)))
                .Error!.Code.ShouldBe("ImportAttemptLost", number);
            (await World.SendAsync(world.One, TestDatabase.TenantA, new ApplyAllImportRowsCommand(job, taken.AttemptId!.Value, "Employees", sequence, author, EmployeeScope.WholeTenant, [work], [])))
                .Error!.Code.ShouldBe("ImportAttemptLost", number);
            await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET AttemptId = NULL, LastProgressAtUtc = NULL WHERE Id = '{job}' AND AttemptId = '{taken.AttemptId}';");
            (await world.RunCommitAsync(world.One, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", "EffectsNotReconciled", false, 0, 0), number);
            (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static row => row.Status).ShouldBe(["Valid", "Valid"], number);
            var kept = coverage is { } value ? $"= {value}" : "IS NULL";
            (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND ProvenanceVersion {kept};")).ShouldBe(1, $"{number}: never filled in nor rewritten");
        }

        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber LIKE 'E-92%' OR EmployeeNumber LIKE 'E-93%';")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_the_failure_proves_zero_effects_in_its_own_transaction_and_halts_with_an_effect_marked_after_the_take()
    {
        await using var world = await WorldAsync();
        var clean = await world.ValidatedAsync(TestDatabase.TenantA, T0, Header, "E-941,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");
        var marked = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-951,ALF990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, clean, sequence: 1, "AllOrNothing");
        await world.AdmitAsync(TestDatabase.TenantA, marked, sequence: 2, "AllOrNothing");

        // An AllOrNothing whose row is refused, with the attempt that holds the turn: nothing applied, isolated nor marked, so it fails (P-10).
        var first = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, clean);
        (await World.SendAsync(world.One, TestDatabase.TenantA, new RefuseImportRowsCommand(clean, first.AttemptId!.Value, "Employees", 1, [new(2, "[]")], ImportHaltReasons.RowsNotValid)))
            .Value!.Outcome.ShouldBe(ImportApplyOutcome.Failed);
        (await world.StateAsync(TestDatabase.TenantA, clean)).ShouldBe(new CommitState("Failed", null, false, 0, 0));

        // The same failure after an effect marked with the job appeared past the reconciliation of the take: the proof of its own transaction sees it, so
        // it halts with the reason instead of failing (06, Transiciones: "si la comprobación no pasa ... queda detenida").
        var second = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, marked);
        await world.ExecuteAsync(
            TestDatabase.TenantA,
            $"""
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency, CreatedAtUtc, SourceImportJobId)
            SELECT NEWID(), TenantId, EmployeeId, EmployerId, 'X-002', '2020-01-01', '2020-01-01', '2020-12-31', 'EmployerTransfer', 0, PayPeriodFrequency, CreatedAtUtc, '{marked}'
            FROM org.Employment WHERE EmployeeNumber = 'J-001';
            """);
        (await World.SendAsync(world.One, TestDatabase.TenantA, new RefuseImportRowsCommand(marked, second.AttemptId!.Value, "Employees", 2, [new(2, "[]")], ImportHaltReasons.RowsNotValid)))
            .Value!.Outcome.ShouldBe(ImportApplyOutcome.Halted);
        (await world.StateAsync(TestDatabase.TenantA, marked)).ShouldBe(new CommitState("Committing", "RowsNotValid", false, 0, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, marked)).ShouldBeNull();
        (await world.CommitAuditAsync(TestDatabase.TenantA, marked)).ShouldHaveSingleItem().Action.ShouldBe("ImportCommitHalted");

        // The file is gone before any effect: it fails with ImportFileMissing (P-11), never with a reason of the rows.
        var gone = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(2), Header, "E-991,ALF990101AB1,Olga,Sol,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, gone, sequence: 3, "ValidOnly");
        world.Files.Remove(gone);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, gone)).ShouldBe(new CommitState("Failed", null, false, 0, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, gone)).ShouldBe("ImportFileMissing");
        world.Logs.Text().ShouldContain("|3928|", customMessage: "the alert of a failure, never 3924 halted (MAJOR 5073244914 of #574)");
        (await world.CommitAuditAsync(TestDatabase.TenantA, gone)).ShouldHaveSingleItem().Action.ShouldBe("ImportCommitFailed");
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, gone)).Status.ShouldBe("Failed", "a repeated delivery does nothing");
        (await world.CommitAuditAsync(TestDatabase.TenantA, gone)).Count.ShouldBe(1, "ImportCommitFailed once, never repeated");
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportReceipt WHERE ImportJobId = '{gone}';")).ShouldBe(0);

        // The right hash, but a row the validation wrote that the file does not produce: no demonstrated failure of the file (an inconsistency of the
        // evidence or of the reader), so it halts with FileNotVerified even without effects, never Failed with ImportFileChanged (P-11, precision
        // 8146996277 on #570).
        var skewed = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(3), Header, "E-995,ALF990101AB1,Raúl,Mar,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, skewed, sequence: 4, "ValidOnly");
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJobRow SET RowNumber = 99 WHERE ImportJobId = '{skewed}' AND RowNumber = 2;");
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, skewed)).ShouldBe(new CommitState("Committing", "FileNotVerified", false, 0, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, skewed)).ShouldBeNull();
        (await world.CommitAuditAsync(TestDatabase.TenantA, skewed)).ShouldHaveSingleItem().Action.ShouldBe("ImportCommitHalted");

        // Storage that does not answer (a denied access, a timeout) demonstrates no absence: the attempt falls and is retried, never ImportFileMissing.
        var unreachable = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(4), Header, "E-996,ALF990101AB1,Sara,Paz,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, unreachable, sequence: 5, "ValidOnly");
        world.Files.FailReads = true;
        var fallen = await world.RunCommitAsync(world.One, TestDatabase.TenantA, unreachable);
        world.Files.FailReads = false;
        (fallen.Status, fallen.HaltReason, fallen.AppliedRows).ShouldBe(("Committing", (string?)null, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, unreachable)).ShouldBeNull();
        (await world.CommitAuditAsync(TestDatabase.TenantA, unreachable)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_ADM_007_the_failure_halts_instead_without_coverage_with_a_count_or_a_mark_out_of_place_or_with_its_policy_revoked()
    {
        await using var world = await WorldAsync();
        var employer = await world.GuidAsync(TestDatabase.TenantA, "SELECT Id FROM org.Employer WHERE Rfc = 'ALF990101AB1';");
        var site = await world.GuidAsync(TestDatabase.TenantA, "SELECT TOP (1) Id FROM org.WorkSite WHERE Code = 'CDMX-01';");
        IReadOnlyList<ImportUnit> units = [new(employer, site, null)];
        var hrOfTheSite = new PersonAccess(TenantMemberStatus.Active, null, [new AssignedRole(Roles.HrGeneralist, AssignmentScope.WorkSite, site)]);
        var hrElsewhere = new PersonAccess(TenantMemberStatus.Active, null, [new AssignedRole(Roles.HrGeneralist, AssignmentScope.WorkSite, Guid.NewGuid())]);

        // Each case: a confirmation whose row is refused with the attempt that holds the turn (RefuseImportRowsCommand, past the reconciliation of the take),
        // so FailOrHaltAsync itself decides. None reaches Failed: a precondition of the proof or a guard of the policy in force does not hold, so it halts
        // with the reason really written, in the row and in the step that the job logs, and keeps everything (06, Fallo de la confirmación and Política
        // vigente; MINOR 5073246669, 5073452139 and 5073466334, owner technical reviews 8148491884 and 8149211257 on #574).
        var cases = new (string Name, string Mode, byte? Coverage, string Sql, int Row, Action<World>? Before, IReadOnlyList<ImportUnit>? Units, string Halt)[]
        {
            ("no coverage", "AllOrNothing", null, "", 2, null, units, "RowsNotValid"),
            ("another version", "AllOrNothing", (byte)(ImportVocabulary.ProvenanceVersion + 1), "", 2, null, units, "RowsNotValid"),
            ("AppliedRows without rows Applied", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "UPDATE org.ImportJob SET AppliedRows = 1 WHERE Id = '{job}';", 2, null, units, "RowsNotValid"),
            ("a mark in Employee", "AllOrNothing", ImportVocabulary.ProvenanceVersion, """
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState, SourceImportJobId)
                VALUES (NEWID(), CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier), N'Marca', N'Sola', N'Marca', 1, 0, 'Active', '{job}');
                """, 2, null, units, "RowsNotValid"),
            ("a mark in EmployeeAssignment", "AllOrNothing", ImportVocabulary.ProvenanceVersion, """
                INSERT INTO org.EmployeeAssignment (Id, TenantId, EmployeeId, WorkSiteId, DepartmentId, Position, ValidFrom, ValidTo, CreatedAtUtc, SourceImportJobId)
                SELECT NEWID(), e.TenantId, e.EmployeeId, w.Id, NULL, NULL, '2020-01-01', '2020-06-01', e.CreatedAtUtc, '{job}'
                FROM org.Employment AS e CROSS JOIN (SELECT TOP (1) Id FROM org.WorkSite WHERE Code = 'CDMX-01') AS w WHERE e.EmployeeNumber = 'J-001';
                """, 2, null, units, "RowsNotValid"),
            ("a row Isolated", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "UPDATE org.ImportJobRow SET Status = 'Isolated' WHERE ImportJobId = '{job}';", 99, null, units, "RowsNotValid"),
            ("an evidence outside Applied", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "UPDATE org.ImportJobRow SET NormalizedJson = N'{}' WHERE ImportJobId = '{job}';", 2, null, units, "RowsNotValid"),
            ("counts that do not square", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "UPDATE org.ImportJob SET ValidRows = ValidRows + 1, TotalRows = TotalRows + 1 WHERE Id = '{job}';", 2, null, units, "EffectsNotReconciled"),
            ("the agreement revoked", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "", 2, static world => world.Authors.DpaAccepted = false, units, "DpaNotAccepted"),
            ("the author suspended", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "", 2, static world => world.Authors.Access = new PersonAccess(TenantMemberStatus.Suspended, null, []), units, "AuthorNotAllowed"),
            ("the switch of the environment off", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "", 2, static world => world.Switch.Enabled = false, units, "ApplyNotAvailable"),
            ("RowsNotValid in ValidOnly", "ValidOnly", ImportVocabulary.ProvenanceVersion, "", 2, null, units, "ApplyNotAvailable"),
            ("the permission kept in another work site", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "", 2, world => world.Authors.Access = hrElsewhere, units, "AuthorNotAllowed"),
            ("a partial scope without the units", "AllOrNothing", ImportVocabulary.ProvenanceVersion, "", 2, world => world.Authors.Access = hrOfTheSite, null, "AuthorNotAllowed"),
        };
        var sequence = 0L;
        foreach (var (name, mode, coverage, sql, row, before, scoped, halt) in cases)
        {
            sequence++;
            var job = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(sequence), Header, $"E-9{sequence:00},ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");
            await world.AdmitAsync(TestDatabase.TenantA, job, sequence, mode, coverage);
            var taken = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job);
            if (sql.Length > 0)
            {
                await world.ExecuteAsync(TestDatabase.TenantA, sql.Replace("{job}", job.ToString(), StringComparison.Ordinal));
            }

            before?.Invoke(world);
            var step = await World.SendAsync(
                world.One, TestDatabase.TenantA, new RefuseImportRowsCommand(job, taken.AttemptId!.Value, "Employees", sequence, [new(row, "[]")], ImportHaltReasons.RowsNotValid, scoped));
            world.Authors.DpaAccepted = true;
            world.Authors.Access = Authors.WholeTenant;
            world.Switch.Enabled = true;
            step.Value!.Outcome.ShouldBe(ImportApplyOutcome.Halted, name);
            step.Value.HaltReason.ShouldBe(halt, $"{name}: the step, and so the log, name the reason written");
            (await world.StateAsync(TestDatabase.TenantA, job)).Status.ShouldBe("Committing", name);
            (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND HaltReason = '{halt}' AND FailureCode IS NULL;")).ShouldBe(1, name);
            (await world.CommitAuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem(name).Action.ShouldBe("ImportCommitHalted", name);
        }

        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Failed';")).ShouldBe(0, "a precondition missing never fails");

        // The positive control: the same failure with an author whose scope is only the work site the rows name, with those units, fails.
        sequence++;
        var control = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(sequence), Header, $"E-9{sequence:00},ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, control, sequence, "AllOrNothing");
        var held = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, control);
        world.Authors.Access = hrOfTheSite;
        var failed = await World.SendAsync(
            world.One, TestDatabase.TenantA, new RefuseImportRowsCommand(control, held.AttemptId!.Value, "Employees", sequence, [new(2, "[]")], ImportHaltReasons.RowsNotValid, units));
        world.Authors.Access = Authors.WholeTenant;
        failed.Value!.Outcome.ShouldBe(ImportApplyOutcome.Failed);
        (await world.FailureCodeAsync(TestDatabase.TenantA, control)).ShouldBe("RowsNotValid");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_a_failure_with_an_attempt_that_is_not_the_holder_is_lost_without_effects()
    {
        await using var world = await WorldAsync();
        var job = await world.ValidatedAsync(TestDatabase.TenantA, T0, Header, "E-901,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, job, 1, "AllOrNothing");
        var taken = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job);

        // A stale attempt, an id that does not exist and the job seen from another tenant (RLS): lost, never an exception, and nothing written (owner
        // technical review 8149211257 on #574).
        var attempts = new (string Name, TenantId Tenant, Guid Job, Guid Attempt)[]
        {
            ("a stale attempt", TestDatabase.TenantA, job, Guid.NewGuid()),
            ("an id that does not exist", TestDatabase.TenantA, Guid.NewGuid(), taken.AttemptId!.Value),
            ("another tenant", TestDatabase.TenantB, job, taken.AttemptId!.Value),
        };
        foreach (var (name, tenant, id, attempt) in attempts)
        {
            var ended = await World.SendAsync(world.One, tenant, new HaltImportCommitCommand(id, attempt, ImportHaltReasons.FileNotVerified, ImportFailureCodes.FileMissing));
            ended.Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode, name);
        }

        var state = await world.StateAsync(TestDatabase.TenantA, job);
        state.Status.ShouldBe("Committing", "the holder keeps the turn");
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND AttemptId = '{taken.AttemptId}' AND HaltedAtUtc IS NULL AND FailureCode IS NULL;"))
            .ShouldBe(1);
        (await world.CommitAuditAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.ScalarAsync(TestDatabase.TenantB, "SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Failed' OR HaltedAtUtc IS NOT NULL;")).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_a_file_changed_after_an_effect_halts_with_file_not_verified_and_never_fails()
    {
        await using var world = await WorldAsync();
        var half = await world.ValidatedAsync(
            TestDatabase.TenantA, T0, Header, "E-997,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,", "E-998,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, half, sequence: 1, "ValidOnly");

        // The worker falls after E-997; then the file changes. The take back reconciles E-997 and reads a file with another SHA-256: a demonstrated failure
        // of the file, but with an effect, so it halts with FileNotVerified and keeps everything (06, Fallo de la confirmación; P-11).
        world.FailApplyAt = 2;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, half)).AppliedRows.ShouldBe(1);
        world.Files.Replace(half, File("E-999,ALF990101AB1,Otra,Persona,2026-01-01,mensual,CDMX-01,,"));
        world.Clock.Now = world.CommitJobs.Scheduled[^1].At;
        var state = await world.RunCommitAsync(world.One, TestDatabase.TenantA, half);
        (state.Status, state.HaltReason, state.AppliedRows).ShouldBe(("Committing", "FileNotVerified", 1));
        (await world.FailureCodeAsync(TestDatabase.TenantA, half)).ShouldBeNull();
        (await world.CommitAuditAsync(TestDatabase.TenantA, half)).ShouldHaveSingleItem().Action.ShouldBe("ImportCommitHalted");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber = 'E-998';")).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_an_evidence_outside_applied_halts_the_take_without_touching_the_row_even_with_zero_marks_and_counts()
    {
        await using var world = await WorldAsync();
        var inValid = await world.ValidatedAsync(TestDatabase.TenantA, T0, Header, "E-961,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");
        var inError = await world.ValidatedAsync(
            TestDatabase.TenantA, T0.AddMinutes(1), Header, "E-971,ALF990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,", "E-972,ZZZ990101AB1,Iván,Mar,2026-01-01,mensual,CDMX-01,,");
        var unknown = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(2), Header, "E-981,ALF990101AB1,Olga,Sol,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, inValid, sequence: 1, "ValidOnly");
        await world.AdmitAsync(TestDatabase.TenantA, inError, sequence: 2, "AllOrNothing");
        await world.AdmitAsync(TestDatabase.TenantA, unknown, sequence: 3, "ValidOnly");

        // 06, Procedencia de los efectos, condition 5 (owner technical recommendation 8145501588 on #569): an evidence import-applied/v1 left on a row that
        // is not Applied (Valid or Error), or a NormalizedJson this cut cannot classify, with AppliedRows 0, no mark of the job and the coverage of this
        // writer, is uncertain history, never a row without effects. The take halts with EffectsNotReconciled before any row, and the row keeps its bytes.
        var evidence = $$"""{"v":"import-applied/v1","employeeId":"{{Guid.NewGuid()}}","employmentId":"{{Guid.NewGuid()}}","assignmentId":"{{Guid.NewGuid()}}","employerId":"{{Guid.NewGuid()}}","workSiteId":"{{Guid.NewGuid()}}","departmentId":null}""";
        foreach (var (job, row, json) in new[] { (inValid, 2, evidence), (inError, 3, evidence), (unknown, 2, """{"shape":"unknown"}""") })
        {
            await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJobRow SET NormalizedJson = N'{json}' WHERE ImportJobId = '{job}' AND RowNumber = {row};");
            var before = (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static item => item.Status).ToList();
            (await world.RunCommitAsync(world.One, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", "EffectsNotReconciled", false, 0, 0), $"{job}");
            (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static item => item.Status).ShouldBe(before, "no row marked");
            (await world.TextOfAsync(TestDatabase.TenantA, $"SELECT NormalizedJson FROM org.ImportJobRow WHERE ImportJobId = '{job}' AND RowNumber = {row};")).ShouldBe(json, "never rewritten");
            (await world.CommitAuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Action.ShouldBe("ImportCommitHalted");
        }

        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.Employment WHERE EmployeeNumber LIKE 'E-96%' OR EmployeeNumber LIKE 'E-97%' OR EmployeeNumber LIKE 'E-98%';")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob WHERE Status IN ('Committed', 'Failed');")).ShouldBe(0);
    }

    private sealed partial class World
    {
        // The evidence that the confirmation kept on an applied row (NormalizedJson).
        public async Task<JsonElement> EvidenceAsync(TenantId tenant, Guid job, int row) =>
            JsonDocument.Parse(await TextOfAsync(tenant, $"SELECT NormalizedJson FROM org.ImportJobRow WHERE ImportJobId = '{job}' AND RowNumber = {row};")).RootElement;

        public async Task<string> TextOfAsync(TenantId tenant, string query) => (await TextAsync(tenant, query)).ShouldHaveSingleItem();

        // The audit of the confirmation of a job (without the ImportValidated of its validation).
        public async Task<List<(string Action, string Scope)>> CommitAuditAsync(TenantId tenant, Guid job) =>
            [.. (await AuditAsync(tenant, job)).Where(static entry => entry.Action != "ImportValidated")];

        // A relation of Alfa that holds the number until 2026-12-31 (a termination programmed), of a worker of its own.
        public Task TakeNumberAsync(TenantId tenant, string number) => ExecuteAsync(tenant, $"""
            DECLARE @worker uniqueidentifier = NEWID();
            INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
            VALUES (@worker, '{tenant.Value}', N'Persona', N'Anterior', N'Persona', 1, 0, 'Active');
            INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
            VALUES (NEWID(), '{tenant.Value}', @worker, '{Alfa}', '{number}', '2025-01-01', '2025-01-01', '2026-12-31', 'EmployerTransfer', 0, 'Weekly');
            """);
    }
}
