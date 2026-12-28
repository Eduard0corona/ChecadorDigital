using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Importing;
using Jornada.Modules.Platform;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The validation of the imports against SQL Server with a controlled clock (06 ENT-ImportJob: Transiciones, Turno por tenant, Orden de toma, Retomas
/// acotadas, Validación interrumpida; 07 §1.7 and §1.11; 05 §9.2; BLK-F1-009 part 9f-2b):
/// <list type="bullet">
///   <item>an upload goes <c>Uploaded</c> → <c>Validating</c> → <c>Validated</c> with its rows, its keys and its counts, audited, and asks for the next;</item>
///   <item>a file that cannot be read or is not the one uploaded fails with its code in the job (<c>FailureCode</c>) and the audit, without rows, and
///   releases the turn (resolution of the owner 8073872451, part 9f-2b-2);</item>
///   <item>one import of the tenant at a time, across two instances, in the order of the turn, and a delivery repeated ends without effects;</item>
///   <item>a fallen attempt is taken back with its partial rows deleted, the stale attempt writes nothing, and past the limit the validation fails;</item>
///   <item>a failure that may heal gives the turn up at once, so the retry takes it back;</item>
///   <item>another tenant neither sees nor waits;</item>
///   <item>no log carries a value of the file nor its path (TST-076).</item>
/// </list>
/// </summary>
public sealed partial class ImportValidationTests(SqlServerFixture sql)
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid Alfa = Guid.Parse("0199d000-0000-7000-8000-0000000000a1");

    private const string Header = "numero_empleado,rfc_razon_social,nombre,primer_apellido,fecha_ingreso,periodicidad_pago,centro,area,jefe_numero_empleado";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task RF_ADM_007_an_upload_is_validated_in_its_turn_with_its_rows_keys_and_counts_audited_and_then_the_next_one_is_asked_for()
    {
        await using var world = await WorldAsync();
        var first = await world.UploadAsync(TestDatabase.TenantA, T0, File(
            "E-101,alf990101ab1,Ana,Zamora,2026-01-01,mensual,CDMX-01,VTA,J-001",
            "E-102,ZZZ990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,",
            "E-103,ALF990101AB1,Carla,Soto,2026-01-01,mensual,CDMX-01,,E-101"));
        var second = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-201,ALF990101AB1,Dario,Paz,2026-01-01,mensual,CDMX-01,,"));

        // The later one, delivered first: not its turn; it asks for the earlier one, and touches nothing.
        (await world.RunAsync(world.One, TestDatabase.TenantA, second)).ShouldBe("Uploaded");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([first]);

        (await world.RunAsync(world.One, TestDatabase.TenantA, first)).ShouldBe("Validated");
        (await world.JobAsync(TestDatabase.TenantA, first)).ShouldBe((3, 2, 1, (short)0, false));
        var rows = await world.RowsAsync(TestDatabase.TenantA, first);
        rows.Select(static row => (row.Number, row.Status, row.HasKey)).ShouldBe([(2, "Valid", true), (3, "Error", false), (4, "Valid", true)]);
        rows[1].Errors!.ShouldContain("rfc_razon_social");
        rows[1].Errors!.ShouldNotContain("ZZZ990101AB1", Case.Insensitive, "the errors never carry a value of the file");
        (await world.KeyAsync(TestDatabase.TenantA, first, 2)).ShouldBe(ImportBusinessKey.Employees(TestDatabase.TenantA, Alfa, "E-101"));
        var audit = (await world.AuditAsync(TestDatabase.TenantA, first)).ShouldHaveSingleItem();
        audit.Action.ShouldBe("ImportValidated");
        JsonDocument.Parse(audit.Scope).RootElement.GetProperty("validRows").GetInt32().ShouldBe(2);
        audit.Scope.ShouldNotContain("E-10");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([first, second], ignoreOrder: true, "its end asks for the next one in the same transaction");

        (await world.RunAsync(world.One, TestDatabase.TenantA, second)).ShouldBe("Validated");

        // Validated with real errors by row (9f-2b-2): /errors shows the row with its column and no problem of the file; the job has no failure code.
        var errors = await world.ErrorsAsync(TestDatabase.TenantA, first);
        errors.FileProblem.ShouldBeNull();
        var row = errors.Items.ShouldHaveSingleItem();
        row.RowNumber.ShouldBe(3);
        row.Errors.ShouldHaveSingleItem().Column.ShouldBe("rfc_razon_social");
        var view = await world.ViewAsync(TestDatabase.TenantA, first);
        (view.FailureCode, view.FailureMessage, view.TotalRows, view.ErrorRows).ShouldBe((null, null, 3, 1));

        // Delivered again: it ends without effects.
        (await world.RunAsync(world.Two, TestDatabase.TenantA, first)).ShouldBe("Validated");
        (await world.AuditAsync(TestDatabase.TenantA, first)).Count.ShouldBe(1);
        world.Logs.ShouldNotLeak(world.Files, "Bruno", "Ríos", "Carla", "Soto", "Dario", "ZZZ990101AB1");
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task RF_ADM_007_a_file_missing_changed_or_unreadable_fails_with_its_code_in_the_job_and_the_audit_without_rows_and_releases_the_turn()
    {
        await using var world = await WorldAsync();
        var missing = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var changed = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-002,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var unreadable = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(2), Encoding.UTF8.GetBytes("columna_rara\nx\n"));
        world.Files.Remove(missing);
        world.Files.Replace(changed, File("E-999,ALF990101AB1,Otro,Archivo,2026-01-01,mensual,CDMX-01,,"));

        (await world.RunAsync(world.One, TestDatabase.TenantA, missing)).ShouldBe("Failed");
        (await world.RunAsync(world.One, TestDatabase.TenantA, changed)).ShouldBe("Failed");
        (await world.RunAsync(world.One, TestDatabase.TenantA, unreadable)).ShouldBe("Failed");

        // Resolution of the owner 8073872451 (part 9f-2b-2): the code in the job, fixed with the transition; no row stands for the file (row 1 is a real
        // position); the audit proves the transition and its code; the counts claim nothing of a validation that did not end.
        foreach (var (job, code) in new[] { (missing, "ImportFileMissing"), (changed, "ImportFileChanged"), (unreadable, "ImportUnknownColumn") })
        {
            (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBe(code);
            (await world.RowsAsync(TestDatabase.TenantA, job)).ShouldBeEmpty("a file failure leaves no rows");
            JsonDocument.Parse((await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Scope).RootElement.GetProperty("reason").GetString()
                .ShouldBe(code);
            (await world.JobAsync(TestDatabase.TenantA, job)).ShouldBe((0, 0, 0, (short)0, false));
            var view = await world.ViewAsync(TestDatabase.TenantA, job);
            (view.Status, view.FailureCode, view.FailureMessage).ShouldBe(("Failed", code, ImportFailureCodes.Message(code)));
            var errors = await world.ErrorsAsync(TestDatabase.TenantA, job);
            errors.Items.ShouldBeEmpty();
            errors.FileProblem.ShouldBe(new ImportFileProblemView(code, ImportFailureCodes.Message(code)));
        }

        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([changed, unreadable], ignoreOrder: true, "each failure released the turn to the next one");
        world.Logs.ShouldNotLeak(world.Files, "Otro", "Archivo", "E-999", "columna_rara");
    }

    [Fact]
    public async Task RF_ADM_007_the_failure_and_its_code_are_one_compare_and_set_with_the_audit_so_a_stale_attempt_a_duplicate_or_a_failing_audit_leave_no_trace()
    {
        // Resolution of the owner 8073872451: Failed fixes its code in the compare-and-set of the transition, with zero effects, the audit, the deletion of
        // the partial rows and the request of the next turn, in one transaction.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var next = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-002,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,"));
        var stale = await World.TakeAsync(world.One, TestDatabase.TenantA, job);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId!.Value, 2)).IsSuccess.ShouldBeTrue();

        // The audit fails: the transition, its code and the deletion of the rows go back with it, and no next is asked for.
        world.FailAudit = true;
        await Should.ThrowAsync<InvalidOperationException>(() => World.FailAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId.Value, "ImportFileMissing"));
        world.FailAudit = false;
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Validating");
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBeNull();
        (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static row => row.Number).ShouldBe([2]);
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBeEmpty();

        // A code outside the closed list is never written.
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => World.FailAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId.Value, "El archivo ana.csv"));
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBeNull();

        // A retake: the stale attempt can no longer fail it (a compare-and-set on its attempt), nor leave its code.
        world.Clock.Now = T0.AddMinutes(10);
        var retaken = await World.TakeAsync(world.Two, TestDatabase.TenantA, job);
        retaken.Outcome.ShouldBe(ImportTurnOutcome.Retaken);
        (await World.FailAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId.Value, "ImportFileChanged")).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBeNull();
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Validating");

        // The attempt that holds it, with a partial row of its own, fails it once: its code, its rows deleted, one audit and the next asked for. A duplicate
        // changes nothing.
        (await World.WriteAsync(world.Two, TestDatabase.TenantA, job, retaken.AttemptId!.Value, 3)).IsSuccess.ShouldBeTrue();
        (await World.FailAsync(world.Two, TestDatabase.TenantA, job, retaken.AttemptId.Value, "ImportFileMissing")).IsSuccess.ShouldBeTrue();
        (await World.FailAsync(world.Two, TestDatabase.TenantA, job, retaken.AttemptId.Value, "ImportFileChanged")).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBe("ImportFileMissing");
        (await world.RowsAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem();
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([next]);
    }

    [Fact]
    public async Task RF_ADM_007_two_instances_never_hold_the_turn_of_a_tenant_at_once_and_a_delivery_repeated_during_a_validation_never_takes_it()
    {
        await using var world = await WorldAsync();
        var first = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var second = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-002,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        // The same job and the other one, from two instances at once: exactly one holds the turn.
        var takes = await Task.WhenAll(
            World.TakeAsync(world.One, TestDatabase.TenantA, first),
            World.TakeAsync(world.Two, TestDatabase.TenantA, first),
            World.TakeAsync(world.Two, TestDatabase.TenantA, second),
            World.TakeAsync(world.One, TestDatabase.TenantA, second));
        takes.Count(static take => take.Holds).ShouldBe(1);
        (await world.InProgressAsync(TestDatabase.TenantA)).ShouldBe(1);
        var holder = takes.Single(static take => take.Holds);
        var held = Array.IndexOf(takes, holder) < 2 ? first : second;
        var waiting = held == first ? second : first;

        // While it validates (its deadline not passed), a delivery of it again never takes it (06: never two validations of one job), and the other
        // one waits for its turn.
        world.Clock.Now = T0.AddMinutes(9);
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, held)).Outcome.ShouldBe(ImportTurnOutcome.InProgress);
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, waiting)).Outcome.ShouldBe(ImportTurnOutcome.NotItsTurn);
        (await world.InProgressAsync(TestDatabase.TenantA)).ShouldBe(1);
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(0);
        holder.Outcome.ShouldBe(ImportTurnOutcome.Taken);

        world.Jobs.Scheduled.ShouldBeEmpty("a take alone schedules nothing: the job does");
    }

    [Fact]
    public async Task RF_ADM_007_an_attempt_that_fell_without_giving_its_turn_up_is_taken_back_when_its_deadline_passes_without_a_second_write()
    {
        // (i) of the resolution of the owner 5056844821: the worker stops after a batch, without Abandon; a delivery before the deadline schedules the retake
        // for that deadline (never a silent end, never a retake counted), and the run at that instant takes it back and validates it.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var dead = await World.TakeAsync(world.One, TestDatabase.TenantA, job);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, dead.AttemptId!.Value, 7)).IsSuccess.ShouldBeTrue();

        world.Clock.Now = T0.AddMinutes(5);
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validating");
        var at = world.Jobs.Scheduled.ShouldHaveSingleItem();
        at.ShouldBe((job, T0.AddMinutes(10) + ImportValidationJob.RetakeMargin), "its last progress plus the deadline of the phase");
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(0, "a wait is not a retake");

        world.Clock.Now = at.At;
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validated");
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(1);
        (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static row => row.Number).ShouldBe([2], "only the row of the file: the partial row 7 of the dead attempt was deleted");
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, dead.AttemptId.Value, 3)).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        world.Jobs.Scheduled.Count.ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_007_when_the_abandon_did_not_reach_the_database_the_retry_schedules_the_retake_for_the_deadline()
    {
        // (ii): a failure that may heal, and the abandon does not reach the database (its progress stays in the deadline); SQL answers again before it.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        world.Files.FailReads = true;
        (await world.RunAsync(world.One, TestDatabase.TenantA, job)).ShouldBe("Validating");
        (await world.ScalarAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET LastProgressAtUtc = '{T0:yyyy-MM-ddTHH:mm:ss}' WHERE Id = '{job}'; SELECT @@ROWCOUNT;"))
            .ShouldBe(1, "the progress put back as if the abandon never reached the database");
        world.Files.FailReads = false;

        world.Clock.Now = T0.AddMinutes(1);
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validating", "the run at 60 s meets it in progress");
        world.Jobs.Scheduled.Count.ShouldBe(2);
        var at = world.Jobs.Scheduled[^1].At;
        at.ShouldBe(T0.AddMinutes(10) + ImportValidationJob.RetakeMargin);
        world.Clock.Now = at;
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validated");
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_007_a_delivery_repeated_while_the_attempt_lives_never_steals_its_turn_and_ends_without_effects_once_it_finishes()
    {
        // (iii): the attempt that holds it renews its progress, so the scheduled run finds it in progress again and schedules itself for the new deadline;
        // once it finishes, the next scheduled run ends without effects. No retake counted, never two validations.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var live = await World.TakeAsync(world.One, TestDatabase.TenantA, job);

        world.Clock.Now = T0.AddMinutes(5);
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validating");
        world.Clock.Now = T0.AddMinutes(8);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, live.AttemptId!.Value, 2)).IsSuccess.ShouldBeTrue();
        world.Clock.Now = world.Jobs.Scheduled[^1].At;
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validating", "it renewed its progress: not stolen");
        world.Jobs.Scheduled[^1].At.ShouldBe(T0.AddMinutes(18) + ImportValidationJob.RetakeMargin);
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(0);

        (await World.CompleteAsync(world.One, TestDatabase.TenantA, job, live.AttemptId.Value)).IsSuccess.ShouldBeTrue();
        world.Clock.Now = world.Jobs.Scheduled[^1].At;
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validated");
        world.Jobs.Scheduled.Count.ShouldBe(2, "a finished job schedules nothing more");
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(0);
        (await world.InProgressAsync(TestDatabase.TenantA)).ShouldBe(0);
    }

    [Fact]
    public async Task RF_ADM_007_a_fallen_attempt_is_taken_back_with_its_rows_deleted_and_the_stale_attempt_can_neither_write_nor_finish()
    {
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File(
            "E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,",
            "E-002,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,"));
        var stale = await World.TakeAsync(world.One, TestDatabase.TenantA, job);
        stale.Outcome.ShouldBe(ImportTurnOutcome.Taken);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId!.Value, 2)).IsSuccess.ShouldBeTrue();

        // Its writes renew the deadline: 9 minutes after the last one, still its own.
        world.Clock.Now = T0.AddMinutes(9);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId.Value, 3)).IsSuccess.ShouldBeTrue();
        world.Clock.Now = T0.AddMinutes(18);
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, job)).Holds.ShouldBeFalse("its last progress was 9 minutes ago");

        // Ten minutes without progress: fallen. The other instance takes it back, with one more retake and without the partial rows.
        world.Clock.Now = T0.AddMinutes(19);
        var retaken = await World.TakeAsync(world.Two, TestDatabase.TenantA, job);
        retaken.Outcome.ShouldBe(ImportTurnOutcome.Retaken);
        retaken.AttemptId.ShouldNotBe(stale.AttemptId);
        (await world.RowsAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(1);

        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId.Value, 4)).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        (await World.CompleteAsync(world.One, TestDatabase.TenantA, job, stale.AttemptId.Value)).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        (await world.RowsAsync(TestDatabase.TenantA, job)).ShouldBeEmpty("the stale attempt wrote nothing");
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Validating");

        // The new attempt finishes; the retry of the job (Hangfire) then finds nothing to do.
        (await World.CompleteAsync(world.Two, TestDatabase.TenantA, job, retaken.AttemptId!.Value)).IsSuccess.ShouldBeTrue();
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Validated");
    }

    [Fact]
    public async Task RF_ADM_007_past_the_limit_of_retakes_the_validation_fails_with_its_reason_audited_and_releases_the_turn()
    {
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var next = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-002,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        // Three retakes (the limit): the fourth fall does not take it back.
        for (var retake = 0; retake <= 3; retake++)
        {
            var take = await World.TakeAsync(world.One, TestDatabase.TenantA, job);
            take.Outcome.ShouldBe(retake == 0 ? ImportTurnOutcome.Taken : ImportTurnOutcome.Retaken);
            (await World.WriteAsync(world.One, TestDatabase.TenantA, job, take.AttemptId!.Value, 2)).IsSuccess.ShouldBeTrue();
            world.Clock.Now += TimeSpan.FromMinutes(10);
        }

        (await World.TakeAsync(world.Two, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportTurnOutcome.RetriesExhausted);
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Failed");
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBe("RetriesExhausted", "fixed by the same compare-and-set (9f-2b-2)");
        (await world.JobAsync(TestDatabase.TenantA, job)).ShouldBe((0, 0, 0, (short)3, false), "no counts of a validation that did not end");
        (await world.RowsAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.ErrorsAsync(TestDatabase.TenantA, job)).FileProblem!.Code.ShouldBe("RetriesExhausted");
        JsonDocument.Parse((await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Scope).RootElement.GetProperty("reason").GetString()
            .ShouldBe("RetriesExhausted");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([next]);
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, next)).Outcome.ShouldBe(ImportTurnOutcome.Taken);
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task RF_ADM_007_a_failure_that_may_heal_gives_the_turn_up_at_once_and_the_scheduled_run_takes_it_back_and_validates()
    {
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        world.Files.FailReads = true;

        (await world.RunAsync(world.One, TestDatabase.TenantA, job)).ShouldBe("Validating");
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND LastProgressAtUtc IS NULL AND AttemptId IS NOT NULL;"))
            .ShouldBe(1, "the attempt declared its fall");
        world.Jobs.Scheduled.ShouldBe([(job, T0 + ImportValidationJob.RetakeDelays[0])], "the take back, scheduled a minute later");

        // The scheduled run, on the other instance: it takes it back without waiting for the deadline.
        world.Files.FailReads = false;
        world.Clock.Now = T0 + ImportValidationJob.RetakeDelays[0];
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validated");
        (await world.JobAsync(TestDatabase.TenantA, job)).ShouldBe((1, 1, 0, (short)1, false));
        world.Logs.Text().ShouldContain("IOException", Case.Sensitive, "the type of the exception is logged");
        world.Logs.ShouldNotLeak(world.Files);
    }

    [Fact]
    public async Task RF_ADM_007_an_abandon_that_fails_throws_so_hangfire_retries_and_the_retry_schedules_itself_for_the_deadline()
    {
        // MINOR 5056959675 of #535: the branch where the turn could not be given up. RunAsync throws (Hangfire retries it), nothing is scheduled, and the
        // retry finds the attempt in progress and schedules itself for its deadline, never a retake before it.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        world.Files.FailReads = true;
        world.FailAbandon = true;
        await Should.ThrowAsync<ImportValidationNotFinishedException>(() => world.RunAsync(world.One, TestDatabase.TenantA, job));
        world.Jobs.Scheduled.ShouldBeEmpty("a run that could not give its turn up schedules nothing: Hangfire retries it");
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND Status = 'Validating' AND LastProgressAtUtc IS NOT NULL;"))
            .ShouldBe(1, "the attempt still holds the turn within its deadline");

        world.FailAbandon = false;
        world.Files.FailReads = false;
        world.Clock.Now = T0.AddMinutes(1);
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validating", "the retry of Hangfire at 60 s meets it in progress");
        world.Jobs.Scheduled.ShouldBe([(job, T0.AddMinutes(10) + ImportValidationJob.RetakeMargin)]);
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(0);
        world.Clock.Now = world.Jobs.Scheduled[^1].At;
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validated");
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_007_when_the_abandon_took_but_the_schedule_failed_the_retry_takes_it_back_at_once_with_one_more_retake()
    {
        // MINOR 5056958801 of #535, the other case: the turn was given up (LastProgressAtUtc null) and only the schedule failed. The retry of Hangfire does
        // not wait for any deadline: it takes it back at once, with RetakeCount + 1.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        world.Files.FailReads = true;
        world.Jobs.FailSchedule = true;
        await Should.ThrowAsync<InvalidOperationException>(() => world.RunAsync(world.One, TestDatabase.TenantA, job));
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND Status = 'Validating' AND LastProgressAtUtc IS NULL;"))
            .ShouldBe(1, "the abandon took");

        world.Jobs.FailSchedule = false;
        world.Files.FailReads = false;
        world.Clock.Now = T0.AddMinutes(1);
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Validated", "the retry of Hangfire at 60 s takes it back at once");
        (await world.RetakesAsync(TestDatabase.TenantA)).ShouldBe(1);
        world.Jobs.Scheduled.ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_ADM_007_the_take_waits_for_the_lock_of_the_tenant_and_without_it_in_time_takes_nothing()
    {
        // MINOR 5056835272 of #535: another transaction (an upload, a completion) holds imports:{TenantId}; the take waits for it and, past its 10 s,
        // fails with ImportTurnLockNotGranted (the job is retried) without touching the job. With the lock free, it takes it.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        await using (var holder = await world.OpenAsync(TestDatabase.TenantA))
        {
            await using var transaction = holder.BeginTransaction();
            await using (var hold = holder.CreateCommand())
            {
                hold.Transaction = transaction;
                hold.CommandText = "DECLARE @granted int; EXEC @granted = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction'; SELECT @granted;";
                hold.Parameters.AddWithValue("@resource", $"imports:{TestDatabase.TenantA.Value:D}");
                ((int)(await hold.ExecuteScalarAsync(Token))!).ShouldBeGreaterThanOrEqualTo(0);
            }

            var take = await World.TakeResultAsync(world.One, TestDatabase.TenantA, job);
            take.IsFailure.ShouldBeTrue("the take never decides without the lock of the tenant");
            take.Error!.Code.ShouldBe(ImportValidationRules.LockNotGrantedCode);
            await Should.ThrowAsync<ImportValidationNotFinishedException>(() => world.RunAsync(world.Two, TestDatabase.TenantA, job));
            await transaction.RollbackAsync(Token);
        }

        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Uploaded", "nothing taken");
        world.Jobs.Scheduled.ShouldBeEmpty();
        (await World.TakeAsync(world.One, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportTurnOutcome.Taken);
    }

    [Fact]
    public async Task RF_ADM_007_a_failure_that_repeats_ends_in_failed_by_the_limit_through_the_runs_of_the_job_and_asks_for_the_next()
    {
        // Review of #535: the retries of Hangfire (3) alone ended before the limit (3 retakes), leaving the job in Validating. The runs of the job, each
        // scheduled by the one before, reach the limit whatever it is: Taken, three Retaken with pauses of 1, 5 and 15 minutes, and then RetriesExhausted.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var next = await world.UploadAsync(TestDatabase.TenantA, T0.AddSeconds(1), File("E-002,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,"));
        world.Files.FailReads = true;

        for (var run = 0; run < 4; run++)
        {
            (await world.RunAsync(world.One, TestDatabase.TenantA, job)).ShouldBe("Validating");
            world.Jobs.Scheduled.Count.ShouldBe(run + 1);
            world.Clock.Now = world.Jobs.Scheduled[^1].At;
        }

        world.Jobs.Scheduled.Select(static step => step.At).ShouldBe([
            T0.AddMinutes(1), T0.AddMinutes(1 + 5), T0.AddMinutes(1 + 5 + 15), T0.AddMinutes(1 + 5 + 15 + 15)]);
        (await world.RunAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe("Failed");
        JsonDocument.Parse((await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Scope).RootElement.GetProperty("reason").GetString()
            .ShouldBe("RetriesExhausted");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([next]);
        world.Jobs.Scheduled.Count.ShouldBe(4, "nothing more to schedule");
    }

    [Fact]
    public async Task RF_ADM_007_another_tenant_neither_sees_the_import_nor_waits_for_the_turn_of_this_one()
    {
        await using var world = await WorldAsync();
        var ofA = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var ofB = await world.UploadAsync(TestDatabase.TenantB, T0.AddMinutes(1), File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        // In B, while the job of A waits (not in progress): it does not exist there. Without isolation B would take it (Taken), so this tells them apart
        // (review of #535).
        (await World.TakeAsync(world.Two, TestDatabase.TenantB, ofA)).Outcome.ShouldBe(ImportTurnOutcome.NothingToDo);
        (await world.StatusAsync(TestDatabase.TenantA, ofA)).ShouldBe("Uploaded");
        (await world.RowsAsync(TestDatabase.TenantB, ofA)).ShouldBeEmpty();
        (await world.RowsAsync(TestDatabase.TenantA, ofA)).ShouldBeEmpty();

        // And the one in progress in A does not hold the turn of B.
        (await World.TakeAsync(world.One, TestDatabase.TenantA, ofA)).Holds.ShouldBeTrue();
        (await World.TakeAsync(world.Two, TestDatabase.TenantB, ofA)).Outcome.ShouldBe(ImportTurnOutcome.NothingToDo);
        (await world.StatusAsync(TestDatabase.TenantA, ofA)).ShouldBe("Validating");
        (await world.RunAsync(world.Two, TestDatabase.TenantB, ofB)).ShouldBe("Validated");
        (await world.RowsAsync(TestDatabase.TenantB, ofB)).ShouldHaveSingleItem().Status.ShouldBe("Error", "B has no employer with that RFC");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBeEmpty();
    }

    private static byte[] File(params string[] lines) => Encoding.UTF8.GetBytes(Header + "\n" + string.Join('\n', lines) + "\n");

    private async Task<World> WorldAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withOutbox: true, withRoles: true, withDataKeys: true, withLedger: true);
        var world = new World(database);
        await world.SeedAsync(TestDatabase.TenantA);
        return world;
    }

    private sealed partial class World(TestDatabase database) : IAsyncDisposable
    {
        public ManualTime Clock { get; } = new(T0);

        public Logs Logs { get; } = new();

        /// <summary>Whether the audit of the commands fails (to see a transition taken back with it).</summary>
        public bool FailAudit { get; set; }

        /// <summary>The questions to the legal holds (<see cref="ILegalHoldQueries"/>): each one fails, as a query that is not available.</summary>
        public UnavailableHolds Holds { get; } = new();

        /// <summary>Whether giving the turn up fails (the dispatcher of the job throws on <see cref="AbandonImportValidationCommand"/>).</summary>
        public bool FailAbandon { get; set; }

        public Files Files { get; } = new();

        public Jobs Jobs { get; } = new();

        /// <summary>Who confirms (their membership and roles now) and whether the tenant accepted the agreement in force.</summary>
        public Authors Authors { get; } = new();

        /// <summary>The operational switch of the environment (Imports:Enabled) as the commit reads it; on, and turned off only by the tests of the policy.</summary>
        public ImportOptions Switch { get; } = new() { Enabled = true };

        private ServiceProvider? _one;
        private ServiceProvider? _two;

        public ServiceProvider One => _one ??= Instance();

        public ServiceProvider Two => _two ??= Instance();

        // Alfa with its work site CDMX-01 since 2026 and the area VTA, and J-001 in force at Alfa (only in tenant A).
        public async Task SeedAsync(TenantId tenant)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                DECLARE @site uniqueidentifier = NEWID(), @boss uniqueidentifier = NEWID();
                INSERT INTO org.Employer (Id, TenantId, LegalName, Rfc, PersonType, Jurisdiction, FiscalAddressJson, Status)
                VALUES (@alfa, @tenant, N'Alfa', 'ALF990101AB1', 'Moral', 'Federal', N'{}', 'Active');
                INSERT INTO org.WorkSite (Id, TenantId, Code, Name, Kind, AddressJson, TimeZone, Status)
                VALUES (@site, @tenant, 'CDMX-01', N'Centro', 'Office', N'{}', 'America/Mexico_City', 'Active');
                INSERT INTO org.WorkSiteEmployer (TenantId, WorkSiteId, EmployerId, ValidFrom) VALUES (@tenant, @site, @alfa, '2026-01-01');
                INSERT INTO org.Department (Id, TenantId, ParentId, Code, Name, Status) VALUES (NEWID(), @tenant, NULL, 'VTA', N'Ventas', 'Active');
                INSERT INTO org.Employee (Id, TenantId, GivenNames, FamilyName, DisplayName, UsesKioskOnly, OvertimeRestricted, DataLifecycleState)
                VALUES (@boss, @tenant, N'Persona', N'Jefa', N'Persona', 1, 0, 'Active');
                INSERT INTO org.Employment (Id, TenantId, EmployeeId, EmployerId, EmployeeNumber, HireDate, SeniorityDate, TerminationDate, TerminationReasonCode, IsTrustedPosition, PayPeriodFrequency)
                VALUES (NEWID(), @tenant, @boss, @alfa, 'J-001', '2026-01-01', '2026-01-01', NULL, NULL, 0, 'Weekly');
                """;
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@alfa", Alfa);
            await command.ExecuteNonQueryAsync(Token);
        }

        // A job in Uploaded as the completion of the upload leaves it (07 §1.11 step 4), with its file in the store.
        public async Task<Guid> UploadAsync(TenantId tenant, DateTimeOffset queuedAt, byte[] content)
        {
            var id = Guid.CreateVersion7(queuedAt);
            var path = ImportBlobPaths.New(tenant);
            Files.Put(path, content);
            Files.Paths[id] = path;
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO org.ImportJob (Id, TenantId, Kind, FileSha256, BlobPath, Status, TotalRows, ValidRows, ErrorRows, AppliedRows, QueuedAtUtc, RetakeCount,
                    FileCleanupAttempts, CreatedAtUtc)
                VALUES (@id, @tenant, 'Employees', @sha, @path, 'Uploaded', 0, 0, 0, 0, @queued, 0, 0, @queued);
                """;
            command.Parameters.AddWithValue("@id", id);
            command.Parameters.AddWithValue("@tenant", tenant.Value);
            command.Parameters.AddWithValue("@sha", SHA256.HashData(content));
            command.Parameters.AddWithValue("@path", path);
            command.Parameters.AddWithValue("@queued", queuedAt.UtcDateTime);
            await command.ExecuteNonQueryAsync(Token);
            return id;
        }

        // The job as the worker runs it, inside its tenant (TenantJobFilter); the status it leaves.
        public async Task<string> RunAsync(ServiceProvider instance, TenantId tenant, Guid job)
        {
            using (TenantScope.Begin(tenant))
            {
                await using var scope = instance.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var validation = new ImportValidationJob(
                    new Abandons(services.GetRequiredService<IDispatcher>(), this),
                    services,
                    Jobs,
                    Clock,
                    services.GetRequiredService<IOptions<ImportTurnOptions>>(),
                    services.GetRequiredService<ILogger<ImportValidationJob>>());
                await validation.RunAsync(tenant, job, Token);
            }

            return await StatusAsync(tenant, job);
        }

        public static Task<ImportValidationTurn> TakeAsync(ServiceProvider instance, TenantId tenant, Guid job) =>
            SendAsync(instance, tenant, new TakeImportValidationTurnCommand(job)).ContinueWith(static task => task.Result.Value!, TaskScheduler.Default);

        public static Task<Result<ImportMaintenanceRun>> MaintainAsync(ServiceProvider instance, TenantId tenant) =>
            SendAsync(instance, tenant, new MaintainImportsCommand());

        // ImportMaintenanceJob as the worker runs it, inside its tenant (TenantJobFilter).
        public static async Task RunMaintenanceAsync(ServiceProvider instance, TenantId tenant)
        {
            using (TenantScope.Begin(tenant))
            {
                await using var scope = instance.CreateAsyncScope();
                var services = scope.ServiceProvider;
                await new ImportMaintenanceJob(services.GetRequiredService<IDispatcher>(), services.GetRequiredService<ILogger<ImportMaintenanceJob>>())
                    .RunAsync(tenant, Token);
            }
        }

        public async Task ExecuteAsync(TenantId tenant, string statement)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = statement;
            await command.ExecuteNonQueryAsync(Token);
        }

        public static Task<Result<ImportValidationTurn>> TakeResultAsync(ServiceProvider instance, TenantId tenant, Guid job) =>
            SendAsync(instance, tenant, new TakeImportValidationTurnCommand(job));

        public static Task<Result<bool>> FailAsync(ServiceProvider instance, TenantId tenant, Guid job, Guid attempt, string code) =>
            SendAsync(instance, tenant, new FailImportValidationCommand(job, attempt, code));

        public Task<Microsoft.Data.SqlClient.SqlConnection> OpenAsync(TenantId tenant) => database.OpenAsync(tenant);

        public async Task<string?> FailureCodeAsync(TenantId tenant, Guid job)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT FailureCode FROM org.ImportJob WHERE Id = '{job}';";
            return await command.ExecuteScalarAsync(Token) is string code ? code : null;
        }

        // GET /imports/{id} and GET /imports/{id}/errors as the administrator of the whole tenant reads them.
        public Task<ImportView> ViewAsync(TenantId tenant, Guid job) =>
            QueryAsync(tenant, new GetImportQuery(UserId.From(Guid.NewGuid()), EmployeeScope.WholeTenant, job));

        public Task<ImportErrorPage> ErrorsAsync(TenantId tenant, Guid job) =>
            QueryAsync(tenant, new ListImportErrorsQuery(UserId.From(Guid.NewGuid()), EmployeeScope.WholeTenant, job, Limit: null, Cursor: null));

        private async Task<TResult> QueryAsync<TResult>(TenantId tenant, IQuery<TResult> query)
        {
            using var tenantScope = TenantScope.Begin(tenant);
            await using var scope = One.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Query(query, Token);
            result.IsSuccess.ShouldBeTrue(result.Error?.Code);
            return result.Value!;
        }

        public static Task<Result<int>> WriteAsync(ServiceProvider instance, TenantId tenant, Guid job, Guid attempt, int row) =>
            SendAsync(instance, tenant, new WriteImportRowsCommand(job, attempt, [new ImportRowDraft(row, "Valid", null, null)]));

        public static Task<Result<bool>> CompleteAsync(ServiceProvider instance, TenantId tenant, Guid job, Guid attempt) =>
            SendAsync(instance, tenant, new CompleteImportValidationCommand(job, attempt, 0, 0, 0));

        public async Task<string> StatusAsync(TenantId tenant, Guid job) =>
            (await TextAsync(tenant, $"SELECT Status FROM org.ImportJob WHERE Id = '{job}';")).ShouldHaveSingleItem();

        public async Task<(int Total, int Valid, int Errors, short Retakes, bool HasAttempt)> JobAsync(TenantId tenant, Guid job)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT TotalRows, ValidRows, ErrorRows, RetakeCount, CASE WHEN AttemptId IS NULL THEN 0 ELSE 1 END FROM org.ImportJob WHERE Id = '{job}';";
            await using var reader = await command.ExecuteReaderAsync(Token);
            (await reader.ReadAsync(Token)).ShouldBeTrue();
            return (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt16(3), reader.GetInt32(4) == 1);
        }

        public async Task<List<(int Number, string Status, bool HasKey, string? Errors)>> RowsAsync(TenantId tenant, Guid job)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT RowNumber, Status, CASE WHEN BusinessKeySha256 IS NULL THEN 0 ELSE 1 END, ErrorsJson FROM org.ImportJobRow WHERE ImportJobId = '{job}' ORDER BY RowNumber;";
            await using var reader = await command.ExecuteReaderAsync(Token);
            var rows = new List<(int, string, bool, string?)>();
            while (await reader.ReadAsync(Token))
            {
                rows.Add((reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2) == 1, reader.IsDBNull(3) ? null : reader.GetString(3)));
            }

            return rows;
        }

        // The sealed CURP of a worker as SQL keeps it, read back with the keys of the instance that sealed it: what it decrypts to and whether its blind
        // index is the one of that value (SEC-034; MINOR 5065617574 of #560).
        public async Task<(string Curp, bool IndexMatches)> CurpAsync(ServiceProvider instance, TenantId tenant, Guid employee)
        {
            byte[] cipher, index;
            await using (var connection = await database.OpenAsync(tenant))
            {
                await using var command = connection.CreateCommand();
                command.CommandText = $"SELECT CurpCipher, CurpBlindIndex FROM org.Employee WHERE Id = '{employee}';";
                await using var reader = await command.ExecuteReaderAsync(Token);
                (await reader.ReadAsync(Token)).ShouldBeTrue();
                (cipher, index) = ((byte[])reader[0], (byte[])reader[1]);
            }

            using (TenantScope.Begin(tenant))
            {
                await using var scope = instance.CreateAsyncScope();
                var encryptor = scope.ServiceProvider.GetRequiredService<IFieldEncryptor>();
                var curp = await encryptor.DecryptAsync(Jornada.Modules.Organization.Employees.EmployeeVocabulary.CurpColumn, employee, cipher, Token);
                var blind = await encryptor.BlindIndexAsync(Jornada.Modules.Organization.Employees.EmployeeVocabulary.CurpIndexColumn, curp, Token);
                return (curp, CryptographicOperations.FixedTimeEquals(blind, index));
            }
        }

        public async Task<byte[]> KeyAsync(TenantId tenant, Guid job, int row)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT BusinessKeySha256 FROM org.ImportJobRow WHERE ImportJobId = '{job}' AND RowNumber = {row};";
            return (byte[])(await command.ExecuteScalarAsync(Token))!;
        }

        public async Task<List<(string Action, string Scope)>> AuditAsync(TenantId tenant, Guid job)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT Action, ScopeJson FROM compl.AuditEntry WHERE EntityType = 'ImportJob' AND EntityId = '{job:D}' ORDER BY Seq;";
            await using var reader = await command.ExecuteReaderAsync(Token);
            var entries = new List<(string, string)>();
            while (await reader.ReadAsync(Token))
            {
                entries.Add((reader.GetString(0), reader.GetString(1)));
            }

            return entries;
        }

        // The validations asked for through the outbox (the clock of the test is frozen, so their order is not).
        public async Task<List<Guid>> RequestedAsync(TenantId tenant) =>
            [
                .. (await TextAsync(tenant, "SELECT PayloadJson FROM outbox.OutboxMessage WHERE Type = 'ImportValidationRequestedV1';"))
                    .Select(static payload => JsonDocument.Parse(payload).RootElement.GetProperty("importJobId").GetGuid()),
            ];

        public Task<int> InProgressAsync(TenantId tenant) => ScalarAsync(tenant, "SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Validating';");

        public Task<int> RetakesAsync(TenantId tenant) => ScalarAsync(tenant, "SELECT ISNULL(SUM(CONVERT(int, RetakeCount)), 0) FROM org.ImportJob;");

        // A login that only has jornada_app_role, made once per world, with the tenant of the request in SESSION_CONTEXT like the hosts.
        private string? _application;

        public async Task<int> AppScalarAsync(TenantId tenant, string query)
        {
            if (_application is null)
            {
                var login = "imp_" + Guid.NewGuid().ToString("N")[..12];
                var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                await using (var owner = await database.OpenAsync())
                {
                    await AppendOnlyTests.ExecuteAsync(owner, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
                    await AppendOnlyTests.ExecuteAsync(owner, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE jornada_app_role ADD MEMBER [{login}];");
                }

                _application = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
            }

            await using var connection = new Microsoft.Data.SqlClient.SqlConnection(_application);
            await connection.OpenAsync(Token);
            await using (var context = connection.CreateCommand())
            {
                context.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
                context.Parameters.AddWithValue("@tenant", tenant.Value);
                await context.ExecuteNonQueryAsync(Token);
            }

            await using var command = connection.CreateCommand();
            command.CommandText = query;
            return (int)(await command.ExecuteScalarAsync(Token))!;
        }

        public async Task<Guid> GuidAsync(TenantId tenant, string query)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            return (Guid)(await command.ExecuteScalarAsync(Token))!;
        }

        public async Task<int> ScalarAsync(TenantId tenant, string query)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            return (int)(await command.ExecuteScalarAsync(Token))!;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var instance in (ServiceProvider?[])[_one, _two])
            {
                if (instance is not null)
                {
                    await instance.DisposeAsync();
                }
            }

            await database.DisposeAsync();
        }

        private async Task<List<string>> TextAsync(TenantId tenant, string query)
        {
            await using var connection = await database.OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = query;
            await using var reader = await command.ExecuteReaderAsync(Token);
            var values = new List<string>();
            while (await reader.ReadAsync(Token))
            {
                values.Add(reader.GetString(0));
            }

            return values;
        }

        public static async Task<Result<TResult>> SendAsync<TResult>(ServiceProvider instance, TenantId tenant, ICommand<TResult> command)
        {
            using var tenantScope = TenantScope.Begin(tenant);
            await using var scope = instance.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
        }

        // An instance of the worker over the database: its own services and connections, the clock and the files of the test.
        private ServiceProvider Instance() => TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddLogging(logging => logging.AddProvider(Logs).SetMinimumLevel(LogLevel.Trace));
            services.AddMetrics();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IImportValidationJobs>(Jobs);
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddComplianceModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
            services.AddSingleton<IImportBlobStore>(Files);
            // The switch of the environment as the policy in force reads it (06, Política vigente); on in this world, turned off by the tests that need it.
            services.AddSingleton<IOptions<ImportOptions>>(Options.Create(Switch));

            // The audit of the host, failing on demand.
            var audit = services.Last(static service => service.ServiceType == typeof(IAuditTrail));
            services.Remove(audit);
            services.AddScoped<IAuditTrail>(provider => new SwitchedAudit((IAuditTrail)ActivatorUtilities.CreateInstance(provider, audit.ImplementationType!), this));

            // Who confirms and the agreement of the tenant as the test sets them (the identity schema is not in this database): since 9g-3b-1 the
            // confirmation revalidates both at each take.
            services.RemoveAll<IPersonAccess>();
            services.AddSingleton<IPersonAccess>(Authors);
            services.RemoveAll<IDpaStatus>();
            services.AddSingleton<IDpaStatus>(Authors);

            // No path of the imports under test may ask the legal holds: any question is counted and fails.
            services.RemoveAll<ILegalHoldQueries>();
            services.AddSingleton<ILegalHoldQueries>(Holds);
        });
    }

    /// <summary>The legal holds as a query that is not available: each question is counted and fails.</summary>
    private sealed class UnavailableHolds : ILegalHoldQueries
    {
        private int _asked;

        public int Asked => Volatile.Read(ref _asked);

        public ValueTask<LegalHoldVerdict> IsHeldAsync(
            TenantId tenant, PersonalDataSubject subject, DataCategory category, NodaTime.DateInterval? dataDays, CancellationToken cancellationToken) =>
            throw Unavailable();

        public ValueTask<bool> HasAnyHoldAsync(TenantId tenant, CancellationToken cancellationToken) => throw Unavailable();

        private InvalidOperationException Unavailable()
        {
            Interlocked.Increment(ref _asked);
            return new InvalidOperationException("The legal holds are not available.");
        }
    }

    /// <summary>The audit of the host, or a failure while <see cref="World.FailAudit"/>.</summary>
    private sealed class SwitchedAudit(IAuditTrail inner, World world) : IAuditTrail
    {
        public Task<long> RecordAsync(AuditRecord record, CancellationToken cancellationToken) =>
            world.FailAudit ? throw new InvalidOperationException("The audit log is not available.") : inner.RecordAsync(record, cancellationToken);
    }

    /// <summary>The dispatcher of the job, whose abandon fails while <see cref="World.FailAbandon"/>.</summary>
    private sealed class Abandons(IDispatcher inner, World world) : IDispatcher
    {
        public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken) =>
            world.FailAbandon && command is AbandonImportValidationCommand
                ? throw new InvalidOperationException("SQL is not available.")
                : inner.Send(command, cancellationToken);

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => inner.Query(query, cancellationToken);
    }

    /// <summary>What the modules and the job log, with the values of its state and its exception, as text (TST-076).</summary>
    private sealed class Logs : ILoggerProvider
    {
        private readonly List<string> _entries = [];

        public string Text()
        {
            lock (_entries)
            {
                return string.Join('\n', _entries);
            }
        }

        /// <summary>
        /// No entry carries a name, a number, an RFC of the file or the path of its blob (TST-076: no personal data in logs), and something was logged at
        /// all.
        /// </summary>
        public void ShouldNotLeak(Files files, params string[] values)
        {
            var text = Text();
            text.ShouldNotBeEmpty();
            foreach (var value in (string[])["Ana", "Zamora", .. values, .. files.Paths.Values])
            {
                text.ShouldNotContain(value, Case.Sensitive);
            }

            text.ShouldNotContain("ALF990101AB1", Case.Insensitive);
            Regex.IsMatch(text, @"\bE-\d{3}\b").ShouldBeFalse("no employee number of the file");
        }

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private void Add(string entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        private sealed class Logger(Logs logs) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(';', pairs.Select(static pair => $"{pair.Key}={pair.Value}")) : string.Empty;
                logs.Add($"{logLevel}|{eventId.Id}|{formatter(state, exception)}|{values}|{exception}");
            }
        }
    }

    /// <summary>The jobs of the imports, recorded instead of given to Hangfire: what each run scheduled and for when.</summary>
    private sealed class Jobs : IImportValidationJobs
    {
        private readonly List<(Guid Import, DateTimeOffset At)> _scheduled = [];

        /// <summary>Whether scheduling fails (Hangfire's storage not answering).</summary>
        public bool FailSchedule { get; set; }

        public IReadOnlyList<(Guid Import, DateTimeOffset At)> Scheduled
        {
            get
            {
                lock (_scheduled)
                {
                    return [.. _scheduled];
                }
            }
        }

        public void Enqueue(TenantId tenant, Guid importId)
        {
        }

        public void Schedule(TenantId tenant, Guid importId, DateTimeOffset at)
        {
            if (FailSchedule)
            {
                throw new InvalidOperationException("The storage of Hangfire is not available.");
            }

            lock (_scheduled)
            {
                _scheduled.Add((importId, at));
            }
        }
    }

    /// <summary>The clock of the test; its timers are the ones of the system.</summary>
    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>The container of the imports, in memory: what the worker reads, and a Storage that fails on demand.</summary>
    private sealed class Files : IImportBlobStore
    {
        private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

        public ConcurrentDictionary<Guid, string> Paths { get; } = new();

        public bool FailReads { get; set; }

        public void Put(string path, byte[] content) => _blobs[path] = content;

        public void Remove(Guid job) => _blobs.TryRemove(Paths[job], out _);

        public bool Exists(Guid job) => _blobs.ContainsKey(Paths[job]);

        public void Replace(Guid job, byte[] content) => _blobs[Paths[job]] = content;

        public string NewPath() => throw new NotSupportedException();

        public IImportBlobUpload Start(string path) => throw new NotSupportedException();

        public Task<byte[]?> ReadAsync(string path, long maxBytes, CancellationToken cancellationToken) =>
            FailReads
                ? throw new IOException("Storage is not available.")
                : Task.FromResult(_blobs.TryGetValue(path, out var content) ? content : null);

        public Task DeleteAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
