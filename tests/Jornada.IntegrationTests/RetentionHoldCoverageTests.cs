using System.Globalization;
using Jornada.Application;
using Jornada.Application.Auditing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Auditing;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Compliance.Retention;
using Jornada.Modules.Scheduling;
using Jornada.Modules.TimeTracking;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The legal holds evaluated inside the erasing call of the signed procedures of suppression of <c>time</c> (BLK-F1-033 part 33g-1e2; D28; resolution of
/// the owner of 2026-12-24, open question 111 and its tests (1)–(5)), with a real login of <c>jornada_retention_role</c>: called directly with the lock and
/// no <c>IsHeld()</c> before, a held row is refused and every row is kept; each kind of scope, another category, a period, a kind of scope this code does
/// not know, a hold without categories, an evaluation that fails, and a release followed by a retry; nothing of tenant B decides for A even without
/// row-level security; free ids mixed with ids the operation does not authorize roll back whole; a hold placed between the listing and the erasing call is
/// found, also when the caller reads in <c>SNAPSHOT</c>; and, through the pipeline, the dry run counts free and held rows without changing anything, the real
/// suppression erases only the free ones, a repetition changes nothing, and the purge log, the real executions and the audit log agree.
/// </summary>
/// <remarks>
/// The cases of the owner's test (3) about the cutoff (a cutoff of today or in the future, a row just before, at or after its expiry, a longer or shorter
/// policy) and the dry run of a run belong to the retention by term, which fails closed until BLK-F2-001 (<see cref="RetentionSuppressionTests"/>): they
/// are deferred with it.
/// </remarks>
[Trait("TST", "TST-119")]
public sealed class RetentionHoldCoverageTests(SqlServerFixture sql)
{
    private const string Locations = "retention.usp_SuppressPunchLocations";

    private const string Networks = "retention.usp_SuppressPunchNetworks";

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004f7"));

    private static readonly DateTime Old = new(2026, 3, 2, 15, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task D28_called_directly_with_the_lock_and_no_IsHeld_before_the_procedure_refuses_a_held_row_by_any_scope_and_keeps_every_row()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);

        // (1) and (2): a hold of the category of the procedure on Ana, on her work site, on her legal entity or on the whole tenant refuses her punch, alone
        // or with another free one of hers; the call is rolled back by the procedure itself.
        foreach (var (procedure, category) in new[] { (Locations, "Location"), (Networks, "Network") })
        {
            foreach (var (type, scope) in new[] { ("Employee", $"'{world.Ana}'"), ("WorkSite", $"'{world.Structure.Merida}'"), ("Employer", $"'{world.Structure.Alfa}'"), ("Tenant", "@tenant") })
            {
                var hold = await HoldAsync(database, type, scope, [category]);
                (await session.OnceAsync(procedure, world.AnaRequest, [world.AnaOld])).Held.ShouldBeTrue($"{procedure}: {type}");
                (await session.OnceAsync(procedure, world.AnaRequest, [world.AnaOld, world.AnaRecent])).Held.ShouldBeTrue($"{procedure}: {type}, with another");
                await RetentionHoldParityTests.ReleaseAsync(database, hold);
            }
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("5|5|5", "nothing was erased");

        // Another category does not hold; a period when Ana was not at Mérida does not either (rolled back, so nothing is erased yet).
        var network = await HoldAsync(database, "WorkSite", $"'{world.Structure.Merida}'", ["Network"]);
        (await session.OnceAsync(Locations, world.AnaRequest, [world.AnaOld], commit: false)).Deleted.ShouldBe(1, "a hold of Network does not hold Location");
        (await session.OnceAsync(Networks, world.AnaRequest, [world.AnaOld], commit: false)).Held.ShouldBeTrue();
        await RetentionHoldParityTests.ReleaseAsync(database, network);
        var before = await HoldAsync(database, "WorkSite", $"'{world.Structure.Merida}'", ["Location"], "'2025-01-01'", "'2025-03-31'");
        (await session.OnceAsync(Locations, world.AnaRequest, [world.AnaOld], commit: false)).Deleted.ShouldBe(1, "Ana was at Mérida only from 2026");
        await RetentionHoldParityTests.ReleaseAsync(database, before);

        // A kind of scope this code does not know and a hold without categories hold, as LegalHolds.Covers does (06 forbids both: written with the CHECK off).
        await AsOwnerAsync(database, "ALTER TABLE compl.LegalHold NOCHECK CONSTRAINT CK_LegalHold_ScopeType;");
        var team = await HoldAsync(database, "Team", $"'{Guid.CreateVersion7()}'", ["Location"]);
        (await session.OnceAsync(Locations, world.AnaRequest, [world.AnaOld])).Held.ShouldBeTrue("an unknown kind of scope");
        await RetentionHoldParityTests.ReleaseAsync(database, team);
        var none = await HoldAsync(database, "Employee", $"'{world.Ana}'", []);
        (await session.OnceAsync(Networks, world.AnaRequest, [world.AnaOld])).Held.ShouldBeTrue("a hold without categories");

        // Released, the retry erases.
        await RetentionHoldParityTests.ReleaseAsync(database, none);
        (await session.OnceAsync(Locations, world.AnaRequest, [world.AnaOld])).Deleted.ShouldBe(1, "after the release");
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("5|4|5");
    }

    [Fact]
    public async Task D28_an_evaluation_of_the_holds_that_fails_fails_the_erasing_call_closed_and_the_retry_once_it_can_evaluate_erases()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);

        foreach (var (procedure, before, after) in new[] { (Locations, "5|5|5", "5|4|5"), (Networks, "5|4|5", "5|4|4") })
        {
            var signer = await SignerAsync(database, procedure);

            // The user of the certificate cannot read the categories of the holds: the evaluation fails, and so does the whole call, before erasing.
            await AsOwnerAsync(database, $"DENY SELECT (DataCategory) ON compl.LegalHoldCategory TO [{signer}];");
            var failed = await session.OnceAsync(procedure, world.AnaRequest, [world.AnaOld]);
            failed.Error.ShouldBe(230, $"{procedure}: {failed.Message}");
            failed.Deleted.ShouldBeNull(procedure);
            (await session.OnceAsync(procedure, world.AnaRequest)).Rows.Count.ShouldBe(3, $"{procedure}: the listing reads no hold: it still answers");
            (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe(before, $"{procedure}: nothing was erased");

            await AsOwnerAsync(database, $"REVOKE SELECT (DataCategory) ON compl.LegalHoldCategory FROM [{signer}]; GRANT SELECT (DataCategory) ON compl.LegalHoldCategory TO [{signer}];");
            (await session.OnceAsync(procedure, world.AnaRequest, [world.AnaOld])).Deleted.ShouldBe(1, $"{procedure}: the retry");
            (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe(after, $"{procedure}: only the retry erased");
        }
    }

    [Fact]
    public async Task SEC_002_without_row_level_security_no_hold_and_no_worker_of_tenant_B_decides_what_tenant_A_erases()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);

        // B holds Location of its whole tenant, and both categories of a worker with Ana's id; A's punch of a worker who is only B's has its request in A.
        var bTenant = Guid.CreateVersion7();
        var bAna = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantB, LegalHoldQueriesTests.HoldOf(bTenant, ("ScopeType", "'Tenant'"), ("ScopeId", "@tenant")), LegalHoldQueriesTests.CategoryOf(bTenant, "Location"),
            LegalHoldQueriesTests.HoldOf(bAna, ("ScopeId", $"'{world.Ana}'")), LegalHoldQueriesTests.CategoryOf(bAna, "Location"), LegalHoldQueriesTests.CategoryOf(bAna, "Network"));
        var foreign = await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, world.Structure, world.BAna, Old.AddMinutes(9));
        var (foreignRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.BAna, 9, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));

        foreach (var rowLevelSecurity in new[] { true, false })
        {
            await RetentionWritesTests.PolicyAsync(database, rowLevelSecurity);
            try
            {
                var state = $"row-level security {(rowLevelSecurity ? "on" : "off")}";
                foreach (var procedure in new[] { Locations, Networks })
                {
                    (await session.OnceAsync(procedure, world.AnaRequest, [world.AnaOld], commit: false)).Deleted.ShouldBe(1, $"{procedure}: the holds of B, {state}");
                    (await session.OnceAsync(procedure, foreignRequest, [foreign], commit: false)).Held
                        .ShouldBeTrue($"{procedure}: a worker of B is no worker of A, so Organization cannot place her: {state}");
                }
            }
            finally
            {
                await RetentionWritesTests.PolicyAsync(database, on: true);
            }
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("6|6|6", "every call was rolled back");
        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe("1|1|1");
    }

    [Fact]
    public async Task D28_free_ids_mixed_with_ids_the_operation_does_not_authorize_roll_back_whole()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);
        var bruno = await HoldAsync(database, "Employee", $"'{world.Bruno}'", ["Location", "Network"]);

        foreach (var procedure in new[] { Locations, Networks })
        {
            foreach (var (other, why) in new[] { (world.BrunoOld, "of another titular, held"), (world.AnaDisputed, "disputed"), (world.BAnaOld, "of tenant B"), (Guid.CreateVersion7(), "unknown") })
            {
                var answer = await session.OnceAsync(procedure, world.AnaRequest, [world.AnaOld, world.AnaRecent, other]);
                (answer.Error, answer.Deleted).ShouldBe((52002, null), $"{procedure}: {why}");
                answer.Held.ShouldBeFalse($"{procedure}: {why} is refused as no candidate, not as held");
            }

            var unlocked = await session.CallAsync(procedure, world.BrunoRequest, [world.BrunoOld]);
            (unlocked.Error, unlocked.Held).ShouldBe((52002, false), $"{procedure}: without the lock, refused before any hold is evaluated");

            (await session.OnceAsync(procedure, world.BrunoRequest, [world.BrunoOld])).Held.ShouldBeTrue($"{procedure}: Bruno's own request, held");
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("5|5|5", "nothing was erased");
        (await CountsAsync(database, TestDatabase.TenantB)).ShouldBe("1|1|1");
        await RetentionHoldParityTests.ReleaseAsync(database, bruno);
    }

    [Fact]
    public async Task D28_a_hold_placed_between_the_listing_and_the_erasing_call_is_found_by_the_procedure_even_when_the_caller_reads_in_snapshot()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);

        foreach (var (procedure, category) in new[] { (Locations, "Location"), (Networks, "Network") })
        {
            foreach (var snapshot in new[] { false, true })
            {
                // The caller lists in its transaction with the lock; a hold is then written and committed by someone who did not take it (the API takes it, so
                // it would wait: this is the worst case); the erasing call of the listed ids, in the same transaction, finds it.
                await session.BeginAsync(snapshot);
                var listed = await session.CallAsync(procedure, world.AnaRequest);
                listed.Rows.Count.ShouldBe(3);
                var hold = await HoldAsync(database, "Employee", $"'{world.Ana}'", [category]);
                var answer = await session.CallAsync(procedure, world.AnaRequest, [.. listed.Rows.Select(static row => Guid.Parse(row.Split('|')[0]))]);
                answer.Held.ShouldBeTrue($"{procedure}, snapshot {snapshot}: {answer.Error} {answer.Message}");
                await session.RollbackAsync();
                await RetentionHoldParityTests.ReleaseAsync(database, hold);
            }
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("5|5|5", "nothing was erased");
    }

    [Fact]
    public async Task D28_D56_through_the_pipeline_the_dry_run_counts_the_real_suppression_erases_only_what_is_free_once_and_the_logs_agree()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var bruno = await HoldAsync(database, "Employee", $"'{world.Bruno}'", ["Location"]);
        var ana = await HoldAsync(database, "WorkSite", $"'{world.Structure.Merida}'", ["Location"]);
        var audited = new List<string>();
        await using var retention = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, services =>
        {
            services.AddSchedulingModule().AddTimeTrackingModule();
            services.Replace(ServiceDescriptor.Scoped<IAuditTrail>(
                scope => new RetentionWritesTests.ReachedAudit(ActivatorUtilities.CreateInstance<AuditTrail>(scope), audited, static () => false)));
        });

        // (4) The dry runs: Ana held by her work site, then free once it is released; Bruno held. Nothing changes.
        (await ArcoAsync(retention, world.AnaRequest, world.AnaSha, dryRun: true)).ShouldBe((false, 0, 3));
        await RetentionHoldParityTests.ReleaseAsync(database, ana);
        (await ArcoAsync(retention, world.AnaRequest, world.AnaSha, dryRun: true)).ShouldBe((false, 3, 0));
        (await ArcoAsync(retention, world.BrunoRequest, world.BrunoSha, dryRun: true)).ShouldBe((false, 0, 1));
        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("5|5|5", "a dry run erases nothing");

        // (5) The real suppressions: Ana's three free locations are erased (never the disputed one); Bruno's is kept as held. A repetition changes nothing,
        // and a direct call for the measure already executed gets 52003.
        var real = await SendAsync(retention, world.AnaRequest, world.AnaSha, dryRun: false);
        (real.AlreadyDone, real.ItemCount, real.HeldCount).ShouldBe((false, 3, 0));
        (await ArcoAsync(retention, world.BrunoRequest, world.BrunoSha, dryRun: false)).ShouldBe((false, 0, 1));
        var again = await SendAsync(retention, world.AnaRequest, world.AnaSha, dryRun: false);
        (again.AlreadyDone, again.ItemCount, again.HeldCount).ShouldBe((true, 3, 0));
        again.OutputSha256.ToArray().ShouldBe(real.OutputSha256.ToArray(), "the totals and the digest it recorded then");
        await using (var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA))
        {
            (await session.OnceAsync(Locations, world.AnaRequest, [world.AnaDisputed])).Error.ShouldBe(52003);
        }

        (await CountsAsync(database, TestDatabase.TenantA)).ShouldBe("5|2|5", "the three free locations of Ana; never a punch or a network");
        (await RowsAsync(database, "SELECT PunchId FROM [time].PunchLocation;")).ShouldBe([world.AnaDisputed.ToString(), world.BrunoOld.ToString()], ignoreOrder: true);
        (await RowsAsync(database, "SELECT ArcoRequestId, Action, SubjectRef, ItemCount, LOWER(CONVERT(varchar(64), ItemsSha256, 2)) FROM compl.PurgeLogEntry;"))
            .ShouldBe(
                [
                    $"{world.AnaRequest}|Deleted|{world.Ana}|3|{Hex(world.AnaOld, world.AnaInvalidated, world.AnaRecent)}",
                    $"{world.BrunoRequest}|HeldSkipped|{world.Bruno}|1|{Hex(world.BrunoOld)}",
                ],
                ignoreOrder: true);
        (await RowsAsync(database, "SELECT ArcoRequestId, IsDryRun, ItemCount, HeldCount FROM compl.ArcoCommandRun WHERE IsDryRun = 0;"))
            .ShouldBe([$"{world.AnaRequest}|False|3|0", $"{world.BrunoRequest}|False|0|1"], ignoreOrder: true);
        audited.ShouldBe([PersonalDataPipeline.Simulated, PersonalDataPipeline.Simulated, PersonalDataPipeline.Simulated, PersonalDataPipeline.Processed, PersonalDataPipeline.Processed]);
        var entries = await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA);
        entries.Select(static entry => entry.Seq).ShouldBe([1L, 2L, 3L, 4L, 5L], "the repetition is not audited again");
        var verification = AuditChainVerifier.Verify(
            TestDatabase.TenantA.Value, entries.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(database, TestDatabase.TenantA));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        await RetentionHoldParityTests.ReleaseAsync(database, bruno);
    }

    private static async Task<(bool AlreadyDone, int Items, int Held)> ArcoAsync(ServiceProvider retention, Guid request, byte[] sha, bool dryRun)
    {
        var report = await SendAsync(retention, request, sha, dryRun);
        return (report.AlreadyDone, report.ItemCount, report.HeldCount);
    }

    private static async Task<PersonalDataReport> SendAsync(ServiceProvider services, Guid request, byte[] sha, bool dryRun)
    {
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>().Send(
            new ExecuteArcoMeasureCommand(TestDatabase.TenantA, request, sha, DataCategory.Location, PersonalDataOperation.Suppress, Hr, dryRun), Token);
        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Error.ToString());
        return result.Value;
    }

    private static string Hex(params Guid[] ids) => Convert.ToHexStringLower(PersonalDataItems.Sha256(ids));

    // An active hold of tenant A with the scope, the categories and the period given.
    private static async Task<Guid> HoldAsync(TestDatabase database, string type, string scope, string[] categories, string from = "NULL", string to = "NULL")
    {
        var id = Guid.CreateVersion7();
        await LegalHoldQueriesTests.ExecuteAsync(
            database,
            TestDatabase.TenantA,
            [
                LegalHoldQueriesTests.HoldOf(id, ("ScopeType", $"'{type}'"), ("ScopeId", scope), ("PeriodFrom", from), ("PeriodTo", to)),
                .. categories.Select(category => LegalHoldQueriesTests.CategoryOf(id, category)),
            ]);
        return id;
    }

    // The user of the certificate that signs the procedure.
    private static async Task<string> SignerAsync(TestDatabase database, string procedure)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.name FROM sys.crypt_properties AS cp
            JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
            JOIN sys.database_principals AS p ON p.sid = c.sid
            WHERE cp.major_id = OBJECT_ID(@procedure);
            """;
        command.Parameters.AddWithValue("@procedure", procedure);
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task AsOwnerAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, statement);
    }

    // The punches, the locations and the networks of the tenant, joined by '|'.
    private static async Task<string> CountsAsync(TestDatabase database, TenantId tenant) => (await RowsAsync(
        database, "SELECT (SELECT COUNT(*) FROM [time].Punch), (SELECT COUNT(*) FROM [time].PunchLocation), (SELECT COUNT(*) FROM [time].PunchNetwork);", tenant)).Single();

    private static async Task<List<string>> RowsAsync(TestDatabase database, string query, TenantId? tenant = null)
    {
        await using var connection = await database.OpenAsync(tenant ?? TestDatabase.TenantA);
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    /// <summary>
    /// In tenant A: Ana (Mérida, Alfa) with an old valid punch, an old invalidated one, a recent one and a disputed one; Bruno (Cancún, Alfa) with one;
    /// each with an answered ARCO request whose resolution orders the suppression of Location and Network. In tenant B: its Ana with a punch.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database)
    {
        var (ana, bruno, bAna) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var a = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        var b = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, bAna, Guid.CreateVersion7());
        var (anaRequest, anaSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, ana, 1, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));
        var (brunoRequest, brunoSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, bruno, 2, "Cancellation", ("Location", "Suppress"), ("Network", "Suppress"));
        return new World(
            a,
            ana,
            bruno,
            bAna,
            AnaOld: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old),
            AnaInvalidated: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(1), "Invalidated"),
            AnaRecent: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMonths(6)),
            AnaDisputed: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(2), disputed: true),
            BrunoOld: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, bruno, Old.AddMinutes(3)),
            BAnaOld: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantB, b, bAna, Old),
            anaRequest,
            anaSha,
            brunoRequest,
            brunoSha);
    }

    // Platform, Organization, the identity, Compliance, Integrity and TimeTracking, signed by the migrator.
    private Task<TestDatabase> DatabaseAsync() =>
        TestDatabase.CreateAsync(sql, withRoles: true, withIdentity: true, withDataKeys: true, withLedger: true, withPunches: true);

    private sealed record World(
        LegalHoldQueriesTests.Structure Structure,
        Guid Ana,
        Guid Bruno,
        Guid BAna,
        Guid AnaOld,
        Guid AnaInvalidated,
        Guid AnaRecent,
        Guid AnaDisputed,
        Guid BrunoOld,
        Guid BAnaOld,
        Guid AnaRequest,
        byte[] AnaSha,
        Guid BrunoRequest,
        byte[] BrunoSha);
}
