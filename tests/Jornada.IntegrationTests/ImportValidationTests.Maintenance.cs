using System.Text.Json;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Organization.Importing;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The maintenance of the imports against SQL Server with a controlled clock (06 ENT-ImportJob, Transiciones and Turno por tenant; 05 §9.2
/// <c>ImportMaintenanceJob</c>; BLK-F1-009 part 9f-2c-1):
/// <list type="bullet">
///   <item>a job in <c>Uploaded</c>, <c>Validating</c> or <c>Validated</c> becomes <c>Expired</c> from the millisecond its upload is 24 h old, audited;
///   an attempt in progress loses its turn, and its partial rows stay as an incomplete validation (resolution of the owner 8093441960); the rows of a
///   <c>Validated</c> stay; <c>Committing</c> never expires;</item>
///   <item>the expiry asks no legal hold and deletes nothing, and it is atomic with its audit, the release and the request of the next;</item>
///   <item>a job with rows applied is left as it is, with an alert;</item>
///   <item>the turn of a tenant whose validation fell without a pending run is recovered: its take back, or its failure by the limit of retakes (resolution of
///   the owner 5056844821, test iv);</item>
///   <item>another tenant is not touched, and the log carries counts only (TST-076).</item>
/// </list>
/// </summary>
public sealed partial class ImportValidationTests
{
    private static readonly TimeSpan Term = TimeSpan.FromHours(24);

    [Fact]
    [Trait("TST", "TST-076")]
    public async Task RF_ADM_007_a_job_that_did_not_reach_committing_expires_24_hours_after_its_upload_and_an_attempt_in_progress_loses_its_turn_and_keeps_its_rows_as_incomplete()
    {
        await using var world = await WorldAsync();
        var validating = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var uploaded = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-002,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var validated = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(2), File("E-003,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var committing = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-004,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var fresh = await world.UploadAsync(TestDatabase.TenantA, T0.AddHours(23), File("E-005,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        await world.ExecuteAsync(TestDatabase.TenantA, $"""
            UPDATE org.ImportJob SET Status = 'Validated', TotalRows = 1, ValidRows = 1 WHERE Id = '{validated}';
            INSERT INTO org.ImportJobRow (TenantId, ImportJobId, RowNumber, Status) VALUES ('{TestDatabase.TenantA.Value}', '{validated}', 2, 'Valid');
            UPDATE org.ImportJob SET Status = 'Committing', CommitMode = 'ValidOnly', HaltedAtUtc = '{T0.UtcDateTime:O}', HaltReason = 'PermissionRevoked'
                WHERE Id = '{committing}';
            """);

        // The validation in turn, alive: its attempt writes a row, and renews its progress a moment before the term.
        var attempt = await World.TakeAsync(world.One, TestDatabase.TenantA, validating);
        attempt.Outcome.ShouldBe(ImportTurnOutcome.Taken);
        world.Clock.Now = T0 + Term - TimeSpan.FromMinutes(5);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, validating, attempt.AttemptId!.Value, 2)).IsSuccess.ShouldBeTrue();

        // Its last millisecond: nothing expires, and nothing is asked for while the attempt holds the turn.
        world.Clock.Now = T0 + Term - TimeSpan.FromMilliseconds(1);
        (await World.MaintainAsync(world.Two, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(0, 0, null));
        (await world.StatusAsync(TestDatabase.TenantA, validating)).ShouldBe("Validating");

        // Past the term of the three oldest: Expired, each audited once by the system with the state it left; the attempt in progress lost its turn.
        world.Clock.Now = T0.AddMinutes(2) + Term;
        (await World.MaintainAsync(world.Two, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(3, 0, fresh));
        foreach (var job in (Guid[])[validating, uploaded, validated])
        {
            (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Expired");
        }

        var incomplete = await world.JobAsync(TestDatabase.TenantA, validating);
        incomplete.HasAttempt.ShouldBeFalse();
        (incomplete.Total, incomplete.Valid, incomplete.Errors).ShouldBe((0, 0, 0), "an incomplete validation credits no result");
        (await world.RowsAsync(TestDatabase.TenantA, validating)).Select(static row => row.Number)
            .ShouldBe([2], "its partial rows stay as an incomplete validation: their cleanup is R-OPS under the legal holds (8093441960)");
        (await world.RowsAsync(TestDatabase.TenantA, validated)).ShouldHaveSingleItem("those of a validated job stay for R-OPS (part 9f-2c-2)");
        (await World.WriteAsync(world.One, TestDatabase.TenantA, validating, attempt.AttemptId.Value, 3)).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        (await World.CompleteAsync(world.One, TestDatabase.TenantA, validating, attempt.AttemptId.Value)).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        foreach (var (job, from) in (IEnumerable<(Guid, string)>)[(validating, "Validating"), (uploaded, "Uploaded"), (validated, "Validated")])
        {
            var (action, scope) = (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem();
            action.ShouldBe("ImportExpired");
            JsonDocument.Parse(scope).RootElement.GetProperty("from").GetString().ShouldBe(from);
        }

        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportExpired' AND ActorKind = 'System' AND ActorUserId IS NULL;"))
            .ShouldBe(3, "the actor is the system, never an invented user");

        // Committing never expires, a job within its term waits for its turn (asked for now), and running again expires nothing more.
        (await world.StatusAsync(TestDatabase.TenantA, committing)).ShouldBe("Committing");
        (await world.StatusAsync(TestDatabase.TenantA, fresh)).ShouldBe("Uploaded");
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBe([fresh]);
        await World.RunMaintenanceAsync(world.One, TestDatabase.TenantA);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM org.ImportJob WHERE Status = 'Expired';")).ShouldBe(3);
        (await world.ScalarAsync(TestDatabase.TenantA, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportExpired';")).ShouldBe(3);
        world.Logs.Text().ShouldContain("|3918|");
        world.Logs.ShouldNotLeak(world.Files, "E-004", "E-005");
    }

    [Fact]
    public async Task RF_ADM_007_a_job_past_the_term_with_rows_applied_is_left_as_it_is_and_operations_is_told()
    {
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        await world.ExecuteAsync(TestDatabase.TenantA, $"UPDATE org.ImportJob SET Status = 'Validated', AppliedRows = 1 WHERE Id = '{job}';");

        world.Clock.Now = T0 + Term;
        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(0, 1, null));
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Validated");
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        world.Logs.Text().ShouldContain("|3919|");
    }

    [Fact]
    public async Task RF_ADM_007_a_validation_that_fell_without_a_pending_run_is_asked_for_again_and_the_take_retakes_it_or_fails_it_by_the_limit()
    {
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var next = await world.UploadAsync(TestDatabase.TenantA, T0.AddMinutes(1), File("E-002,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        // An attempt that fell without giving its turn up, and whose run was lost (Hangfire's retries ran out): the job stays in Validating, the turn held.
        (await World.TakeAsync(world.One, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportTurnOutcome.Taken);
        world.Clock.Now += TimeSpan.FromMinutes(5);
        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.Requested.ShouldBeNull("its deadline has not passed");
        world.Clock.Now += TimeSpan.FromMinutes(5);

        // The maintenance finds it past its deadline and asks for it; the take takes it back.
        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(0, 0, job));
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportTurnOutcome.Retaken);

        // Two more falls reach the limit (3); after the fourth, the maintenance asks again and the take fails it by the limit, which asks for the next.
        for (var retake = 2; retake <= 3; retake++)
        {
            world.Clock.Now += TimeSpan.FromMinutes(10);
            (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.Requested.ShouldBe(job);
            (await World.TakeAsync(world.Two, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportTurnOutcome.Retaken);
        }

        world.Clock.Now += TimeSpan.FromMinutes(10);
        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.Requested.ShouldBe(job);
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, job)).Outcome.ShouldBe(ImportTurnOutcome.RetriesExhausted);
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Failed");
        (await world.FailureCodeAsync(TestDatabase.TenantA, job)).ShouldBe("RetriesExhausted");
        (await world.RequestedAsync(TestDatabase.TenantA)).Distinct().ShouldBe([job, next]);
        (await World.TakeAsync(world.Two, TestDatabase.TenantA, next)).Outcome.ShouldBe(ImportTurnOutcome.Taken);
    }

    [Fact]
    public async Task RF_ADM_007_the_maintenance_of_another_tenant_neither_expires_nor_asks_for_the_imports_of_this_one()
    {
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));

        world.Clock.Now = T0 + Term + TimeSpan.FromHours(1);
        (await World.MaintainAsync(world.One, TestDatabase.TenantB)).Value.ShouldBe(new ImportMaintenanceRun(0, 0, null));
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Uploaded");
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBeEmpty();

        (await World.MaintainAsync(world.One, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(1, 0, null));
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Expired");
    }

    [Fact]
    public async Task RF_ADM_007_the_expiry_of_a_partial_validation_asks_no_legal_hold_and_deletes_neither_its_rows_nor_its_file()
    {
        // Resolution of the owner 8093441960 (condition 3): the legal holds cannot be asked (every question fails), and the expiry needs none of them,
        // because it deletes nothing: the rows, the file and its reference stay for R-OPS (part 9f-2c-2).
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var attempt = await World.TakeAsync(world.One, TestDatabase.TenantA, job);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, attempt.AttemptId!.Value, 2)).IsSuccess.ShouldBeTrue();

        world.Clock.Now = T0 + Term;
        (await World.MaintainAsync(world.Two, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(1, 0, null));
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Expired");
        world.Holds.Asked.ShouldBe(0, "the expiry asks no legal hold");
        (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static row => row.Number).ShouldBe([2]);
        (await world.ScalarAsync(TestDatabase.TenantA, $"SELECT COUNT(*) FROM org.ImportJob WHERE Id = '{job}' AND BlobPath IS NOT NULL;")).ShouldBe(1);
        world.Files.Exists(job).ShouldBeTrue("the file is not touched");
        (await World.CompleteAsync(world.One, TestDatabase.TenantA, job, attempt.AttemptId.Value)).Error!.Code
            .ShouldBe(ImportValidationRules.AttemptLostCode, "the expired job is never presented as validated");
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Expired");
    }

    [Fact]
    public async Task RF_ADM_007_the_expiry_and_its_audit_are_one_transaction_so_a_failing_audit_leaves_the_job_its_attempt_its_rows_and_the_turn_as_they_were()
    {
        // MINOR 5060596249 of the review of #547: the transition, the release of the attempt, the audit and the request of the next go back together.
        await using var world = await WorldAsync();
        var job = await world.UploadAsync(TestDatabase.TenantA, T0, File("E-001,ALF990101AB1,Ana,Zamora,2026-01-01,mensual,CDMX-01,,"));
        var next = await world.UploadAsync(TestDatabase.TenantA, T0.AddHours(1), File("E-002,ALF990101AB1,Bruno,Ríos,2026-01-01,mensual,CDMX-01,,"));
        var attempt = await World.TakeAsync(world.One, TestDatabase.TenantA, job);
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, attempt.AttemptId!.Value, 2)).IsSuccess.ShouldBeTrue();
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBeEmpty();

        world.Clock.Now = T0 + Term;
        world.FailAudit = true;
        await Should.ThrowAsync<InvalidOperationException>(() => World.MaintainAsync(world.Two, TestDatabase.TenantA));
        world.FailAudit = false;
        (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Validating");
        (await world.JobAsync(TestDatabase.TenantA, job)).HasAttempt.ShouldBeTrue();
        (await world.RowsAsync(TestDatabase.TenantA, job)).Select(static row => row.Number).ShouldBe([2]);
        (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldBeEmpty();
        (await world.RequestedAsync(TestDatabase.TenantA)).ShouldBeEmpty("no next is asked for");
        (await world.StatusAsync(TestDatabase.TenantA, next)).ShouldBe("Uploaded");
        (await World.WriteAsync(world.One, TestDatabase.TenantA, job, attempt.AttemptId.Value, 3)).IsSuccess.ShouldBeTrue("the attempt kept its turn");
    }
}
