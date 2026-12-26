using System.Globalization;
using System.Threading;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The suppression of <c>Location</c> and <c>Network</c> of <c>time</c> through their signed procedures (06 §8, condition 1; D28, D34; ADR-IMP-015;
/// BLK-F1-033 part 33g-1e): <c>retention.usp_SuppressPunchLocations</c>, <c>retention.usp_SuppressPunchNetworks</c> and
/// <c>retention.usp_DeleteRejectedSubmissions</c>, each with its own certificate. Each one authorizes the operation itself (the run in progress or the
/// authorized resolution), needs the transaction of the operation with the lock of the legal holds of the tenant, lists only rows of the tenant that are
/// not disputed, under review or with an open correction, erases only those candidates with <c>Jornada.PurgeMode</c> set while it erases, and touches
/// nothing of tenant B even without row-level security. Behind the composition of the retention host with a real login of the role, the pipeline asks
/// <c>IsHeld()</c> per worker before erasing, leaves its purge log and its audit entry, rolls back whole, and the audit log verifies. The punches are never
/// touched.
/// </summary>
/// <remarks>
/// Correction of review 1 (resolution of the owner of 2026-12-24 in PR #522): a run gets 52002 in both calls, whatever its cutoff (no verifiable retention
/// policy in the database yet, BLK-F2-001), and the handlers fail closed before calling anything. Since part 33g-1e2 the erasing call of an ARCO request
/// erases, because the procedure evaluates the legal holds itself before it does (<see cref="RetentionHoldCoverageTests"/>, <see cref="RetentionHoldParityTests"/>).
/// </remarks>
[Trait("TST", "TST-119")]
public sealed class RetentionSuppressionTests(SqlServerFixture sql)
{
    private const string RetentionUser = "test_retention";

    private const string AppUser = "test_app";

    private const string Locations = "retention.usp_SuppressPunchLocations";

    private const string Networks = "retention.usp_SuppressPunchNetworks";

    private const string Rejected = "retention.usp_DeleteRejectedSubmissions";

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004f5"));

    // Before the cutoff of every run of these cases (2026-06-01), and after it.
    private static readonly DateTime Old = new(2026, 3, 2, 15, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Recent = new(2026, 9, 2, 15, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Cutoff = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private static long _seq;

    private static long _day;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SEC_004_the_role_reaches_the_location_the_network_and_the_rejected_submissions_only_through_their_procedures_and_no_other_identity_runs_them()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, AppUser, "jornada_app_role");

        // TST-119 (j): the tables the procedures read or erase that the role never reaches directly. Since part 33g-1f-2a that includes time.PunchLocation
        // and time.PunchNetwork, which lost the transitional SELECT, UPDATE and DELETE of the role (PA-107): the procedures are the only way.
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            foreach (var statement in new[]
            {
                "SELECT TOP (1) EmployeeId FROM [time].PunchView;", "SELECT TOP (1) Id FROM [time].RejectedSubmission;",
                $"DELETE FROM [time].RejectedSubmission WHERE Id = '{world.AnaRejected}';", "SELECT TOP (1) Id FROM compl.RetentionRun;",
                "SELECT TOP (1) CanonicalJson FROM compl.ArcoResolution;", "SELECT TOP (1) Id FROM [time].Punch;",
                $"DELETE FROM [time].Punch WHERE Id = '{world.AnaOld}';",
                $"INSERT INTO [time].PunchLocation (TenantId, PunchId, CapturedAtUtc, Salt, KeyVersion, AccuracyM, IsMocked, IsApproximate, RetainUntilUtc) VALUES (@tenant, '{world.AnaOld}', '2026-01-01', 0x00, 1, 1, 0, 0, '2026-01-01');",
                "SELECT TOP (1) PunchId FROM [time].PunchLocation;", "UPDATE [time].PunchLocation SET AccuracyM = AccuracyM;", "DELETE FROM [time].PunchLocation;",
                "SELECT TOP (1) PunchId FROM [time].PunchNetwork;", "UPDATE [time].PunchNetwork SET UserAgent = UserAgent;", "DELETE FROM [time].PunchNetwork;",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement.Replace("@tenant", $"'{TestDatabase.TenantA.Value}'", StringComparison.Ordinal))))
                    .Number.ShouldBe(229, statement);
            }
        }

        // Only the role executes them: the identity of the API gets 229 before the procedure runs.
        foreach (var procedure in new[] { Locations, Networks, Rejected })
        {
            (await CallAsync(database, procedure, Run(world.Run), user: AppUser)).Error.ShouldBe(229, procedure);
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|7|7|4", "nothing changed");
    }

    [Fact]
    public async Task D28_each_procedure_needs_its_parameters_the_context_of_the_tenant_the_transaction_with_the_lock_and_the_authorization_of_the_operation()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var (request, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 1, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));
        var (lower, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 2, "Cancellation", ("location", "Suppress"), ("Network", "suppress"));
        var (twice, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 3, "Cancellation", ("Location", "Suppress"), ("Location", "Suppress"));
        var (deliver, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 4, "Access", ("Location", "Deliver"), ("Network", "Deliver"));
        var completed = await RunAsync(database, TestDatabase.TenantA, "Completed");
        var recorded = await RunAsync(database, TestDatabase.TenantA, "Running", """{"Location":{"Delete":{"items":0}},"Network":{"Delete":{"items":0}}}""");

        foreach (var procedure in new[] { Locations, Networks, Rejected })
        {
            var category = procedure == Locations ? "Location" : "Network";
            (await CallAsync(database, procedure, [("@TenantId", null), .. Run(world.Run)[1..]])).Error.ShouldBe(52001, $"{procedure}: no tenant");
            (await CallAsync(database, procedure, [("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", world.Run)])).Error
                .ShouldBe(52001, $"{procedure}: a run without its cutoff");
            (await CallAsync(database, procedure, Run(world.Run), context: false)).Error.ShouldBe(52000, $"{procedure}: no context");
            (await CallAsync(database, procedure, Run(world.Run), contextTenant: TestDatabase.TenantB)).Error.ShouldBe(52000, $"{procedure}: the context of B");
            (await CallAsync(database, procedure, Run(world.Run), locked: false)).Error.ShouldBe(52002, $"{procedure}: without the lock");
            (await CallAsync(database, procedure, Run(world.Run), transaction: false)).Error.ShouldBe(52002, $"{procedure}: outside a transaction");
            (await CallAsync(database, procedure, Run(Guid.CreateVersion7()))).Error.ShouldBe(52002, $"{procedure}: a run that does not exist");
            (await CallAsync(database, procedure, Run(completed))).Error.ShouldBe(52002, $"{procedure}: a run that ended");
            (await CallAsync(database, procedure, Run(recorded))).Error.ShouldBe(52002, $"{procedure}: every run fails closed, {category}/Delete recorded or not");
            (await CallAsync(database, procedure, Run(recorded, [Guid.CreateVersion7()]))).Error.ShouldBe(52002, $"{procedure}: every run fails closed");
            (await CallAsync(database, procedure, Run(world.Run, []))).Error.ShouldBe(52002, $"{procedure}: every run fails closed, before the ids are read");
            if (procedure == Rejected)
            {
                (await CallAsync(database, procedure, [("@TenantId", TestDatabase.TenantA.Value), ("@ArcoRequestId", request)])).Error
                    .ShouldBe(8145, "the rejected submissions are erased only by a run: the procedure has no parameter for a request");
                continue;
            }

            (await CallAsync(database, procedure, [.. Run(world.Run), ("@ArcoRequestId", request)])).Error.ShouldBe(52001, $"{procedure}: a run and a request");
            (await CallAsync(database, procedure, Request(Guid.CreateVersion7()))).Error.ShouldBe(52002, $"{procedure}: a request that does not exist");
            (await CallAsync(database, procedure, Request(deliver))).Error.ShouldBe(52002, $"{procedure}: a resolution that does not order Suppress");
            (await CallAsync(database, procedure, Request(lower))).Error.ShouldBe(52002, $"{procedure}: 'location' and 'suppress' are not the category and the measure");
            (await CallAsync(database, procedure, Request(twice))).Error.ShouldBe(52002, $"{procedure}: Location twice, or no Network at all");
            (await CallAsync(database, procedure, Request(request))).Error.ShouldBeNull($"{procedure}: the authorized resolution");
            (await CallAsync(database, procedure, Request(request, []))).Error.ShouldBe(52001, $"{procedure}: an erasing call names at least one id");
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|7|7|4", "nothing was erased");
    }

    [Fact]
    public async Task D34_a_run_fails_closed_in_both_calls_whatever_its_cutoff_even_called_directly_with_the_lock()
    {
        // Correction of review 1: the cutoff comes from the caller and the database has no verifiable retention policy to bound it with yet (06
        // ENT-RetentionPolicy, BLK-F2-001). So every run of the three procedures, called directly by the role in the transaction with the lock (no handler, no
        // IsHeld() before), gets 52002 to list and to erase, with the cutoff of these cases, a generous one or one in the future; nothing is erased and the
        // mode of the purge is never left set.
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        foreach (var procedure in new[] { Locations, Networks, Rejected })
        {
            var free = procedure == Rejected ? world.AnaRejected : world.AnaOld;
            foreach (var cutoff in new[] { Cutoff, Recent.AddDays(1), new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc) })
            {
                (await CallAsync(database, procedure, Run(world.Run, cutoff: cutoff))).Error.ShouldBe(52002, $"{procedure}: listing up to {cutoff:O}");
                (await CallAsync(database, procedure, Run(world.Run, [free], cutoff))).Error.ShouldBe(52002, $"{procedure}: erasing up to {cutoff:O}");
            }
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|7|7|4", "nothing was erased");
        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe("1|1|1|1", "nothing of B");

        // Without the procedure, the mode of the purge alone lets the role erase nothing of the append-only log (06 §8: it is no authorization).
        await using var connection = await database.OpenAsync(TestDatabase.TenantA);
        await AppendOnlyTests.ExecuteAsync(connection, "EXEC sys.sp_set_session_context @key = N'Jornada.PurgeMode', @value = N'Retention';");
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, $"DELETE FROM [time].RejectedSubmission WHERE Id = '{world.BrunoRejected}';")))
                .Number.ShouldBe(229);
        }
    }

    [Fact]
    public async Task D56_an_ARCO_request_lists_only_the_free_rows_of_the_titular_the_procedure_reads_from_it_and_erases_only_those_once()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var (request, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 1, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));

        // Every free punch of Ana, whatever its age; nothing of Bruno or of B; never the disputed one, the one under review or with an open correction.
        var ana = new[] { world.AnaOld, world.AnaInvalidated, world.AnaRecent }.Select(id => $"{id}|{world.Ana}").ToArray();
        (await CallAsync(database, Locations, Request(request))).Rows.ShouldBe(ana, ignoreOrder: true);
        (await CallAsync(database, Networks, Request(request))).Rows.ShouldBe(ana, ignoreOrder: true);

        // Part 33g-1e2: a punch of another titular, a disputed one, one under review or with an open correction, alone or with a free one, is refused whole
        // (52002); a free punch of the titular, with no legal hold, is erased, and the mode of the purge is not left set.
        foreach (var procedure in new[] { Locations, Networks })
        {
            foreach (var refused in new[] { world.BrunoOld, world.AnaDisputed, world.AnaUnderReview, world.AnaOpenCorrection })
            {
                (await CallAsync(database, procedure, Request(request, [refused]))).Error.ShouldBe(52002, $"{procedure}: not a candidate");
                (await CallAsync(database, procedure, Request(request, [world.AnaRecent, refused]))).Error.ShouldBe(52002, $"{procedure}: with a free one");
            }

            (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe(procedure == Locations ? "7|7|7|4" : "7|6|7|4", "a refused call erases nothing");
            var erased = await CallAsync(database, procedure, Request(request, [world.AnaRecent]));
            (erased.Error, erased.PurgeMode).ShouldBe((null, null), $"{procedure}: a free punch of the titular");
            erased.Rows.ShouldBe(["1"], $"{procedure}: one row erased");
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|6|6|4", "only that punch, in each table; never the punch itself");

        // A real execution of the measure is recorded once (usp_RecordArcoCommandRun): the procedure then refuses to erase again.
        await ExecuteAsync(database, TestDatabase.TenantA, $"""
            INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId, StartedAtUtc,
                CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
            SELECT NEWID(), @tenant, ArcoRequestId, ResolutionSha256, 'Suppress', 'Location', 0, '{Hr}', '2027-07-16T10:00:00', '2027-07-16T10:00:01', 1, 0,
                0x{new string('a', 64)} FROM compl.ArcoResolution WHERE ArcoRequestId = '{request}';
            """);
        (await CallAsync(database, Locations, Request(request, [world.AnaOld]))).Error.ShouldBe(52003);
        (await CallAsync(database, Networks, Request(request, [world.AnaOld]))).Rows.ShouldBe(["1"], "the network is its own measure");
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|6|5|4");
    }

    [Fact]
    public async Task SEC_002_with_the_tenant_and_the_context_of_A_no_procedure_lists_or_erases_a_row_of_B_even_without_row_level_security()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var bRun = await RunAsync(database, TestDatabase.TenantB, "Running");
        var (aRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 1, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));
        var (bRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantB, world.BAna, 1, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));

        // MINOR of the review of #522: a punch of B whose worker has the id of Ana of A. Only the filter by tenant of the candidates keeps it out of the
        // listing and the erasing call of Ana's request when row-level security is off (the view and the location join on the tenant of the row).
        var bOfAna = await PunchAsync(database, TestDatabase.TenantB, await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, Guid.CreateVersion7(), Guid.CreateVersion7()), world.Ana, Old);

        foreach (var rowLevelSecurity in new[] { true, false })
        {
            await RetentionWritesTests.PolicyAsync(database, rowLevelSecurity);
            try
            {
                var state = $"row-level security {(rowLevelSecurity ? "on" : "off")}";
                foreach (var procedure in new[] { Locations, Networks, Rejected })
                {
                    (await CallAsync(database, procedure, Run(bRun))).Error.ShouldBe(52002, $"{procedure}: the run of B, {state}");
                    var bRow = procedure == Rejected ? world.BRejected : world.BAnaOld;
                    (await CallAsync(database, procedure, Run(world.Run, [bRow]))).Error.ShouldBe(52002, $"{procedure}: a row of B, {state}");
                    if (procedure != Rejected)
                    {
                        // Only the listing of a request answers (a run fails closed): it never gives a row of B.
                        var listed = await CallAsync(database, procedure, Request(aRequest));
                        listed.Rows.ShouldNotBeEmpty();
                        listed.Rows.ShouldAllBe(row => !row.Contains(world.BAna.ToString(), StringComparison.Ordinal), $"{procedure}: {state}");
                        listed.Rows.ShouldAllBe(row => !row.StartsWith(bOfAna.ToString(), StringComparison.Ordinal), $"{procedure}: B's punch of Ana's id, {state}");
                        (await CallAsync(database, procedure, Request(aRequest, [world.BAnaOld]))).Error.ShouldBe(52002, $"{procedure}: a row of B, {state}");
                        (await CallAsync(database, procedure, Request(aRequest, [bOfAna]))).Error
                            .ShouldBe(52002, $"{procedure}: B's punch of Ana's id is no candidate of A, {state}");
                        (await CallAsync(database, procedure, Request(bRequest))).Error.ShouldBe(52002, $"{procedure}: the request of B, {state}");
                    }
                }
            }
            finally
            {
                await RetentionWritesTests.PolicyAsync(database, on: true);
            }
        }

        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe("2|2|2|1", "nothing of B changed");
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|7|7|4");
    }

    [Fact]
    public async Task D28_in_the_retention_host_a_run_fails_closed_and_an_ARCO_suppression_erases_the_free_punches_of_the_titular_with_its_logs()
    {
        // Behind the composition of the retention host, with a real login of the role and TimeTracking registered: a run of Location or Network fails closed
        // before calling a procedure (real or dry, BLK-F2-001; correction of review 1). The dry run of a request, with free and held rows, counts them and
        // changes nothing; since part 33g-1e2 the real suppression of Location erases the free punches of the titular through the procedure, which evaluates
        // the legal holds again, and leaves its purge log, its real execution and its audit entry.
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{world.Bruno}'")), LegalHoldQueriesTests.CategoryOf(hold, "Location"),
            LegalHoldQueriesTests.CategoryOf(hold, "Network"));
        var (request, sha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 1, "Cancellation", ("Location", "Suppress"));
        var (held, heldSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Bruno, 2, "Cancellation", ("Location", "Suppress"));
        var audited = new List<string>();

        await using (var retention = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, services =>
        {
            services.AddSchedulingModule().AddTimeTrackingModule();
            services.Replace(ServiceDescriptor.Scoped<IAuditTrail>(
                scope => new RetentionWritesTests.ReachedAudit(ActivatorUtilities.CreateInstance<AuditTrail>(scope), audited, static () => false)));
        }))
        {
            // A run by term, real or dry, of each category: it fails closed.
            foreach (var category in new[] { DataCategory.Location, DataCategory.Network })
            {
                foreach (var dryRun in new[] { false, true })
                {
                    await Should.ThrowAsync<InvalidOperationException>(() => SendAsync(retention, Expire(world.Run, category, dryRun)), $"{category} dry {dryRun}");
                }
            }

            // The dry run of the cancellation of Ana, while her three free punches are there; and of Bruno, held: counted, nothing erased.
            var simulated = (await SendAsync(retention, new ExecuteArcoMeasureCommand(
                TestDatabase.TenantA, request, sha, DataCategory.Location, PersonalDataOperation.Suppress, Hr, DryRun: true))).Value;
            (simulated.ItemCount, simulated.HeldCount).ShouldBe((3, 0), "Ana's free punches");
            (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|7|7|4", "a dry run erases nothing");
            var simulatedHeld = (await SendAsync(retention, new ExecuteArcoMeasureCommand(
                TestDatabase.TenantA, held, heldSha, DataCategory.Location, PersonalDataOperation.Suppress, Hr, DryRun: true))).Value;
            (simulatedHeld.ItemCount, simulatedHeld.HeldCount).ShouldBe((0, 1), "Bruno is held");

            // The real cancellation of Ana erases her three free locations: never the disputed one, the one under review, the one with an open correction,
            // a punch, a network or anything of Bruno or of B.
            var real = (await SendAsync(retention, new ExecuteArcoMeasureCommand(
                TestDatabase.TenantA, request, sha, DataCategory.Location, PersonalDataOperation.Suppress, Hr, DryRun: false))).Value;
            (real.AlreadyDone, real.ItemCount, real.HeldCount).ShouldBe((false, 3, 0));
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|4|7|4", "the three free locations of Ana, nothing else");
        (await RowsAsync(database, TestDatabase.TenantA, "SELECT PunchId FROM [time].PunchLocation ORDER BY PunchId;"))
            .ShouldBe(new[] { world.AnaDisputed, world.AnaUnderReview, world.AnaOpenCorrection, world.BrunoOld }.Select(static id => id.ToString()), ignoreOrder: true);
        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe("1|1|1|1");
        (await RowsAsync(database, TestDatabase.TenantA, "SELECT ArcoRequestId, Action, SubjectRef, ItemCount, ItemsSha256 FROM compl.PurgeLogEntry;"))
            .ShouldBe([$"{request}|Deleted|{world.Ana}|3|{Hex(world.AnaOld, world.AnaInvalidated, world.AnaRecent)}"], "one line, with the digest of the ids");
        (await RowsAsync(database, TestDatabase.TenantA, "SELECT (SELECT COUNT(*) FROM compl.ArcoCommandRun WHERE IsDryRun = 0 AND ItemCount = 3 AND HeldCount = 0), (SELECT COUNT(*) FROM compl.ArcoCommandRun WHERE IsDryRun = 1), (SELECT SummaryJson FROM compl.RetentionRun WHERE Id = @a);", world.Run))
            .ShouldBe(["1|2|{}"], "the real execution, the two simulations, an untouched run");
        audited.ShouldBe([PersonalDataPipeline.Simulated, PersonalDataPipeline.Simulated, PersonalDataPipeline.Processed]);
        var entries = await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA);
        entries.Select(static entry => entry.Seq).ShouldBe([1L, 2L, 3L]);
        var verification = AuditChainVerifier.Verify(
            TestDatabase.TenantA.Value, entries.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
    }

    [Fact]
    public async Task D28_the_handlers_of_the_network_ask_IsHeld_per_worker_and_the_procedure_refuses_what_a_hold_covers_whatever_the_handler_was_told()
    {
        // The handlers of Network, called as the pipeline calls them (with the lock, in the transaction of the operation, with a real login of the role).
        // The run by term fails closed for the three before calling anything (correction of review 1); a dry suppression of the punches asks IsHeld() once
        // per worker and reports; a real one erases only what the procedure, evaluating the legal holds itself (part 33g-1e2), also finds free: a filter
        // that answers "free" for a held worker does not get the row erased. The rejected submissions are a log of security.
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var (request, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Bruno, 1, "Cancellation", ("Network", "Suppress"));
        var hold = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantA, LegalHoldQueriesTests.HoldOf(hold, ("ScopeId", $"'{world.Bruno}'")), LegalHoldQueriesTests.CategoryOf(hold, "Network"));
        await using var retention = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, static services => services.AddSchedulingModule().AddTimeTrackingModule());
        var holds = new Holds(world.Bruno);

        var dry = await InOperationAsync(retention, async provider =>
        {
            var handlers = provider.GetServices<IPersonalDataHandler>().Where(static handler => handler.Category == DataCategory.Network && handler.Store.Name.StartsWith("time.", StringComparison.Ordinal))
                .OrderBy(static handler => handler.Store.Name, StringComparer.Ordinal).ToList();
            handlers.Select(static handler => handler.Store.Name).ShouldBe(["time.PunchNetwork", "time.RejectedSubmission"]);
            var context = new RetentionContext(
                TestDatabase.TenantA, world.Run, RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromDateTimeUtc(Cutoff)), false, holds);
            foreach (var handler in handlers)
            {
                (await Should.ThrowAsync<InvalidOperationException>(() => handler.ExpireAsync(context, Token))).Message.ShouldContain("BLK-F2-001", Case.Sensitive);
            }

            var bruno = new PersonalDataContext(TestDatabase.TenantA, request, PersonalDataSubject.Of(EmployeeId.From(world.Bruno)), true, holds);
            return await handlers[0].SuppressAsync(bruno, Token);
        });

        // The request is Bruno's, held: the procedure reads its titular, so a dry run lists only his punch, reported as held.
        dry.Outcomes.Select(static outcome => $"{outcome.Action}|{outcome.SubjectRef}|{outcome.ItemCount}").ShouldBe([$"HeldSkipped|{world.Bruno}|1"]);
        holds.Asked.ShouldBe([world.Bruno], "once per worker, before anything would be erased");

        // A filter that answers "free" for Bruno (as a handler that skipped IsHeld() would): the procedure finds his hold and refuses the whole call.
        (await Should.ThrowAsync<SqlException>(() => InOperationAsync(retention, async provider =>
        {
            var network = provider.GetServices<IPersonalDataHandler>().Single(static handler => handler.Store.Name == "time.PunchNetwork");
            var real = new PersonalDataContext(TestDatabase.TenantA, request, PersonalDataSubject.Of(EmployeeId.From(world.Bruno)), false, new Holds());
            return await network.SuppressAsync(real, Token);
        }))).Number.ShouldBe(52002);

        // With the true answer, the real suppression keeps his punch as held and calls no erasing.
        var kept = await InOperationAsync(retention, async provider =>
        {
            var network = provider.GetServices<IPersonalDataHandler>().Single(static handler => handler.Store.Name == "time.PunchNetwork");
            var real = new PersonalDataContext(TestDatabase.TenantA, request, PersonalDataSubject.Of(EmployeeId.From(world.Bruno)), false, new Holds(world.Bruno));
            return await network.SuppressAsync(real, Token);
        });
        kept.Outcomes.Select(static outcome => $"{outcome.Action}|{outcome.SubjectRef}|{outcome.ItemCount}").ShouldBe([$"HeldSkipped|{world.Bruno}|1"]);
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("7|7|7|4", "nothing was erased");
        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe("1|1|1|1");

        // Outside the transaction of a command the procedures are not reached.
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = retention.CreateAsyncScope();
        var location = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Single(static handler => handler.Store.Name == "time.PunchLocation");
        (await Should.ThrowAsync<InvalidOperationException>(() => location.SuppressAsync(
            new PersonalDataContext(TestDatabase.TenantA, request, PersonalDataSubject.Of(EmployeeId.From(world.Bruno)), true, holds), Token)))
            .Message.ShouldContain("inside the transaction of a command", Case.Sensitive);
    }

    [Fact]
    public async Task PRV_018_the_access_delivers_the_coordinates_and_the_network_of_the_worker_decrypted_and_never_a_salt_nor_a_colleague()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var host = RetentionReadsTests.RetentionHost(database.ConnectionString, signed: false, static services => services.AddSchedulingModule().AddTimeTrackingModule());
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using (var seed = host.CreateAsyncScope())
        {
            var cipher = await seed.ServiceProvider.GetRequiredService<IFieldEncryptor>()
                .EncryptAsync(PunchLocations.CoordinatesColumn, world.AnaOld, "lat=20.967370|lon=-89.592586|acc=12|fix=gps", Token);
            await ExecuteAsync(database, TestDatabase.TenantA, $"UPDATE [time].PunchLocation SET CoordinatesCipher = 0x{Convert.ToHexString(cipher)} WHERE PunchId = '{world.AnaOld}';");
            await ExecuteAsync(database, TestDatabase.TenantA, $"UPDATE [time].PunchLocation SET CoordinatesCipher = NULL WHERE TenantId = @tenant AND PunchId <> '{world.AnaOld}';");
        }

        await using var scope = host.CreateAsyncScope();
        var handlers = scope.ServiceProvider.GetServices<IPersonalDataHandler>().Where(static handler => handler.Category is DataCategory.Location or DataCategory.Network).ToList();
        var context = new PersonalDataContext(TestDatabase.TenantA, Guid.CreateVersion7(), PersonalDataSubject.Of(EmployeeId.From(world.Ana)), false, new Holds());
        var delivered = new Dictionary<string, List<PersonalDataRecord>>(StringComparer.Ordinal);
        foreach (var handler in handlers.Where(static handler => handler.Store.Name.StartsWith("time.", StringComparison.Ordinal)))
        {
            var delivery = new Delivery();
            await handler.DeliverAsync(context, delivery, Token);
            delivered[handler.Store.Name] = delivery.Records;
        }

        var anaPunches = new[] { world.AnaOld, world.AnaInvalidated, world.AnaDisputed, world.AnaUnderReview, world.AnaOpenCorrection, world.AnaRecent }
            .Select(static id => id.ToString("D")).ToArray();
        delivered["time.PunchLocation"].Select(static record => record.Id).ShouldBe(anaPunches, ignoreOrder: true);
        delivered["time.PunchNetwork"].Select(static record => record.Id).ShouldBe(anaPunches, ignoreOrder: true);
        delivered["time.RejectedSubmission"].Select(static record => record.Id).ShouldBe([world.AnaRejected.ToString("D"), world.RecentRejected.ToString("D")], ignoreOrder: true);
        var location = delivered["time.PunchLocation"].Single(record => record.Id == world.AnaOld.ToString("D")).Fields;
        location["coordinates"].Written.ShouldBe("lat=20.967370|lon=-89.592586|acc=12|fix=gps");
        location.Keys.ShouldNotContain(static key => key.Contains("salt", StringComparison.OrdinalIgnoreCase) || key.Contains("cipher", StringComparison.OrdinalIgnoreCase));
        var network = delivered["time.PunchNetwork"][0].Fields;
        (network["ipAddress"].Written, network["userAgent"].Written).ShouldBe(("201.150.10.45", "Mozilla/5.0"));
        network.Keys.ShouldNotContain(static key => key.Contains("salt", StringComparison.OrdinalIgnoreCase));
    }

    // A run of the location or the network, by age, with the cutoff of these cases.
    private static ExpirePersonalDataCommand Expire(Guid run, DataCategory category, bool dryRun = false) => new(
        TestDatabase.TenantA, run, category, RetentionMeasure.Delete, new RetentionSelection.RecordedBefore(Instant.FromDateTimeUtc(Cutoff)), dryRun);

    // The ids to erase go as @PunchIds; CallAsync names them @Ids for usp_DeleteRejectedSubmissions.
    private static (string, object?)[] Run(Guid run, Guid[]? ids = null, DateTime? cutoff = null) =>
    [
        ("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", run), ("@RecordedBefore", cutoff ?? Cutoff),
        .. ids is null ? Array.Empty<(string, object?)>() : [("@PunchIds", "[" + string.Join(',', ids.Select(static id => $"\"{id}\"")) + "]")],
    ];

    private static (string, object?)[] Request(Guid request, Guid[]? ids = null) =>
    [
        ("@TenantId", TestDatabase.TenantA.Value), ("@ArcoRequestId", request),
        .. ids is null ? Array.Empty<(string, object?)>() : [("@PunchIds", "[" + string.Join(',', ids.Select(static id => $"\"{id}\"")) + "]")],
    ];

    private static string Hex(params Guid[] ids) => Convert.ToHexStringLower(PersonalDataItems.Sha256(ids));

    /// <summary>
    /// One call of a procedure as the pipeline makes it, on a connection of its own (no pool: the impersonation ends with it): in the context of tenant A
    /// (or <paramref name="contextTenant"/>, or none), in a transaction (unless <paramref name="transaction"/> is false), as <paramref name="user"/>, with the
    /// lock of the legal holds of tenant A taken by the transaction (when <paramref name="locked"/>), committed. Returns the number of the error of SQL, or
    /// null with the rows it returned (columns joined by '|') and the mode of the purge of the session after it.
    /// </summary>
    private static async Task<(int? Error, List<string> Rows, string? PurgeMode)> CallAsync(
        TestDatabase database,
        string procedure,
        (string Name, object? Value)[] parameters,
        bool context = true,
        bool locked = true,
        bool transaction = true,
        string user = RetentionUser,
        TenantId? contextTenant = null)
    {
        await using var connection = new SqlConnection(new SqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(Token);
        if (context)
        {
            await using var set = connection.CreateCommand();
            set.CommandText = "EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;";
            set.Parameters.AddWithValue("@tenant", (contextTenant ?? TestDatabase.TenantA).Value);
            await set.ExecuteNonQueryAsync(Token);
        }

        SqlTransaction? open = transaction ? (SqlTransaction)await connection.BeginTransactionAsync(Token) : null;
        try
        {
            await StatementAsync(connection, open, $"EXECUTE AS USER = N'{user}';");
            if (locked && open is not null)
            {
                await StatementAsync(connection, open, $"""
                    DECLARE @granted int;
                    EXEC @granted = sp_getapplock @Resource = N'compl.LegalHold/{TestDatabase.TenantA.Value:N}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0;
                    IF @granted < 0 THROW 50001, N'lock', 1;
                    """);
            }

            var rows = new List<string>();
            await using (var command = new SqlCommand(procedure, connection, open) { CommandType = System.Data.CommandType.StoredProcedure })
            {
                foreach (var (name, value) in parameters)
                {
                    command.Parameters.AddWithValue(procedure == Rejected && name == "@PunchIds" ? "@Ids" : name, value ?? DBNull.Value);
                }

                await using var reader = await command.ExecuteReaderAsync(Token);
                while (await reader.ReadAsync(Token))
                {
                    rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
                }
            }

            string? purgeMode;
            await using (var mode = new SqlCommand("SELECT CONVERT(nvarchar(32), SESSION_CONTEXT(N'Jornada.PurgeMode'));", connection, open))
            {
                purgeMode = await mode.ExecuteScalarAsync(Token) as string;
            }

            await StatementAsync(connection, open, "REVERT;");
            if (open is not null)
            {
                await open.CommitAsync(Token);
            }

            return (null, rows, purgeMode);
        }
        catch (SqlException exception)
        {
            return (exception.Number, [], null);
        }
        finally
        {
            if (open is not null)
            {
                await open.DisposeAsync();
            }
        }
    }

    private static async Task StatementAsync(SqlConnection connection, SqlTransaction? transaction, string statement)
    {
        await using var command = new SqlCommand(statement, connection, transaction);
        await command.ExecuteNonQueryAsync(Token);
    }

    // In the transaction of a command of the retention host, with the lock of the legal holds of tenant A, as the pipeline calls a handler.
    private static async Task<T> InOperationAsync<T>(ServiceProvider services, Func<IServiceProvider, Task<T>> call)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<T>(
            async _ =>
            {
                var unitOfWork = scope.ServiceProvider.GetRequiredService<UnitOfWorkConnection>();
                var transaction = (SqlTransaction)unitOfWork.CurrentTransaction!;
                await using (var command = new SqlCommand(
                    $"DECLARE @granted int; EXEC @granted = sp_getapplock @Resource = N'compl.LegalHold/{TestDatabase.TenantA.Value:N}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000; IF @granted < 0 THROW 50001, N'lock', 1;",
                    transaction.Connection,
                    transaction))
                {
                    await command.ExecuteNonQueryAsync(Token);
                }

                return Result.Success(await call(scope.ServiceProvider));
            },
            Token);
        return result.Value;
    }

    private static async Task<Result<PersonalDataReport>> SendAsync(ServiceProvider services, ICommand<PersonalDataReport> command)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(command, Token);
    }

    // The punches, the locations, the networks and the rejected submissions of the tenant, joined by '|'.
    private static async Task<string> CountsAsync(TestDatabase database, TenantId tenant) => (await RowsAsync(
        database,
        tenant,
        "SELECT (SELECT COUNT(*) FROM [time].Punch), (SELECT COUNT(*) FROM [time].PunchLocation), (SELECT COUNT(*) FROM [time].PunchNetwork), (SELECT COUNT(*) FROM [time].RejectedSubmission);"))
        .Single();

    private static async Task<List<string>> RowsAsync(TestDatabase database, TenantId tenant, string query, Guid? a = null, Guid? b = null)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddWithValue("@a", a ?? Guid.Empty);
        command.Parameters.AddWithValue("@b", b ?? Guid.Empty);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => reader.IsDBNull(column) ? "null"
                : reader.GetValue(column) is byte[] bytes ? Convert.ToHexStringLower(bytes) : Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string statement)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<Guid> RunAsync(TestDatabase database, TenantId tenant, string status, string summary = "{}")
    {
        // One run a day per tenant (CIX_RetentionRun).
        var run = Guid.CreateVersion7();
        var day = new DateOnly(2026, 12, 1).AddDays((int)Interlocked.Increment(ref _day)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var completed = status == "Completed" ? $"'{day}T09:10:00'" : "NULL";
        await ExecuteAsync(database, tenant, "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '{day}', '{day}T09:00:00', {completed}, '{status}', N'{summary}');");
        return run;
    }

    // A punch of the web of the worker with its view, its location and its network, captured at the instant given (plain SQL, as the owner, through
    // row-level security). Its chain is not written: these cases never read it.
    internal static async Task<Guid> PunchAsync(
        TestDatabase database, TenantId tenant, LegalHoldQueriesTests.Structure structure, Guid employee, DateTime at, string status = "Valid", bool disputed = false,
        bool openCorrection = false)
    {
        var punch = Guid.CreateVersion7();
        const string Crockford = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
        var random = Guid.NewGuid().ToByteArray();
        var folio = "J-" + string.Concat(random[0..5].Select(static b => Crockford[b % 32])) + "-" + string.Concat(random[5..10].Select(static b => Crockford[b % 32]));
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO [time].Punch (Id, TenantId, EmployeeId, EmployerId, WorkSiteId, ClientPunchId, PunchType, Channel, CapturedOffline, TrustedOccurredAtUtc,
                TrustedTimeSource, ReceivedAtUtc, TimeEvidenceStatus, CaptureTimeZone, RecordedByUserId, RecordedAtUtc, Folio, SyncDelaySeconds,
                IsCaptureTimeZoneInferred, ReferenceTimeZone, WorkMode, VerificationOutcome, MethodResultsJson, InitialStatus, InitialRiskScore,
                JustificationRequired, LedgerSeq, EnvelopeSha256)
            VALUES (@punch, @tenant, @employee, @employer, @workSite, NEWID(), 'ClockIn', 'Web', 0, @at, 'ServerReceipt', @at, 'ServerObserved',
                'America/Mexico_City', @employee, @at, @folio, 0, 0, 'America/Mexico_City', 'Remote', 'Pass', N'[]', 'Valid', 0, 0, @seq,
                HASHBYTES('SHA2_256', CONVERT(varchar(36), @punch)));
            INSERT INTO [time].PunchView (PunchId, TenantId, EmployeeId, OriginalOccurredAtUtc, EffectiveOccurredAtUtc, EffectivePunchType, CurrentStatus,
                StatusReasonCode, RiskScore, IsCorrected, IsDisputed, HasEvidence, OpenCorrectionId, UpdatedAtUtc)
            VALUES (@punch, @tenant, @employee, @at, @at, 'ClockIn', @status, CASE WHEN @status = 'UnderReview' THEN 'ManualReview' END, 0, 0, @disputed, 0,
                @open, @at);
            INSERT INTO [time].PunchLocation (TenantId, PunchId, CapturedAtUtc, CoordinatesCipher, Salt, KeyVersion, AccuracyM, IsMocked, IsApproximate, RetainUntilUtc)
            VALUES (@tenant, @punch, @at, CRYPT_GEN_RANDOM(96), CRYPT_GEN_RANDOM(32), 1, 12, 0, 0, DATEADD(DAY, 90, @at));
            INSERT INTO [time].PunchNetwork (TenantId, PunchId, CapturedAtUtc, IpAddress, IpSalt, UserAgent, IsAnonymizer, RetainUntilUtc)
            VALUES (@tenant, @punch, @at, 0xC9960A2D, CRYPT_GEN_RANDOM(32), N'Mozilla/5.0', 0, DATEADD(YEAR, 1, @at));
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@punch", punch);
        command.Parameters.AddWithValue("@employee", employee);
        command.Parameters.AddWithValue("@employer", structure.Alfa);
        command.Parameters.AddWithValue("@workSite", structure.Merida);
        command.Parameters.AddWithValue("@at", at);
        command.Parameters.AddWithValue("@folio", folio);
        command.Parameters.AddWithValue("@seq", Interlocked.Increment(ref _seq));
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@disputed", disputed);
        command.Parameters.AddWithValue("@open", openCorrection ? Guid.CreateVersion7() : DBNull.Value);
        await command.ExecuteNonQueryAsync(Token);
        return punch;
    }

    private static async Task<Guid> RejectedAsync(TestDatabase database, TenantId tenant, Guid? employee, DateTime at)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(database, tenant, $"""
            INSERT INTO [time].RejectedSubmission (Id, TenantId, ReceivedAtUtc, Reason, ClaimedEmployeeId, ClientPunchId, EnvelopeSha256)
            VALUES ('{id}', @tenant, '{at:yyyy-MM-ddTHH:mm:ss}', 'ClientPunchIdConflict', {(employee is { } claimed ? $"'{claimed}'" : "NULL")}, NEWID(),
                CRYPT_GEN_RANDOM(32));
            """);
        return id;
    }

    /// <summary>
    /// In tenant A: Ana (Mérida) with an old valid punch, an old invalidated one, an old disputed one, an old one under review, an old one with an open
    /// correction and a recent valid one; Bruno (Cancún) with an old valid one; rejected submissions of
    /// Ana and Bruno (old), one without a worker (old) and one recent of Ana; a run in progress. In tenant B: its Ana with an old punch and an old
    /// rejected submission.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database)
    {
        var (ana, bruno, bAna, bBruno) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var a = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        var b = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, bAna, bBruno);
        return new World(
            ana,
            bruno,
            bAna,
            AnaOld: await PunchAsync(database, TestDatabase.TenantA, a, ana, Old),
            AnaInvalidated: await PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(1), "Invalidated"),
            AnaDisputed: await PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(2), disputed: true),
            AnaUnderReview: await PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(3), "UnderReview"),
            AnaOpenCorrection: await PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(4), openCorrection: true),
            AnaRecent: await PunchAsync(database, TestDatabase.TenantA, a, ana, Recent),
            BrunoOld: await PunchAsync(database, TestDatabase.TenantA, a, bruno, Old.AddMinutes(6)),
            BAnaOld: await PunchAsync(database, TestDatabase.TenantB, b, bAna, Old),
            AnaRejected: await RejectedAsync(database, TestDatabase.TenantA, ana, Old),
            BrunoRejected: await RejectedAsync(database, TestDatabase.TenantA, bruno, Old),
            AnonymousRejected: await RejectedAsync(database, TestDatabase.TenantA, null, Old),
            RecentRejected: await RejectedAsync(database, TestDatabase.TenantA, ana, Recent),
            BRejected: await RejectedAsync(database, TestDatabase.TenantB, bAna, Old),
            Run: await RunAsync(database, TestDatabase.TenantA, "Running"));
    }

    // Platform, Organization, the identity, Compliance, Integrity and TimeTracking, signed by the migrator; and a member of the role without login.
    private async Task<TestDatabase> DatabaseAsync()
    {
        var database = await TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true);
        await using var connection = await database.OpenAsync();
        await DatabasePermissionsTests.CreateUserInRoleAsync(connection, RetentionUser, "jornada_retention_role");
        return database;
    }

    private sealed record World(
        Guid Ana,
        Guid Bruno,
        Guid BAna,
        Guid AnaOld,
        Guid AnaInvalidated,
        Guid AnaDisputed,
        Guid AnaUnderReview,
        Guid AnaOpenCorrection,
        Guid AnaRecent,
        Guid BrunoOld,
        Guid BAnaOld,
        Guid AnaRejected,
        Guid BrunoRejected,
        Guid AnonymousRejected,
        Guid RecentRejected,
        Guid BRejected,
        Guid Run);

    private sealed class Delivery : IPersonalDataDelivery
    {
        public List<PersonalDataRecord> Records { get; } = [];

        public void Write(PersonalDataRecord record) => Records.Add(record);
    }

    /// <summary>Holds the workers given and notes each one it is asked for.</summary>
    private sealed class Holds(params Guid[] held) : ILegalHoldFilter
    {
        public List<Guid> Asked { get; } = [];

        public ValueTask<LegalHoldVerdict> IsHeldAsync(PersonalDataSubject subject, DateInterval? dataDays, CancellationToken cancellationToken)
        {
            var worker = subject.Employee!.Value.Value;
            Asked.Add(worker);
            return ValueTask.FromResult(held.Contains(worker) ? LegalHoldVerdict.CoveredBy(Guid.CreateVersion7()) : LegalHoldVerdict.NotHeld);
        }
    }
}
