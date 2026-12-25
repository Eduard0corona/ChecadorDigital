using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance;
using Jornada.Modules.Organization;
using Jornada.Modules.Organization.Importing;
using Jornada.Modules.Platform;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The validation of the imports against SQL Server with a controlled clock (06 ENT-ImportJob: Transiciones, Turno por tenant, Orden de toma, Retomas
/// acotadas, Validación interrumpida; 07 §1.7 and §1.11; 05 §9.2; BLK-F1-009 part 9f-2b):
/// <list type="bullet">
///   <item>an upload goes <c>Uploaded</c> → <c>Validating</c> → <c>Validated</c> with its rows, its keys and its counts, audited, and asks for the next;</item>
///   <item>a file that cannot be read or is not the one uploaded fails with its reason, row 1 and the audit, and releases the turn;</item>
///   <item>one import of the tenant at a time, across two instances, in the order of the turn, and a delivery repeated ends without effects;</item>
///   <item>a fallen attempt is taken back with its partial rows deleted, the stale attempt writes nothing, and past the limit the validation fails;</item>
///   <item>a failure that may heal gives the turn up at once, so the retry takes it back;</item>
///   <item>another tenant neither sees nor waits.</item>
/// </list>
/// </summary>
public sealed class ImportValidationTests(SqlServerFixture sql)
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 18, 0, 0, TimeSpan.Zero);
    private static readonly Guid Alfa = Guid.Parse("0199d000-0000-7000-8000-0000000000a1");

    private const string Header = "numero_empleado,rfc_razon_social,nombre,primer_apellido,fecha_ingreso,periodicidad_pago,centro,area,jefe_numero_empleado";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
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

        // Delivered again: it ends without effects.
        (await world.RunAsync(world.Two, TestDatabase.TenantA, first)).ShouldBe("Validated");
        (await world.AuditAsync(TestDatabase.TenantA, first)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RF_ADM_007_a_file_missing_changed_or_unreadable_fails_with_its_reason_in_row_1_and_the_audit_and_releases_the_turn()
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

        foreach (var (job, code) in new[] { (missing, "ImportFileMissing"), (changed, "ImportFileChanged"), (unreadable, "ImportUnknownColumn") })
        {
            var row = (await world.RowsAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem();
            (row.Number, row.Status, row.HasKey).ShouldBe((1, "Error", false));
            JsonDocument.Parse(row.Errors!).RootElement[0].GetProperty("code").GetString().ShouldBe(code);
            JsonDocument.Parse((await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Scope).RootElement.GetProperty("reason").GetString()
                .ShouldBe(code);
            (await world.JobAsync(TestDatabase.TenantA, job)).ShouldBe((0, 0, 0, (short)0, false));
        }

        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([changed, unreadable], ignoreOrder: true, "each failure released the turn to the next one");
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
        await world.ScalarAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET LastProgressAtUtc = '{T0:yyyy-MM-ddTHH:mm:ss}' WHERE Id = '{job}'; SELECT @@ROWCOUNT;");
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
        (await world.RowsAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        JsonDocument.Parse((await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Scope).RootElement.GetProperty("reason").GetString()
            .ShouldBe("RetriesExhausted");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([next]);
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, next)).Outcome.ShouldBe(ImportTurnOutcome.Taken);
    }

    [Fact]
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

    private sealed class World(TestDatabase database) : IAsyncDisposable
    {
        public ManualTime Clock { get; } = new(T0);

        public Files Files { get; } = new();

        public Jobs Jobs { get; } = new();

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
                    services.GetRequiredService<IDispatcher>(),
                    services,
                    Jobs,
                    Clock,
                    services.GetRequiredService<IOptions<ImportTurnOptions>>(),
                    NullLogger<ImportValidationJob>.Instance);
                await validation.RunAsync(tenant, job, Token);
            }

            return await StatusAsync(tenant, job);
        }

        public static Task<ImportValidationTurn> TakeAsync(ServiceProvider instance, TenantId tenant, Guid job) =>
            SendAsync(instance, tenant, new TakeImportValidationTurnCommand(job)).ContinueWith(static task => task.Result.Value!, TaskScheduler.Default);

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

        private static async Task<Result<TResult>> SendAsync<TResult>(ServiceProvider instance, TenantId tenant, ICommand<TResult> command)
        {
            using var tenantScope = TenantScope.Begin(tenant);
            await using var scope = instance.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
        }

        // An instance of the worker over the database: its own services and connections, the clock and the files of the test.
        private ServiceProvider Instance() => TestDatabase.BuildServices(database.ConnectionString, services =>
        {
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddLogging();
            services.AddMetrics();
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IImportValidationJobs>(Jobs);
            services.AddPlatformModule();
            services.AddOrganizationModule();
            services.AddComplianceModule();
            services.AddAuditLogOfTheHost();
            services.AddJornadaEncryption(new ConfigurationBuilder().Build(), new HostingEnvironment { EnvironmentName = Environments.Development });
            services.AddSingleton<IImportBlobStore>(Files);
        });
    }

    /// <summary>The jobs of the imports, recorded instead of given to Hangfire: what each run scheduled and for when.</summary>
    private sealed class Jobs : IImportValidationJobs
    {
        private readonly List<(Guid Import, DateTimeOffset At)> _scheduled = [];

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
