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
///   an attempt in progress loses its turn and its rows; the rows of a <c>Validated</c> stay; <c>Committing</c> never expires;</item>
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
    public async Task RF_ADM_007_a_job_that_did_not_reach_committing_expires_24_hours_after_its_upload_and_an_attempt_in_progress_loses_its_turn_and_rows()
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

        // Past the term of the three oldest: Expired, each audited with the state it left; the attempt in progress lost its turn and its rows.
        world.Clock.Now = T0.AddMinutes(2) + Term;
        (await World.MaintainAsync(world.Two, TestDatabase.TenantA)).Value.ShouldBe(new ImportMaintenanceRun(3, 0, fresh));
        foreach (var job in (Guid[])[validating, uploaded, validated])
        {
            (await world.StatusAsync(TestDatabase.TenantA, job)).ShouldBe("Expired");
        }

        (await world.JobAsync(TestDatabase.TenantA, validating)).HasAttempt.ShouldBeFalse();
        (await world.RowsAsync(TestDatabase.TenantA, validating)).ShouldBeEmpty("the rows of an attempt that did not end claim nothing");
        (await world.RowsAsync(TestDatabase.TenantA, validated)).ShouldHaveSingleItem("those of a validated job stay for R-OPS (part 9f-2c-2)");
        (await World.WriteAsync(world.One, TestDatabase.TenantA, validating, attempt.AttemptId.Value, 3)).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        (await World.CompleteAsync(world.One, TestDatabase.TenantA, validating, attempt.AttemptId.Value)).Error!.Code.ShouldBe(ImportValidationRules.AttemptLostCode);
        foreach (var (job, from) in (IEnumerable<(Guid, string)>)[(validating, "Validating"), (uploaded, "Uploaded"), (validated, "Validated")])
        {
            var (action, scope) = (await world.AuditAsync(TestDatabase.TenantA, job)).ShouldHaveSingleItem();
            action.ShouldBe("ImportExpired");
            JsonDocument.Parse(scope).RootElement.GetProperty("from").GetString().ShouldBe(from);
        }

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
}
