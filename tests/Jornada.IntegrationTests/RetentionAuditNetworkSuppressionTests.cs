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
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The signed procedure of suppression of the network of the audit log, <c>retention.usp_SuppressAuditEntryNetworks</c> (BLK-F1-033 part 33g-1f-1;
/// ADR-IMP-015; D28, D56; resolutions of the owner of 2026-12-24 on #522 and #523), with a real login of <c>jornada_retention_role</c>: it lists only the
/// networks of the entries where the titular's user acted; it checks its parameters, the context of the tenant, the transaction with the lock and the
/// authorized resolution; a run fails closed; called directly with the lock and no <c>IsHeld()</c> before, a held titular is refused by any scope and every
/// row is kept; ids it does not authorize roll the call back whole; nothing of tenant B decides for A even without row-level security; a hold placed
/// between the listing and the erasing call is found, also in <c>SNAPSHOT</c>; an evaluation that fails fails the call closed; and, through the pipeline,
/// the ARCO suppression of <c>Network</c> works end to end: the dry run counts, the real one erases only what is free once, a repetition changes nothing
/// and gives the same digest, and the entries of the audit log and its chain are never touched.
/// </summary>
/// <remarks>
/// What the owner's test (3) says about the cutoff and the dry run of a run belong to the retention by term, which fails closed until BLK-F2-001: deferred
/// with it. The parity of the evaluation with <c>LegalHolds.Covers</c> and the list of categories are in <see cref="RetentionHoldParityTests"/>, over every
/// procedure that evaluates the holds.
/// </remarks>
[Trait("TST", "TST-119")]
public sealed class RetentionAuditNetworkSuppressionTests(SqlServerFixture sql)
{
    private const string Procedure = SignedAuditNetworkSuppressionReader.Procedure;

    private const string AppUser = "test_app_net";

    private const string RetentionUser = "test_retention_net";

    private static readonly UserId Hr = UserId.From(Guid.Parse("0199c000-0000-7000-8000-0000000004f8"));

    private static readonly DateTime Old = new(2026, 3, 2, 15, 0, 0, DateTimeKind.Utc);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TST_119_e_the_procedure_needs_its_parameters_the_context_the_lock_and_the_authorized_resolution_and_a_run_fails_closed()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var (location, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 11, "Cancellation", ("Location", "Suppress"));
        var (lower, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 12, "Cancellation", ("network", "Suppress"));
        var (suppressLower, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 13, "Cancellation", ("Network", "suppress"));
        var (twice, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 14, "Cancellation", ("Network", "Suppress"), ("Network", "Suppress"));
        var (deliver, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, world.Ana, 15, "Access", ("Network", "Deliver"));
        var run = await RunAsync(database, "Running", "{}");
        var completed = await RunAsync(database, "Completed", "{}");
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await DatabasePermissionsTests.CreateUserInRoleAsync(connection, AppUser, "jornada_app_role");
        }

        // Only the role executes it: the identity of the API gets 229 before the procedure runs. And the role reaches what the procedure reads only through
        // it: not the entries of the audit log, the accounts, the resolutions nor the holds (compl.AuditEntryNetwork keeps, until part 33g-1f-2, the
        // transitional SELECT, UPDATE and DELETE of PA-107; never an INSERT).
        (await RawAsync(database, Request(world.AnaRequest), user: AppUser)).Error.ShouldBe(229);
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        await using (DatabasePermissionsTests.ImpersonateAsync(connection, RetentionUser))
        {
            foreach (var statement in new[]
            {
                "SELECT TOP (1) ActorUserId FROM compl.AuditEntry;", "SELECT TOP (1) UserId FROM [identity].TenantMembership;",
                "SELECT TOP (1) CanonicalJson FROM compl.ArcoResolution;", "SELECT TOP (1) ScopeId FROM compl.LegalHold;",
                $"DELETE FROM compl.AuditEntry WHERE Id = {world.AnaSelf};",
                $"INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, RetainUntilUtc) VALUES ('{TestDatabase.TenantA.Value}', {world.AnaNoNetwork}, 0x01020304, 0x00, '2027-01-01');",
            })
            {
                (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, statement))).Number.ShouldBe(229, statement);
            }
        }

        (await RawAsync(database, [("@TenantId", null), ("@ArcoRequestId", world.AnaRequest)])).Error.ShouldBe(52001, "no tenant");
        (await RawAsync(database, [("@TenantId", TestDatabase.TenantA.Value)])).Error.ShouldBe(52001, "neither a run nor a request");
        (await RawAsync(database, [("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", run)])).Error.ShouldBe(52001, "a run without its cutoff");
        (await RawAsync(database, [.. Request(world.AnaRequest), ("@RecordedBefore", Old)])).Error.ShouldBe(52001, "a request with a cutoff");
        (await RawAsync(database, [.. Request(world.AnaRequest), ("@RetentionRunId", run), ("@RecordedBefore", Old)])).Error.ShouldBe(52001, "a run and a request");
        foreach (var ids in new[] { "[]", "{}", "5", $"[\"{world.AnaSelf}\"]", "[1.5]", "[null]" })
        {
            (await RawAsync(database, Request(world.AnaRequest, ids))).Error.ShouldBe(52001, $"the ids {ids}");
        }

        (await RawAsync(database, Request(world.AnaRequest), context: false)).Error.ShouldBe(52000, "no context");
        (await RawAsync(database, Request(world.AnaRequest), contextTenant: TestDatabase.TenantB)).Error.ShouldBe(52000, "the context of B");
        (await RawAsync(database, Request(world.AnaRequest), locked: false)).Error.ShouldBe(52002, "without the lock");
        (await RawAsync(database, Request(world.AnaRequest), transaction: false)).Error.ShouldBe(52002, "outside a transaction");

        // A run fails closed in both calls, whatever its cutoff (BLK-F2-001); one that does not exist or ended, too.
        foreach (var cutoff in new[] { Old, new DateTime(9999, 12, 31, 0, 0, 0, DateTimeKind.Utc) })
        {
            (await RawAsync(database, Run(run, cutoff))).Error.ShouldBe(52002, "the listing of a run");
            (await RawAsync(database, Run(run, cutoff, $"[{world.AnaSelf}]"))).Error.ShouldBe(52002, "the erasing call of a run");
        }

        (await RawAsync(database, Run(completed, Old))).Error.ShouldBe(52002, "a run that ended");
        (await RawAsync(database, Run(Guid.CreateVersion7(), Old))).Error.ShouldBe(52002, "a run that does not exist");

        // The request: unknown, of B, without the suppression of Network, with the names in other case, twice, or of another right.
        foreach (var (request, why) in new[]
        {
            (Guid.CreateVersion7(), "unknown"), (world.BRequest, "of tenant B"), (location, "only Location"), (lower, "'network'"), (suppressLower, "'suppress'"),
            (twice, "Network twice"), (deliver, "Deliver"),
        })
        {
            (await RawAsync(database, Request(request))).Error.ShouldBe(52002, why);
            (await RawAsync(database, Request(request, $"[{world.AnaSelf}]"))).Error.ShouldBe(52002, why);
        }

        // A real execution of the measure already recorded: the erasing call gets 52003 (one execution per request, measure and category).
        await ExecuteAsync(database, TestDatabase.TenantA, $"""
            INSERT INTO compl.ArcoCommandRun (Id, TenantId, ArcoRequestId, ResolutionSha256, Measure, DataCategory, IsDryRun, OperatorUserId, StartedAtUtc,
                CompletedAtUtc, ItemCount, HeldCount, OutputSha256)
            VALUES (NEWID(), @tenant, '{world.BrunoRequest}', 0x{Convert.ToHexString(world.BrunoSha)}, 'Suppress', 'Network', 0, '{Hr}', '2027-07-16T10:00:00',
                '2027-07-16T10:00:01', 0, 1, 0x{new string('a', 64)});
            """);
        (await RawAsync(database, Request(world.BrunoRequest, $"[{world.BrunoSelf}]"))).Error.ShouldBe(52003);

        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(7, "nothing was erased");
    }

    [Fact]
    public async Task D28_called_directly_with_the_lock_and_no_IsHeld_before_the_procedure_lists_only_the_titular_and_refuses_a_held_titular_by_any_scope()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var entries = await EntriesAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);

        // The candidates are the networks of the entries where Ana's user acted (on herself and on Bruno), never that of HR on her, Bruno's or B's.
        var listed = await session.OnceAsync(Procedure, world.AnaRequest, commit: false);
        listed.Rows.ShouldBe([$"{world.AnaSelf}|{world.Ana}", $"{world.AnaOnBruno}|{world.Ana}"]);

        // (1) and (2): a hold of Network on Ana, her work site, her legal entity or the whole tenant refuses her entry, alone or with her other one.
        foreach (var (type, scope) in new[] { ("Employee", $"'{world.Ana}'"), ("WorkSite", $"'{world.Structure.Merida}'"), ("Employer", $"'{world.Structure.Alfa}'"), ("Tenant", "@tenant") })
        {
            var hold = await HoldAsync(database, type, scope, ["Network"]);
            (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf])).Held.ShouldBeTrue(type);
            (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf, world.AnaOnBruno])).Held.ShouldBeTrue($"{type}, with another");
            await RetentionHoldParityTests.ReleaseAsync(database, hold);
        }

        // Another category does not hold; a period when Ana was not at Mérida does not either; an unknown kind of scope and a hold without categories do.
        var location = await HoldAsync(database, "Employee", $"'{world.Ana}'", ["Location"]);
        (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf], commit: false)).Deleted.ShouldBe(1, "a hold of Location does not hold Network");
        await RetentionHoldParityTests.ReleaseAsync(database, location);
        var before = await HoldAsync(database, "WorkSite", $"'{world.Structure.Merida}'", ["Network"], "'2025-01-01'", "'2025-03-31'");
        (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf], commit: false)).Deleted.ShouldBe(1, "Ana was at Mérida only from 2026");
        await RetentionHoldParityTests.ReleaseAsync(database, before);
        await AsOwnerAsync(database, "ALTER TABLE compl.LegalHold NOCHECK CONSTRAINT CK_LegalHold_ScopeType;");
        var team = await HoldAsync(database, "Team", $"'{Guid.CreateVersion7()}'", ["Network"]);
        (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf])).Held.ShouldBeTrue("an unknown kind of scope");
        await RetentionHoldParityTests.ReleaseAsync(database, team);
        var none = await HoldAsync(database, "Employee", $"'{world.Ana}'", []);
        (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf])).Held.ShouldBeTrue("a hold without categories");
        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(7, "nothing was erased");

        // Released, the retry erases exactly the entry chosen, and only its network: the entries of the audit log and their chain are untouched.
        await RetentionHoldParityTests.ReleaseAsync(database, none);
        var erased = await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf]);
        (erased.Deleted, erased.PurgeMode).ShouldBe((1, null), "after the release; the mode of the purge is cleared");
        (await NetworksAsync(database, TestDatabase.TenantA)).ShouldNotContain(world.AnaSelf.ToString(CultureInfo.InvariantCulture));
        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(6);
        (await EntriesAsync(database)).ShouldBe(entries, "no entry, commitment or hash of the chain changed");
    }

    [Fact]
    public async Task D28_ids_the_request_does_not_authorize_roll_back_whole_and_a_titular_held_is_refused_as_held()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);
        var bruno = await HoldAsync(database, "Employee", $"'{world.Bruno}'", ["Network"]);

        foreach (var (other, why) in new[]
        {
            (world.HrOnAna, "of an entry where HR acted on Ana"), (world.BrunoSelf, "of another titular, held"), (world.AnaInB, "of tenant B"),
            (world.AnaNoNetwork, "of an entry without network"), (world.BAccountInA, "of a user whose only account, in B, carries Ana's id"),
            (long.MaxValue, "unknown"),
        })
        {
            var answer = await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf, world.AnaOnBruno, other]);
            (answer.Error, answer.Deleted, answer.Held).ShouldBe((52002, null, false), $"{why}: refused as no candidate, not as held");
        }

        var unlocked = await session.CallAsync(Procedure, world.BrunoRequest, [world.BrunoSelf]);
        (unlocked.Error, unlocked.Held).ShouldBe((52002, false), "without the lock, refused before any hold is evaluated");
        (await session.OnceAsync(Procedure, world.BrunoRequest, [world.BrunoSelf])).Held.ShouldBeTrue("Bruno's own request, held");

        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(7, "nothing was erased");
        (await NetworksAsync(database, TestDatabase.TenantB)).Count.ShouldBe(1);
        await RetentionHoldParityTests.ReleaseAsync(database, bruno);
    }

    [Fact]
    public async Task SEC_002_without_row_level_security_nothing_of_tenant_B_is_a_candidate_nor_decides_what_tenant_A_erases()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);

        // B holds Network of its whole tenant and of a worker with Ana's id; B has an entry of Ana's user, and an account with Ana's id whose user acted in
        // an entry of A.
        var (bTenant, bAna) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await LegalHoldQueriesTests.ExecuteAsync(
            database, TestDatabase.TenantB, LegalHoldQueriesTests.HoldOf(bTenant, ("ScopeType", "'Tenant'"), ("ScopeId", "@tenant")), LegalHoldQueriesTests.CategoryOf(bTenant, "Network"),
            LegalHoldQueriesTests.HoldOf(bAna, ("ScopeId", $"'{world.Ana}'")), LegalHoldQueriesTests.CategoryOf(bAna, "Network"));

        foreach (var rowLevelSecurity in new[] { true, false })
        {
            await RetentionWritesTests.PolicyAsync(database, rowLevelSecurity);
            try
            {
                var state = $"row-level security {(rowLevelSecurity ? "on" : "off")}";
                (await session.OnceAsync(Procedure, world.AnaRequest, commit: false)).Rows.Count.ShouldBe(2, $"only A's entries of Ana's user: {state}");
                (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf, world.AnaOnBruno], commit: false)).Deleted.ShouldBe(2, $"the holds of B: {state}");
                (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaInB], commit: false)).Error.ShouldBe(52002, $"an entry of B: {state}");
                (await session.OnceAsync(Procedure, world.ForeignRequest, [world.ForeignSelf], commit: false)).Held
                    .ShouldBeTrue($"a worker of B is no worker of A, so Organization cannot place her: {state}");
            }
            finally
            {
                await RetentionWritesTests.PolicyAsync(database, on: true);
            }
        }

        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(7, "every call was rolled back");
        (await NetworksAsync(database, TestDatabase.TenantB)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task D28_a_hold_placed_between_the_listing_and_the_erasing_call_is_found_even_in_snapshot_and_an_evaluation_that_fails_fails_closed()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        await using var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA);

        foreach (var snapshot in new[] { false, true })
        {
            // The caller lists in its transaction with the lock; a hold is then committed by someone who did not take it (the worst case); the erasing call
            // of the listed ids, in the same transaction, finds it.
            await session.BeginAsync(snapshot);
            var listed = await session.CallAsync(Procedure, world.AnaRequest);
            listed.Rows.Count.ShouldBe(2);
            var hold = await HoldAsync(database, "Employee", $"'{world.Ana}'", ["Network"]);
            var answer = await session.CallAsync(Procedure, world.AnaRequest, [.. listed.Rows.Select(static row => long.Parse(row.Split('|')[0], CultureInfo.InvariantCulture))]);
            answer.Held.ShouldBeTrue($"snapshot {snapshot}: {answer.Error} {answer.Message}");
            await session.RollbackAsync();
            await RetentionHoldParityTests.ReleaseAsync(database, hold);
        }

        // The user of the certificate cannot read the categories of the holds: the evaluation fails, and so does the whole call, before erasing.
        var signer = await SignerAsync(database);
        await AsOwnerAsync(database, $"DENY SELECT (DataCategory) ON compl.LegalHoldCategory TO [{signer}];");
        var failed = await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf]);
        (failed.Error, failed.Deleted).ShouldBe((230, null), failed.Message);
        (await session.OnceAsync(Procedure, world.AnaRequest)).Rows.Count.ShouldBe(2, "the listing reads no hold: it still answers");
        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(7, "nothing was erased");
        await AsOwnerAsync(database, $"REVOKE SELECT (DataCategory) ON compl.LegalHoldCategory FROM [{signer}]; GRANT SELECT (DataCategory) ON compl.LegalHoldCategory TO [{signer}];");
        (await session.OnceAsync(Procedure, world.AnaRequest, [world.AnaSelf])).Deleted.ShouldBe(1, "the retry");
    }

    [Fact]
    public async Task D28_D56_through_the_pipeline_the_suppression_of_Network_erases_only_what_is_free_once_with_the_same_digest_and_never_touches_the_chain()
    {
        await using var database = await DatabaseAsync();
        var world = await WorldAsync(database);
        var entries = await EntriesAsync(database);
        var bruno = await HoldAsync(database, "Employee", $"'{world.Bruno}'", ["Network"]);
        var audited = new List<string>();
        await using var retention = RetentionReadsTests.RetentionHost(await RetentionReadsTests.LoginAsync(database), signed: true, services =>
        {
            services.AddSchedulingModule().AddTimeTrackingModule();
            services.Replace(ServiceDescriptor.Scoped<IAuditTrail>(
                scope => new RetentionWritesTests.ReachedAudit(ActivatorUtilities.CreateInstance<AuditTrail>(scope), audited, static () => false)));
        });

        // The dry runs: Ana's free web punch and her two entries; Bruno held (his punch and his entry). Nothing changes.
        (await ArcoAsync(retention, world.AnaRequest, world.AnaSha, dryRun: true)).ShouldBe((false, 3, 0));
        (await ArcoAsync(retention, world.BrunoRequest, world.BrunoSha, dryRun: true)).ShouldBe((false, 0, 2));
        (await NetworksAsync(database, TestDatabase.TenantA)).Count.ShouldBe(7, "a dry run erases nothing");

        // The real suppressions, once each; the repetition answers what was recorded, and a direct call for the executed measure gets 52003.
        var real = await SendAsync(retention, world.AnaRequest, world.AnaSha, dryRun: false);
        (real.AlreadyDone, real.ItemCount, real.HeldCount).ShouldBe((false, 3, 0));
        (await ArcoAsync(retention, world.BrunoRequest, world.BrunoSha, dryRun: false)).ShouldBe((false, 0, 2));
        var again = await SendAsync(retention, world.AnaRequest, world.AnaSha, dryRun: false);
        (again.AlreadyDone, again.ItemCount, again.HeldCount).ShouldBe((true, 3, 0));
        again.OutputSha256.ToArray().ShouldBe(real.OutputSha256.ToArray(), "the totals and the digest it recorded then");
        await using (var session = await SuppressionSession.OpenAsync(await RetentionReadsTests.LoginAsync(database), TestDatabase.TenantA))
        {
            (await session.OnceAsync(Procedure, world.AnaRequest, [world.HrOnAna])).Error.ShouldBe(52003);
        }

        // Erased: the network of Ana's two entries and of her free punch. Kept: the network HR left on her entry, Bruno's (held), the worker of B's, B's,
        // and the network of Ana's disputed punch: a finished execution is no total suppression.
        (await NetworksAsync(database, TestDatabase.TenantA)).ShouldBe(
            [world.HrOnAna.ToString(CultureInfo.InvariantCulture), world.BrunoSelf.ToString(CultureInfo.InvariantCulture), world.ForeignSelf.ToString(CultureInfo.InvariantCulture), world.OtherSelf.ToString(CultureInfo.InvariantCulture),
                world.BAccountInA.ToString(CultureInfo.InvariantCulture)],
            ignoreOrder: true);
        (await NetworksAsync(database, TestDatabase.TenantB)).Count.ShouldBe(1);
        (await RowsAsync(database, "SELECT PunchId FROM [time].PunchNetwork;")).ShouldBe([world.AnaDisputed.ToString(), world.BrunoPunch.ToString()], ignoreOrder: true);
        (await EntriesAsync(database)).ShouldBe(entries, "no seeded entry, commitment or hash changed");

        (await RowsAsync(database, "SELECT ArcoRequestId, Action, SubjectRef, ItemCount, LOWER(CONVERT(varchar(64), ItemsSha256, 2)) FROM compl.PurgeLogEntry;"))
            .ShouldBe(
                [
                    $"{world.AnaRequest}|Deleted|{world.Ana}|1|{Convert.ToHexStringLower(PersonalDataItems.Sha256([world.AnaPunch]))}",
                    $"{world.AnaRequest}|Deleted|{world.Ana}|2|{Convert.ToHexStringLower(PersonalDataItems.Sha256([world.AnaSelf, world.AnaOnBruno]))}",
                    $"{world.BrunoRequest}|HeldSkipped|{world.Bruno}|1|{Convert.ToHexStringLower(PersonalDataItems.Sha256([world.BrunoPunch]))}",
                    $"{world.BrunoRequest}|HeldSkipped|{world.Bruno}|1|{Convert.ToHexStringLower(PersonalDataItems.Sha256([world.BrunoSelf]))}",
                ],
                ignoreOrder: true);
        (await RowsAsync(database, "SELECT ArcoRequestId, IsDryRun, ItemCount, HeldCount FROM compl.ArcoCommandRun WHERE IsDryRun = 0;"))
            .ShouldBe([$"{world.AnaRequest}|False|3|0", $"{world.BrunoRequest}|False|0|2"], ignoreOrder: true);
        audited.ShouldBe([PersonalDataPipeline.Simulated, PersonalDataPipeline.Simulated, PersonalDataPipeline.Processed, PersonalDataPipeline.Processed]);
        var written = (await AuditLogRows.ReadEntriesAsync(database, TestDatabase.TenantA)).Where(static entry => entry.Seq < 1000).ToList();
        written.Select(static entry => entry.Seq).ShouldBe([1L, 2L, 3L, 4L], "the repetition is not audited again");
        var verification = AuditChainVerifier.Verify(TestDatabase.TenantA.Value, written.Select(AuditLogRows.Rebuild), await AuditLogRows.ReadHeadAsync(database, TestDatabase.TenantA));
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
            new ExecuteArcoMeasureCommand(TestDatabase.TenantA, request, sha, DataCategory.Network, PersonalDataOperation.Suppress, Hr, dryRun), Token);
        result.IsSuccess.ShouldBeTrue(result.IsSuccess ? null : result.Error.ToString());
        return result.Value;
    }

    private static (string, object?)[] Request(Guid request, string? ids = null) =>
        [("@TenantId", TestDatabase.TenantA.Value), ("@ArcoRequestId", request), .. ids is null ? Array.Empty<(string, object?)>() : [("@AuditEntryIds", ids)]];

    private static (string, object?)[] Run(Guid run, DateTime cutoff, string? ids = null) =>
    [
        ("@TenantId", TestDatabase.TenantA.Value), ("@RetentionRunId", run), ("@RecordedBefore", cutoff),
        .. ids is null ? Array.Empty<(string, object?)>() : [("@AuditEntryIds", ids)],
    ];

    /// <summary>
    /// One call of the procedure on a connection of its own (no pool: the impersonation ends with it), as a member of the role without login (or
    /// <paramref name="user"/>), in the context of tenant A (or <paramref name="contextTenant"/>, or none), in a transaction (unless
    /// <paramref name="transaction"/> is false) with the lock of the legal holds of A (when <paramref name="locked"/>), rolled back. Returns the number of the
    /// error of SQL, or null with the rows.
    /// </summary>
    private static async Task<(int? Error, List<string> Rows)> RawAsync(
        TestDatabase database,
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

        await using var open = transaction ? (SqlTransaction)await connection.BeginTransactionAsync(Token) : null;
        try
        {
            await using (var impersonate = new SqlCommand($"EXECUTE AS USER = N'{user}';", connection, open))
            {
                await impersonate.ExecuteNonQueryAsync(Token);
            }

            if (locked && open is not null)
            {
                await using var take = new SqlCommand(
                    $"DECLARE @granted int; EXEC @granted = sp_getapplock @Resource = N'compl.LegalHold/{TestDatabase.TenantA.Value:N}', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 0; IF @granted < 0 THROW 50001, N'lock', 1;",
                    connection,
                    open);
                await take.ExecuteNonQueryAsync(Token);
            }

            var rows = new List<string>();
            await using var command = new SqlCommand(Procedure, connection, open) { CommandType = System.Data.CommandType.StoredProcedure };
            foreach (var (name, value) in parameters)
            {
                command.Parameters.AddWithValue(name, value ?? DBNull.Value);
            }

            await using var reader = await command.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                rows.Add(string.Join('|', Enumerable.Range(0, reader.FieldCount).Select(column => Convert.ToString(reader.GetValue(column), CultureInfo.InvariantCulture))));
            }

            return (null, rows);
        }
        catch (SqlException exception)
        {
            return (exception.Number, []);
        }
    }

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
    private static async Task<string> SignerAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT p.name FROM sys.crypt_properties AS cp
            JOIN sys.certificates AS c ON c.thumbprint = cp.thumbprint
            JOIN sys.database_principals AS p ON p.sid = c.sid
            WHERE cp.major_id = OBJECT_ID(@procedure);
            """;
        command.Parameters.AddWithValue("@procedure", Procedure);
        return (string)(await command.ExecuteScalarAsync(Token))!;
    }

    private static async Task AsOwnerAsync(TestDatabase database, string statement)
    {
        await using var connection = await database.OpenAsync();
        await AppendOnlyTests.ExecuteAsync(connection, statement);
    }

    // The entries whose network is still kept in the tenant.
    private static Task<List<string>> NetworksAsync(TestDatabase database, TenantId tenant) =>
        RowsAsync(database, "SELECT AuditEntryId FROM compl.AuditEntryNetwork;", tenant);

    // The columns of the entries of the audit log of A seeded here (seq above 1000) that the chain and the access read: the actor, the commitment of the IP
    // and the hashes.
    private static Task<List<string>> EntriesAsync(TestDatabase database) => RowsAsync(
        database,
        "SELECT Id, Seq, OccurredAtUtc, ActorUserId, Action, EntityId, CONVERT(varchar(64), IpCommitment, 2), CONVERT(varchar(64), PrevHash, 2), CONVERT(varchar(64), EntryHash, 2) "
            + "FROM compl.AuditEntry WHERE Seq > 1000 ORDER BY Seq;");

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

    private static async Task ExecuteAsync(TestDatabase database, TenantId tenant, string statements)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = statements;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<Guid> RunAsync(TestDatabase database, string status, string summary)
    {
        var run = Guid.CreateVersion7();
        var day = status == "Completed" ? "2026-12-02" : "2026-12-03";
        var completed = status == "Completed" ? $"'{day}T09:10:00'" : "NULL";
        await ExecuteAsync(database, TestDatabase.TenantA, "INSERT INTO compl.RetentionRun (Id, TenantId, RunDate, StartedAtUtc, CompletedAtUtc, Status, SummaryJson) "
            + $"VALUES ('{run}', @tenant, '{day}', '{day}T09:00:00', {completed}, '{status}', N'{summary}');");
        return run;
    }

    // An entry of the audit log by the user given (or the system), with its network when asked, its hashes random (the chain is not under test for these
    // seeded rows, only that they never change). Returns its id.
    private static async Task<long> EntryAsync(TestDatabase database, TenantId tenant, long seq, Guid? actor, Guid about, bool network = true)
    {
        await using var connection = await database.OpenAsync(tenant);
        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            INSERT INTO compl.AuditEntry (TenantId, Seq, OccurredAtUtc, ActorUserId, ActorKind, ActorRole, Action, EntityType, EntityId, IpCommitment, PrevHash, EntryHash)
            VALUES (@tenant, {seq}, DATEADD(second, {seq - 1000}, '2026-03-02T15:00:00'), @actor, 'User', 'Employee', 'EmployeeContactChanged', 'Employee', @about,
                CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32), CRYPT_GEN_RANDOM(32));
            DECLARE @entry bigint = SCOPE_IDENTITY();
            IF @network = 1
                INSERT INTO compl.AuditEntryNetwork (TenantId, AuditEntryId, IpAddress, IpSalt, UserAgent, RetainUntilUtc)
                VALUES (@tenant, @entry, 0xC9960A2F, CRYPT_GEN_RANDOM(32), N'Navegador', '2027-03-02T15:00:00');
            SELECT @entry;
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@actor", actor is { } user ? user : Hr.Value);
        command.Parameters.AddWithValue("@about", about.ToString());
        command.Parameters.AddWithValue("@network", network);
        return (long)(await command.ExecuteScalarAsync(Token))!;
    }

    /// <summary>
    /// In tenant A: Ana (Mérida, Alfa) and Bruno (Cancún, Alfa), each with an account; Ana's entries on herself and on Bruno with their network, one of hers
    /// without network, HR's on her with HR's network, Bruno's on himself with his network, the entry with network of the account of a worker who is only
    /// B's, one of another account, and one on Ana of a user whose only account, in B, carries Ana's id (identity has no row-level security); Ana with a
    /// free web punch and a disputed one, Bruno with one; answered ARCO requests of Ana, Bruno and the worker of B whose resolution orders the suppression of
    /// Network. In tenant B: its worker with a request, an entry with network of Ana's user, and the account with Ana's id of that other user.
    /// </summary>
    private static async Task<World> WorldAsync(TestDatabase database)
    {
        var (ana, bruno, bAna, other) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var (anaUser, brunoUser, foreignUser, otherUser, bOnlyUser) =
            (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var a = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantA, ana, bruno);
        var b = await LegalHoldQueriesTests.StructureAsync(database, TestDatabase.TenantB, bAna, Guid.CreateVersion7());
        await using (var connection = await database.OpenAsync(TestDatabase.TenantA))
        {
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, anaUser, ana, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, brunoUser, bruno, "Suspended");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, foreignUser, bAna, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantA, otherUser, other, "Active");
            await CorrectionNotificationsTests.AddAccountAsync(connection, TestDatabase.TenantB, bOnlyUser, ana, "Active");
        }

        var (anaRequest, anaSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, ana, 1, "Cancellation", ("Network", "Suppress"));
        var (brunoRequest, brunoSha) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, bruno, 2, "Cancellation", ("Network", "Suppress"));
        var (foreignRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantA, bAna, 3, "Cancellation", ("Network", "Suppress"));
        var (bRequest, _) = await RetentionWritesTests.RequestAsync(database, TestDatabase.TenantB, bAna, 1, "Cancellation", ("Network", "Suppress"));
        return new World(
            a,
            ana,
            bruno,
            AnaSelf: await EntryAsync(database, TestDatabase.TenantA, 1001, anaUser, ana),
            AnaOnBruno: await EntryAsync(database, TestDatabase.TenantA, 1002, anaUser, bruno),
            AnaNoNetwork: await EntryAsync(database, TestDatabase.TenantA, 1003, anaUser, ana, network: false),
            HrOnAna: await EntryAsync(database, TestDatabase.TenantA, 1004, null, ana),
            BrunoSelf: await EntryAsync(database, TestDatabase.TenantA, 1005, brunoUser, bruno),
            ForeignSelf: await EntryAsync(database, TestDatabase.TenantA, 1006, foreignUser, bAna),
            OtherSelf: await EntryAsync(database, TestDatabase.TenantA, 1007, otherUser, other),
            BAccountInA: await EntryAsync(database, TestDatabase.TenantA, 1008, bOnlyUser, ana),
            AnaInB: await EntryAsync(database, TestDatabase.TenantB, 1001, anaUser, ana),
            AnaPunch: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old),
            AnaDisputed: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, ana, Old.AddMinutes(1), disputed: true),
            BrunoPunch: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantA, a, bruno, Old.AddMinutes(2)),
            BAnaPunch: await RetentionSuppressionTests.PunchAsync(database, TestDatabase.TenantB, b, bAna, Old),
            anaRequest,
            anaSha,
            brunoRequest,
            brunoSha,
            foreignRequest,
            bRequest);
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
        LegalHoldQueriesTests.Structure Structure,
        Guid Ana,
        Guid Bruno,
        long AnaSelf,
        long AnaOnBruno,
        long AnaNoNetwork,
        long HrOnAna,
        long BrunoSelf,
        long ForeignSelf,
        long OtherSelf,
        long BAccountInA,
        long AnaInB,
        Guid AnaPunch,
        Guid AnaDisputed,
        Guid BrunoPunch,
        Guid BAnaPunch,
        Guid AnaRequest,
        byte[] AnaSha,
        Guid BrunoRequest,
        byte[] BrunoSha,
        Guid ForeignRequest,
        Guid BRequest);
}
