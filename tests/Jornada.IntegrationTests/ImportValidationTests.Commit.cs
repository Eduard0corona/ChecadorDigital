using System.Text;
using System.Text.Json;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Contracts.Dpa;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The consumer of the confirmation, <c>ImportCommitJob</c>, against SQL Server with a controlled clock (06 ENT-ImportJob: Turno por tenant, Orden de toma,
/// Retomas acotadas, Detención en <c>Committing</c>; 05 §9.2; BLK-F1-009 parts 9g-3a and 9g-3b-1):
/// <list type="bullet">
///   <item>it takes the turn in the order of 06: what waits since earlier across kinds and resumptions, and among the confirmations never taken the lowest
///   <c>AdmissionSequence</c>, whatever their clocks; when it is another's turn it asks for that job;</item>
///   <item>a row it cannot apply in this cut (here, one that names a direct manager; 9g-3b-1) halts the confirmation with <c>ApplyNotAvailable</c> before
///   any effect, audited by the system, with the turn released and the next import asked for; never <c>Failed</c> nor a receipt (the application itself is
///   in <c>ImportValidationTests.Apply.cs</c>);</item>
///   <item>a fallen attempt is taken back with its count, the stale attempt changes nothing, and past the limit the confirmation halts with
///   <c>RetriesExhausted</c> (never <c>Failed</c>: the proof of zero effects is part 9g-3b-2);</item>
///   <item>the halt is one transaction with its audit and the request of the next; a failure gives the turn up and schedules the take back;</item>
///   <item>two instances never hold the turn at once, another tenant neither sees nor waits, and the maintenance asks again for a fallen confirmation;</item>
///   <item>no log carries a value of the file nor its path (TST-076).</item>
/// </list>
/// </summary>
public sealed partial class ImportValidationTests
{
    [Fact]
    [Trait("TST", "TST-076")]
    public async Task RF_ADM_007_a_confirmation_takes_its_turn_in_the_order_of_06_and_halts_with_apply_not_available_without_any_effect_and_asks_for_the_next()
    {
        await using var world = await WorldAsync();

        // An upload that waits since before everything, three confirmations never taken whose clocks invert their positions (ADR-015), and a later upload.
        var early = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(-1), File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var c1 = await world.CommittingAsync(TestDatabase.TenantA, sequence: 1, queuedAt: T0.AddMinutes(3), "E-101");
        var c2 = await world.CommittingAsync(TestDatabase.TenantA, sequence: 2, queuedAt: T0.AddMinutes(1), "E-102");
        var c3 = await world.CommittingAsync(TestDatabase.TenantA, sequence: 3, queuedAt: T0.AddMinutes(2), "E-103");
        var late = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(5), File("E-005,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        // What waits since earlier goes first across kinds: the upload. The confirmation delivered first takes nothing and asks for its validation.
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).ShouldBe(new CommitState("Committing", null, false, 0, 0));
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([early]);
        (await world.RunAsync(world.One, TestDatabase.TenantA, early)).ShouldBe("Validated");

        // Its end releases the turn to the set of the confirmations never taken (it waits since T0 + 1 min, before the later upload), and inside it to the
        // lowest position, not to the earliest clock: ImportCommitRequestedV1 of c1 (06, Orden de toma).
        (await world.CommitRequestedAsync(TestDatabase.TenantA)).ShouldBe([c1]);

        // c2 delivered: not its turn although its clock is the earliest; it asks for c1 again.
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, c2)).ShouldBe(new CommitState("Committing", null, false, 0, 0));
        (await world.CommitRequestedAsync(TestDatabase.TenantA)).ShouldBe([c1, c1]);

        // c1 takes it and, its row naming a direct manager (not applied by 9g-3b-1), halts before any effect: no row applied, its rows as they were, the
        // turn released, one ImportCommitHalted by the system, and the next asked for.
        world.Clock.Now = T0.AddMinutes(20);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).ShouldBe(new CommitState("Committing", "ApplyNotAvailable", false, 0, 0));
        (await world.HaltedAtAsync(TestDatabase.TenantA, c1)).ShouldBe(world.Clock.Now.UtcDateTime);
        (await world.RowsAsync(TestDatabase.TenantA, c1)).Select(static row => (row.Number, row.Status)).ShouldBe([(2, "Valid"), (3, "Error")]);
        var (action, scope) = (await world.AuditAsync(TestDatabase.TenantA, c1)).ShouldHaveSingleItem();
        action.ShouldBe("ImportCommitHalted");
        var payload = JsonDocument.Parse(scope).RootElement;
        (payload.GetProperty("reason").GetString(), payload.GetProperty("appliedRows").GetInt32()).ShouldBe(("ApplyNotAvailable", 0));
        payload.EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal).ShouldBe(["appliedRows", "reason"]);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportCommitHalted' AND (ActorKind <> 'System' OR ActorUserId IS NOT NULL);"))
            .ShouldBe(0, "the actor is the system");
        (await world.CommitRequestedAsync(TestDatabase.TenantA)).ShouldBe([c1, c1, c2], "its halt asks for the next position");

        // Then c2 and c3 in their positions, and after the last confirmation the later upload.
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, c2)).HaltReason.ShouldBe("ApplyNotAvailable");
        (await world.CommitRequestedAsync(TestDatabase.TenantA)).ShouldBe([c1, c1, c2, c3]);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c3)).HaltReason.ShouldBe("ApplyNotAvailable");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([early, late]);

        // Delivered again, a halted confirmation is not advanced (06: only a resumption takes it out): nothing changes.
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, c1)).HaltReason.ShouldBe("ApplyNotAvailable");
        (await world.AuditAsync(TestDatabase.TenantA, c1)).Count.ShouldBe(1);

        // Never Committed, Failed nor a receipt in this cut; no row applied nor isolated.
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob WHERE Status IN ('Committed', 'Failed') OR FailureCode IS NOT NULL;")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJobRow WHERE Status IN ('Applied', 'Isolated');")).ShouldBe(0);
        world.Logs.Text().ShouldContain("|3924|");
        world.Logs.ShouldNotLeak(world.Files, "E-101", "E-102", "E-103");
    }

    [Fact]
    public async Task RF_ADM_007_a_resumed_confirmation_competes_with_its_own_turn_and_never_with_its_position_among_those_never_taken()
    {
        await using var world = await WorldAsync();

        // c1 was admitted first (position 1) and resumed later (its turn of its own, T0 + 10 min); c2 was never taken and waits since T0 + 5 min.
        var c1 = await world.CommittingAsync(TestDatabase.TenantA, sequence: 1, queuedAt: T0.AddMinutes(10), "E-101", resumed: true);
        var c2 = await world.CommittingAsync(TestDatabase.TenantA, sequence: 2, queuedAt: T0.AddMinutes(5), "E-102");

        // The resumed one keeps its precedence against conflicts but not its priority by age (06, Orden de toma): c2 goes first.
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).ShouldBe(new CommitState("Committing", null, false, 0, 0));
        (await world.CommitRequestedAsync(TestDatabase.TenantA)).ShouldBe([c2]);
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c2)).HaltReason.ShouldBe("ApplyNotAvailable");
        (await world.CommitRequestedAsync(TestDatabase.TenantA)).ShouldBe([c2, c1]);

        // Then c1, taken with its count at 0 (it waited without an attempt) and halted again.
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET RetakeCount = 2 WHERE Id = '{c1}';");
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).ShouldBe(new CommitState("Committing", "ApplyNotAvailable", false, 0, 0));
    }

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task RF_ADM_007_a_fallen_attempt_of_confirmation_is_taken_back_with_its_count_and_past_the_limit_fails_with_retries_exhausted_without_effects()
    {
        await using var world = await WorldAsync();
        var job = await world.CommittingAsync(TestDatabase.TenantA, sequence: 1, queuedAt: T0, "E-101");
        var next = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-002,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        // Taken, and its worker falls without giving the turn up.
        var first = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job);
        (first.Outcome, first.RetakeCount).ShouldBe((ImportCommitTurnOutcome.Taken, 0));

        // A delivery within its deadline neither takes it nor counts a retake: the job schedules itself for when the attempt falls (+ the margin).
        world.Clock.Now = T0.AddMinutes(9);
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", null, true, 0, 0));
        world.CommitJobs.Scheduled.ShouldBe([(job, T0.AddMinutes(10) + ImportValidationJob.RetakeMargin)]);
        (await World.TakeCommitAsync(world.Two, TestDatabase.TenantA, next)).Outcome.ShouldBe(ImportCommitTurnOutcome.NothingToDo, "an upload is not a confirmation");
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, next)).Outcome.ShouldBe(ImportTurnOutcome.NotItsTurn, "the confirmation holds the turn");

        // Past the deadline: taken back with RetakeCount 1; the stale attempt can no longer halt it.
        var attempt = first.AttemptId!.Value;
        for (var retake = 1; retake <= 3; retake++)
        {
            world.Clock.Now = T0.AddMinutes(10 * retake);
            var taken = await World.TakeCommitAsync(retake % 2 == 0 ? world.One : world.Two, TestDatabase.TenantA, job);
            (taken.Outcome, taken.RetakeCount).ShouldBe((ImportCommitTurnOutcome.Retaken, retake));
            (await World.HaltAsync(world.One, TestDatabase.TenantA, job, attempt, ImportHaltReasons.ApplyNotAvailable)).Error!.Code
                .ShouldBe(ImportValidationRules.AttemptLostCode, "the stale attempt changes nothing");
            attempt = taken.AttemptId!.Value;
        }

        (await world.StateAsync(TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", null, true, 3, 0));
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();

        // The fourth fall goes past the limit (3): the take does not take it. Nothing applied, nothing isolated and nothing marked with the job, so with
        // the zero effects proven in that same transaction it fails with RetriesExhausted (06, Fallo de la confirmación; P-10): FailureCode, no halt,
        // ImportCommitFailed once, its rows kept, the turn let go and the next asked for.
        world.Clock.Now = T0.AddMinutes(40);
        (await World.TakeCommitAsync(world.Two, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportCommitTurnOutcome.Halted);
        (await world.StateAsync(TestDatabase.TenantA, job)).ShouldBe(new CommitState("Failed", null, false, 3, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBe("RetriesExhausted");
        var (action, scope) = (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem();
        (action, JsonDocument.Parse(scope).RootElement.GetProperty("reason").GetString()).ShouldBe(("ImportCommitFailed", "RetriesExhausted"));
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND HaltedAtUtc IS NULL AND ProvenanceVersion = 1 AND AdmissionSequence = 1;"))
            .ShouldBe(1, "no halt; the admission and its coverage unchanged");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportReceipt;")).ShouldBe(0);
        (await world.RowsAsync(TestDatabase.TenantA, job)).Count.ShouldBe(2, "the rows stay (P-10)");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([next]);
        (await World.HaltAsync(world.One, TestDatabase.TenantA, job, attempt, ImportHaltReasons.ApplyNotAvailable)).Error!.Code
            .ShouldBe(ImportValidationRules.AttemptLostCode, "the last attempt neither");
        (await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportCommitTurnOutcome.NothingToDo, "failed: nothing to do");
        world.Logs.Text().ShouldContain("|3929|", customMessage: "retakes exhausted that failed log a failure (MAJOR 5073244914 of #574)");
        world.Logs.Text().ShouldNotContain("|3922|");
        world.Logs.ShouldNotLeak(world.Files, "E-101");
    }

    [Fact]
    public async Task RF_ADM_007_retakes_exhausted_with_the_policy_revoked_halt_with_its_reason_and_log_it_and_the_switch_off_halts_the_take()
    {
        await using var world = await WorldAsync();
        var job = await world.CommittingAsync(TestDatabase.TenantA, sequence: 1, queuedAt: T0, "E-101");
        (await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportCommitTurnOutcome.Taken);
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET RetakeCount = 3 WHERE Id = '{job}';");

        // Past the limit without effects, but the agreement is no longer in force: a block of policy halts, never Failed, with its own reason in the row,
        // the audit and the alert (3930), never 3929 nor 3922 (06, Política vigente; MINOR 5073452139 and owner technical review 8149211257 on #574).
        world.Clock.Now = T0.AddMinutes(40);
        world.Authors.DpaAccepted = false;
        (await World.TakeCommitAsync(world.Two, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportCommitTurnOutcome.Halted);
        world.Authors.DpaAccepted = true;
        (await world.StateAsync(TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", "DpaNotAccepted", false, 3, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBeNull();
        world.Logs.Text().ShouldContain("|3930|");
        world.Logs.Text().ShouldContain("DpaNotAccepted");
        world.Logs.Text().ShouldNotContain("|3929|");
        world.Logs.Text().ShouldNotContain("|3922|");

        // The switch of the environment off: the take of a confirmation halts before any effect (06, Política vigente: also at the take).
        // A valid file that would otherwise be committed.
        var other = await world.ValidatedAsync(TestDatabase.TenantA, T0.AddMinutes(41), Header, "E-777,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,");
        await world.AdmitAsync(TestDatabase.TenantA, other, 2, "ValidOnly");
        world.Switch.Enabled = false;
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, other)).ShouldBe(new CommitState("Committing", "ApplyNotAvailable", false, 0, 0));
        world.Switch.Enabled = true;
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.Employee WHERE SourceImportJobId = '{other}';")).ShouldBe(0, "no effect");
    }

    [Fact]
    public async Task RF_ADM_007_the_halt_is_one_transaction_with_its_audit_and_the_next_and_a_failure_gives_the_turn_up_and_schedules_the_take_back()
    {
        await using var world = await WorldAsync();
        var job = await world.CommittingAsync(TestDatabase.TenantA, sequence: 1, queuedAt: T0, "E-101");
        var next = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-002,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        // A halt outside the closed list is never written.
        var taken = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job);
        await Should.ThrowAsync<ArgumentOutOfRangeException>(() => World.HaltAsync(world.One, TestDatabase.TenantA, job, taken.AttemptId!.Value, "El archivo ana.csv"));

        // The audit fails: the halt goes back with it and the next is not asked for. The job gives its turn up (its progress cleared) and schedules its
        // take back a minute later.
        world.FailAudit = true;
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET AttemptId = NULL WHERE Id = '{job}';");
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", null, true, 0, 0));
        world.FailAudit = false;
        (await world.HaltedAtAsync(TestDatabase.TenantA, job)).ShouldBeNull();
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND LastProgressAtUtc IS NULL;")).ShouldBe(1, "the turn given up");
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBeEmpty();
        world.CommitJobs.Scheduled.ShouldBe([(job, T0 + ImportValidationJob.RetakeDelays[0])]);

        // That run takes it back at once (one more retake) and halts it, with its audit and the next asked for, in one transaction.
        world.Clock.Now = T0.AddMinutes(1);
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", "ApplyNotAvailable", false, 1, 0));
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Action.ShouldBe("ImportCommitHalted");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([next]);

        // When giving the turn up does not answer either, the run throws (Hangfire retries it) and the attempt keeps its turn until its deadline.
        var other = await world.CommittingAsync(TestDatabase.TenantA, sequence: 2, queuedAt: T0, "E-102");
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET Status = 'Validated' WHERE Id = '{next}';");
        (world.FailAudit, world.FailAbandon) = (true, true);
        await Should.ThrowAsync<ImportCommitNotFinishedException>(() => world.RunCommitAsync(world.One, TestDatabase.TenantA, other));
        (world.FailAudit, world.FailAbandon) = (false, false);
        (await world.StateAsync(TestDatabase.TenantA, other)).ShouldBe(new CommitState("Committing", null, true, 0, 0));
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, other)).HasAttempt.ShouldBeTrue("within its deadline it is in progress");
        world.CommitJobs.Scheduled[^1].ShouldBe((other, T0.AddMinutes(11) + ImportValidationJob.RetakeMargin));
    }

    [Fact]
    public async Task RF_ADM_007_a_halt_keeps_the_rows_applied_and_the_last_progress_and_audits_the_rows_applied()
    {
        // Review of #557 (MINOR 5064535517): a halt after progress keeps AppliedRows and LastProgressAtUtc (06: "conserva ... los efectos y el progreso") and
        // its audit carries the rows applied, not 0.
        await using var world = await WorldAsync();
        var job = await world.CommittingAsync(TestDatabase.TenantA, sequence: 1, queuedAt: T0, "E-101");
        var taken = await World.TakeCommitAsync(world.One, TestDatabase.TenantA, job);
        var progress = new DateTime(2026, 12, 25, 18, 3, 7, DateTimeKind.Utc);
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET AppliedRows = 1, LastProgressAtUtc = '2026-12-25T18:03:07' WHERE Id = '{job}';");

        world.Clock.Now = T0.AddMinutes(5);
        (await World.HaltAsync(world.One, TestDatabase.TenantA, job, taken.AttemptId!.Value, ImportHaltReasons.ApplyNotAvailable)).Value.End.ShouldBe(ImportCommitEnd.Halted);
        (await world.StateAsync(TestDatabase.TenantA, job)).ShouldBe(new CommitState("Committing", "ApplyNotAvailable", false, 0, 1));
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND LastProgressAtUtc = '{progress:yyyy-MM-ddTHH:mm:ss}';"))
            .ShouldBe(1, "the halt keeps the last progress");
        var payload = JsonDocument.Parse((await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem().Scope).RootElement;
        (payload.GetProperty("reason").GetString(), payload.GetProperty("appliedRows").GetInt32()).ShouldBe(("ApplyNotAvailable", 1));
    }

    [Fact]
    public async Task RF_ADM_007_two_instances_never_hold_the_turn_for_two_confirmations_and_another_tenant_neither_sees_nor_waits_and_maintenance_asks_again()
    {
        await using var world = await WorldAsync();
        var c1 = await world.CommittingAsync(TestDatabase.TenantA, sequence: 1, queuedAt: T0.AddMinutes(1), "E-101");
        var c2 = await world.CommittingAsync(TestDatabase.TenantA, sequence: 2, queuedAt: T0, "E-102");
        var ofB = await world.CommittingAsync(TestDatabase.TenantB, sequence: 1, queuedAt: T0, "E-201");

        // In B the job of A does not exist (without isolation B would take it): nothing changes in A.
        (await World.TakeCommitAsync(world.Two, TestDatabase.TenantB, c1)).Outcome.ShouldBe(ImportCommitTurnOutcome.NothingToDo);
        (await world.StateAsync(TestDatabase.TenantA, c1)).ShouldBe(new CommitState("Committing", null, false, 0, 0));

        // Four takes at once from two instances over the two confirmations of A: exactly one holds, the lowest position.
        var takes = await Task.WhenAll(
            World.TakeCommitAsync(world.One, TestDatabase.TenantA, c1),
            World.TakeCommitAsync(world.Two, TestDatabase.TenantA, c1),
            World.TakeCommitAsync(world.Two, TestDatabase.TenantA, c2),
            World.TakeCommitAsync(world.One, TestDatabase.TenantA, c2));
        takes.Count(static take => take.Holds).ShouldBe(1);
        takes.Take(2).Count(static take => take.Holds).ShouldBe(1, "c1 has the lowest AdmissionSequence");
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob WHERE AttemptId IS NOT NULL;")).ShouldBe(1);

        // The confirmation of A in progress does not hold the turn of B. B has no employer with that RFC: revalidated against B, its row is no longer valid
        // and no row applies (never a row of A); with the zero effects proven, B fails with NoRowApplied (06, Fallo de la confirmación; P-10).
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantB, ofB)).ShouldBe(new CommitState("Failed", null, false, 0, 0));
        (await world.FailureCodeAsync(TestDatabase.TenantB, ofB)).ShouldBe("NoRowApplied");
        (await world.RowsAsync(TestDatabase.TenantB, ofB)).Select(static row => row.Status).ShouldBe(["Error", "Error"]);
        (await world.CommitRequestedAsync(TestDatabase.TenantB)).ShouldBeEmpty();

        // The worker of c1 falls and its runs are lost. Within the deadline the maintenance asks for nothing; past it, it asks for the job of the turn (06:
        // "vigila las confirmaciones tomadas sin avance ... y, de respaldo, los jobs que esperan turno"). Once taken, c1 left the set of those never taken
        // and competes with its own wait (T0 + 1 min), so c2, waiting since T0, goes first (06, Orden de toma); then c1 is taken back. Never a halted one.
        var asked = (await world.CommitRequestedAsync(TestDatabase.TenantA)).Count;
        world.Clock.Now = T0.AddMinutes(9);
        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(0, 0, null), "in progress: nothing to ask for");
        world.Clock.Now = T0.AddMinutes(11);
        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(0, 0, c2));
        (await world.RunCommitAsync(world.Two, TestDatabase.TenantA, c2)).ShouldBe(new CommitState("Committing", "ApplyNotAvailable", false, 0, 0));
        (await world.RunCommitAsync(world.One, TestDatabase.TenantA, c1)).ShouldBe(new CommitState("Committing", "ApplyNotAvailable", false, 1, 0));
        (await world.CommitRequestedAsync(TestDatabase.TenantA)).Skip(asked).ShouldBe([c2, c1], "the maintenance asked for c2, and its halt for c1");
        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(0, 0, null), "halted ones neither hold nor wait");
    }

    /// <summary>What the confirmation leaves on a job: its state, its halt, whether an attempt holds it, its retakes and its rows applied.</summary>
    private sealed record CommitState(string Status, string? HaltReason, bool HasAttempt, short Retakes, int AppliedRows);

    private sealed partial class World
    {
        public CommitJobs CommitJobs { get; } = new();

        /// <summary>The applications of a row sent by the commit jobs.</summary>
        public int RowsSent { get; set; }

        /// <summary>The application of a row (counted by <see cref="RowsSent"/>) that fails; 0 for none.</summary>
        public int FailApplyAt { get; set; }

        /// <summary>
        /// A confirmation admitted at <paramref name="queuedAt"/> with its position (as <c>POST /imports/{id}/commit</c> leaves it, 9g-1), with the two rows
        /// of its validation: row 2 valid with its key (<c>import-key/v1</c>), whose worker names the direct manager J-001, so the confirmation halts with
        /// <c>ApplyNotAvailable</c> before any effect (9g-3b-1 does not apply managers), and row 3 with an error (an RFC the organization does not have);
        /// <paramref name="resumed"/> as a resumption leaves it (9g-2). The admission fixes the coverage of this writer (9g-3b-2a), so the fence of
        /// version (9g-3b-2b) lets it reach its own halt.
        /// </summary>
        public async Task<Guid> CommittingAsync(TenantId tenant, long sequence, DateTimeOffset queuedAt, string number, bool resumed = false)
        {
            var job = await UploadAsync(
                tenant, queuedAt, File($"{number},ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,J-001", $"X{number},ZZZ990101AB1,Eva,Luna,2026-01-01,mensual,CDMX-01,,"));
            var key = Convert.ToHexString(ImportBusinessKey.Employees(tenant, Alfa, number));
            await ExecuteAsync(tenant, $"""
                UPDATE org.ImportJob SET Status = 'Validated', TotalRows = 2, ValidRows = 1, ErrorRows = 1 WHERE Id = '{job}';
                UPDATE org.ImportJob SET Status = 'Committing', CommitMode = 'ValidOnly',
                    CommitRequestedByUserId = NEWID(), CommitRequestedAtUtc = QueuedAtUtc, AdmissionSequence = {sequence},
                    CommitResumedByUserId = {(resumed ? "NEWID()" : "NULL")}, ProvenanceVersion = {ImportVocabulary.ProvenanceVersion}
                WHERE Id = '{job}' AND Status = 'Validated';
                INSERT INTO org.ImportJobRow (TenantId, ImportJobId, RowNumber, Status, BusinessKeySha256, ErrorsJson)
                VALUES ('{tenant.Value}', '{job}', 2, 'Valid', 0x{key}, NULL), ('{tenant.Value}', '{job}', 3, 'Error', NULL, NULL);
                """);
            return job;
        }

        /// <summary>A job of <paramref name="lines"/> (over <paramref name="header"/>) uploaded at <paramref name="queuedAt"/> and validated by the real job.</summary>
        public async Task<Guid> ValidatedAsync(TenantId tenant, DateTimeOffset queuedAt, string header, params string[] lines)
        {
            var job = await UploadAsync(tenant, queuedAt, Encoding.UTF8.GetBytes(header + "\n" + string.Join('\n', lines) + "\n"));
            (await RunAsync(One, tenant, job)).ShouldBe("Validated");
            return job;
        }

        /// <summary>
        /// A validated job admitted with <paramref name="mode"/> and its position, as <c>POST /imports/{id}/commit</c> leaves it (9g-1), with the coverage
        /// <paramref name="coverage"/>: by default that of this writer; null as a writer before 9g-3b-2a would have admitted it; another version as a later
        /// writer would (MINOR 5072136539 of #569).
        /// </summary>
        public Task AdmitAsync(TenantId tenant, Guid job, long sequence, string mode, byte? coverage = ImportVocabulary.ProvenanceVersion) =>
            ExecuteAsync(tenant, $"""
                UPDATE org.ImportJob SET Status = 'Committing', CommitMode = '{mode}', CommitRequestedByUserId = NEWID(),
                    CommitRequestedAtUtc = QueuedAtUtc, AdmissionSequence = {sequence}, ProvenanceVersion = {(coverage is { } value ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")}
                WHERE Id = '{job}' AND Status = 'Validated';
                """);

        // ImportCommitJob as the worker runs it, inside its tenant (TenantJobFilter); what it leaves.
        public async Task<CommitState> RunCommitAsync(ServiceProvider instance, TenantId tenant, Guid job)
        {
            using (TenantScope.Begin(tenant))
            {
                await using var scope = instance.CreateAsyncScope();
                var services = scope.ServiceProvider;
                await new ImportCommitJob(
                        new CommitAbandons(services.GetRequiredService<IDispatcher>(), this),
                        services,
                        CommitJobs,
                        Clock,
                        services.GetRequiredService<ILogger<ImportCommitJob>>())
                    .RunAsync(tenant, job, Token);
            }

            return await StateAsync(tenant, job);
        }

        public static Task<ImportCommitTurn> TakeCommitAsync(ServiceProvider instance, TenantId tenant, Guid job) =>
            SendAsync(instance, tenant, new TakeImportCommitTurnCommand(job)).ContinueWith(static task => task.Result.Value!, TaskScheduler.Default);

        public static Task<Result<ImportCommitEnded>> HaltAsync(ServiceProvider instance, TenantId tenant, Guid job, Guid attempt, string reason) =>
            SendAsync(instance, tenant, new HaltImportCommitCommand(job, attempt, reason));

        public async Task<CommitState> StateAsync(TenantId tenant, Guid job)
        {
            await using var connection = await OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT Status, HaltReason, CASE WHEN AttemptId IS NULL THEN 0 ELSE 1 END, RetakeCount, AppliedRows FROM org.ImportJob WHERE Id = '{job}';";
            await using var reader = await command.ExecuteReaderAsync(Token);
            (await reader.ReadAsync(Token)).ShouldBeTrue();
            return new CommitState(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1), reader.GetInt32(2) == 1, reader.GetInt16(3), reader.GetInt32(4));
        }

        public async Task<DateTime?> HaltedAtAsync(TenantId tenant, Guid job)
        {
            await using var connection = await OpenAsync(tenant);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT HaltedAtUtc FROM org.ImportJob WHERE Id = '{job}';";
            return await command.ExecuteScalarAsync(Token) is DateTime value ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : null;
        }

        // The confirmations asked for through the outbox, in the order they were written.
        public async Task<List<Guid>> CommitRequestedAsync(TenantId tenant) =>
            [
                .. (await TextAsync(tenant, "SELECT PayloadJson FROM outbox.OutboxMessage WHERE Type = 'ImportCommitRequestedV1' ORDER BY Id;"))
                    .Select(static payload => JsonDocument.Parse(payload).RootElement.GetProperty("importJobId").GetGuid()),
            ];
    }

    /// <summary>
    /// The dispatcher of the commit job, whose abandon fails while <see cref="World.FailAbandon"/>, and whose application of a row fails once its count
    /// reaches <see cref="World.FailApplyAt"/> (a worker that falls in the middle of the rows).
    /// </summary>
    private sealed class CommitAbandons(IDispatcher inner, World world) : IDispatcher
    {
        public Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken) =>
            (world.FailAbandon && command is AbandonImportCommitCommand) || (command is ApplyImportRowCommand && ++world.RowsSent == world.FailApplyAt)
                ? throw new InvalidOperationException("SQL is not available.")
                : inner.Send(command, cancellationToken);

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => inner.Query(query, cancellationToken);
    }

    /// <summary>
    /// Who confirms, as the membership and the roles of that person now (<see cref="IPersonAccess"/>; by default an active member with HR over the whole
    /// tenant), and whether the tenant accepted the agreement in force (<see cref="IDpaStatus"/>; by default yes).
    /// </summary>
    private sealed class Authors : IPersonAccess, IDpaStatus
    {
        public static readonly PersonAccess WholeTenant = new(TenantMemberStatus.Active, null, [new AssignedRole(Roles.HrGeneralist, AssignmentScope.Tenant, null)]);

        /// <summary>The access of anybody without one of their own in <see cref="ByUser"/>.</summary>
        public PersonAccess Access { get; set; } = WholeTenant;

        /// <summary>The access of a given person, so a test can tell who is revalidated (MINOR 5065349455 of #559).</summary>
        public Dictionary<UserId, PersonAccess> ByUser { get; } = [];

        public bool DpaAccepted { get; set; } = true;

        public ValueTask<PersonAccess> ReadAsync(UserId user, CancellationToken cancellationToken) =>
            ValueTask.FromResult(ByUser.TryGetValue(user, out var access) ? access : Access);

        public ValueTask<bool> IsAcceptedAsync(CancellationToken cancellationToken) => ValueTask.FromResult(DpaAccepted);
    }

    /// <summary>The jobs of the confirmations, recorded instead of given to Hangfire: what each run scheduled and for when.</summary>
    private sealed class CommitJobs : IImportCommitJobs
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
}
