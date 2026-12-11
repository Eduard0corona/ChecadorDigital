using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Hangfire;
using Hangfire.States;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Jobs;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>VerifyIntegrityJob</c> (05 §5.7, §9.2; RNF-026, SEC-009; BLK-F1-015 part 15e) on real SQL Server 2022 with the migrator and a real Blob service
/// (Azurite): every anchored day still <c>Pending</c> is compared with its blobs in WORM and with the ledger, its entries are recomputed from the head
/// anchored the day before, and the day ends <c>Ok</c> or <c>Mismatch</c> with one <c>IntegrityMismatchDetectedV1</c> per finding and a log at
/// <c>Critical</c> without identifiers (the weekly rotation is in <c>VerifyIntegrityJobTests.Rotation.cs</c>). The tampering is done as the owner of the
/// database (a DBA in an emergency, TST-041) or straight on the container of Azurite, which has no immutability policy. Each test has its own database
/// and container.
/// </summary>
public sealed partial class VerifyIntegrityJobTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private const string Mismatches = "IntegrityMismatchDetectedV1";

    private static readonly Guid EmployerOne = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static readonly Guid EmployerTwo = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");

    private static readonly EmployeeId WorkerOne = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000001"));

    private static readonly EmployeeId WorkerTwo = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000002"));

    private static readonly EmployeeId WorkerThree = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000003"));

    private static readonly DateOnly Day = new(2027, 1, 14);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("SEC", "SEC-009")]
    public async Task The_anchored_days_are_verified_in_order_and_left_Ok_without_events_and_at_most_MaxDaysPerRun_in_each_run()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        await AppendAsync(world, TestDatabase.TenantB, WorkerOne, EmployerOne, "ClockIn");

        // The day after: the first entry of the first worker links to its head anchored on the first day; the third worker has nothing.
        world.Clock.Now = At(Day.AddDays(1), 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");

        // And a third day without activity, anchored without employers.
        world.Clock.Now = At(Day.AddDays(3), 0, 10);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(3);
        (await AnchorAsync(world, TestDatabase.TenantB)).ShouldBe(3, "B has the same days Pending while A is verified");

        world.Clock.Now = At(Day.AddDays(3), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA, maxDaysPerRun: 2)).ShouldBe(2);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe(
        [
            (Day, AnchorVerificationStatuses.Ok),
            (Day.AddDays(1), AnchorVerificationStatuses.Ok),
            (Day.AddDays(2), AnchorVerificationStatuses.Pending),
        ]);
        world.Logs.Snapshot().ShouldContain(
            static log => log.Level == LogLevel.Warning && log.Message.Contains("2027-01-16", StringComparison.Ordinal), "the next run goes on from the third day");

        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(0, "nothing is Pending");
        var rows = (await IndexAsync(world, TestDatabase.TenantA)).Anchors;
        rows.ShouldAllBe(static row => row.VerificationStatus == AnchorVerificationStatuses.Ok);
        rows.Select(static row => row.VerifiedAtUtc).Distinct().ShouldBe([new DateTime(2027, 1, 17, 1, 0, 0, DateTimeKind.Utc)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBeEmpty();
        world.Logs.Snapshot().ShouldNotContain(static log => log.Level == LogLevel.Critical);

        // The update that marks a day has no filter by tenant of its own: row-level security keeps the same days of B out of the runs of A.
        (await IndexAsync(world, TestDatabase.TenantB)).Anchors.Select(static row => (row.AnchorDate, row.VerificationStatus, row.VerifiedAtUtc)).ShouldBe(
        [
            (Day, AnchorVerificationStatuses.Pending, (DateTime?)null),
            (Day.AddDays(1), AnchorVerificationStatuses.Pending, (DateTime?)null),
            (Day.AddDays(2), AnchorVerificationStatuses.Pending, (DateTime?)null),
        ]);
        (await EventsAsync(world, TestDatabase.TenantB, Mismatches)).ShouldBeEmpty();
        (await VerifyAsync(world, TestDatabase.TenantB)).ShouldBe(3);
        (await StatusesAsync(world, TestDatabase.TenantB)).ShouldAllBe(static status => status.Status == AnchorVerificationStatuses.Ok);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldAllBe(static status => status.Status == AnchorVerificationStatuses.Ok);
    }

    // TST-041 in part: a day still Pending. Its 30 days already verified and the alert in 24 h at most need the weekly recomputation of part 15e-2.
    [Fact]
    [Trait("TST", "TST-041")]
    [Trait("SEC", "SEC-006")]
    public async Task An_entry_of_the_day_changed_by_a_DBA_after_the_anchor_leaves_the_day_Mismatch_with_the_worker_and_the_seq_in_the_event()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);

        // The owner of the database disables the protection and changes the body of the exit of the first worker; the bytes stay canonical.
        await using (var connection = await world.Database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry
                SET CanonicalBytes = CAST(REPLACE(CAST(CanonicalBytes AS varchar(4000)) COLLATE Latin1_General_100_BIN2, '"ClockOut"', '"ClockOff"') AS varbinary(4000))
                WHERE TenantId = @tenant AND EmployeeId = '{WorkerOne.Value}' AND Seq = 2;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """);
        }

        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);

        var row = (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldHaveSingleItem();
        (row.VerificationStatus, row.VerifiedAtUtc).ShouldBe((AnchorVerificationStatuses.Mismatch, (DateTime?)new DateTime(2027, 1, 15, 1, 0, 0, DateTimeKind.Utc)));
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe([Event(1, Day, WorkerOne, 2)], "the leaves are read from EntryHash, which still holds");

        var logs = world.Logs.Snapshot();
        logs.ShouldContain(
            static log => log.Level == LogLevel.Critical && log.Message.Contains("2027-01-14", StringComparison.Ordinal) && log.Message.Contains("Chain", StringComparison.Ordinal),
            "the alert P1 (RNF-026)");
        logs.ShouldNotContain(static log => log.Message.Contains("0199d000", StringComparison.Ordinal), "no worker in the logs (05 §13.5)");

        // A Mismatch is never cleared by a later run: the discrepancy waits for someone.
        world.Clock.Now = At(Day.AddDays(2), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(0);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).Count.ShouldBe(1);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_history_rewritten_with_valid_hashes_before_the_next_anchor_is_caught_by_the_head_anchored_the_day_before()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        await VerifyAsync(world, TestDatabase.TenantA);

        world.Clock.Now = At(Day.AddDays(1), 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");

        // The owner rewrites the entry of the first day and recomputes every hash of the chain, so the chain is valid on its own and the next anchor takes it.
        world.Clock.Now = At(Day.AddDays(1), 20, 0);
        await RewriteChainAsync(world, WorkerOne, static (seq, bytes) => seq == 1 ? Replace(bytes, "\"ClockIn\"", "\"ClockIX\"") : bytes);
        world.Clock.Now = At(Day.AddDays(2), 0, 10);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(1);

        world.Clock.Now = At(Day.AddDays(2), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe(
        [
            (Day, AnchorVerificationStatuses.Ok),
            (Day.AddDays(1), AnchorVerificationStatuses.Mismatch),
        ], "the first day is not verified again by the daily run, and the run of the 16th is not in its slot of the rotation");
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe(
            [Event(2, Day, WorkerOne, 2)], "the day of the anchored head and the entry before the first one of the day");
    }

    // TST-042 in part, with the next test: a day still Pending. An entry inserted or removed 10 days back, in a day already verified, needs the weekly
    // recomputation of part 15e-2.
    [Fact]
    [Trait("TST", "TST-042")]
    [Trait("SEC", "SEC-007")]
    public async Task An_entry_inserted_in_a_day_already_anchored_changes_the_root_of_its_employer_and_names_its_worker()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);

        // A valid entry recorded in the day already anchored: a clock moved back, or a row inserted with the hashes of the chain.
        world.Clock.Now = At(Day, 12, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");

        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe([Event(4, Day, WorkerTwo, 2)], "its chain is valid: only the anchor tells");
    }

    [Fact]
    [Trait("TST", "TST-042")]
    [Trait("SEC", "SEC-007")]
    public async Task An_entry_removed_from_a_day_already_anchored_changes_the_root_of_its_employer_and_names_the_leaf_left()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);

        // The owner of the database removes the exit of the first worker, the last entry of its chain: what is left of the chain still holds.
        await using (var connection = await world.Database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                DELETE FROM integ.LedgerEntry WHERE TenantId = @tenant AND EmployeeId = '{WorkerOne.Value}' AND Seq = 2;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """);
        }

        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe(
            [Event(4, Day, WorkerOne, 1)], "the leaf of the worker is now its entry before, and its chain is valid: only the anchor tells");
    }

    [Fact]
    [Trait("SEC", "SEC-009")]
    public async Task An_empty_leaves_file_in_worm_is_a_finding_of_the_day_without_a_worker_and_not_a_failure_of_the_run()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);

        // A valid gzip of zero bytes replaces the leaves file of the first employer, and an entry inserted in the day makes the run read that file.
        await world.Container.GetBlobClient(Name(TestDatabase.LeavesBlobPath(TestDatabase.TenantA.Value, Day, EmployerOne)))
            .UploadAsync(BinaryData.FromBytes(Gzip([])), overwrite: true, Token);
        world.Clock.Now = At(Day, 12, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");

        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe(
            [Event(4, Day, null, null), Event(3, Day, null, null)],
            ignoreOrder: true,
            customMessage: "nothing tells which leaf changed, so no worker is named; and the leaves file itself is a finding");
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task A_column_that_no_longer_says_what_the_bytes_say_moves_the_leaf_and_breaks_the_entry()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);

        // The owner moves the entry of the second worker to the other employer in the column only.
        await using (var connection = await world.Database.OpenAsync(TestDatabase.TenantA))
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"""
                DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                UPDATE integ.LedgerEntry SET EmployerId = '{EmployerTwo}' WHERE TenantId = @tenant AND EmployeeId = '{WorkerTwo.Value}' AND Seq = 1;
                ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;
                """);
        }

        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe(
        [
            Event(4, Day, WorkerTwo, 1),
            Event(4, Day, WorkerTwo, 1),
            Event(1, Day, WorkerTwo, 1),
        ], ignoreOrder: true, customMessage: "the leaf leaves one employer and appears in the other; the bytes of the entry still name the first");
    }

    [Fact]
    [Trait("SEC", "SEC-009")]
    public async Task A_worm_blob_missing_or_not_the_one_the_index_keeps_leaves_the_day_Mismatch()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        await AppendAsync(world, TestDatabase.TenantB, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        await AnchorAsync(world, TestDatabase.TenantB);

        // In Azurite there is no immutability policy: the anchor of A disappears and the leaves file of B is replaced.
        await world.Container.GetBlobClient(Name(TestDatabase.AnchorBlobPath(TestDatabase.TenantA.Value, Day))).DeleteAsync(cancellationToken: Token);
        await world.Container.GetBlobClient(Name(TestDatabase.LeavesBlobPath(TestDatabase.TenantB.Value, Day, EmployerOne)))
            .UploadAsync(BinaryData.FromBytes(Gzip("{}\n"u8.ToArray())), overwrite: true, Token);

        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        (await VerifyAsync(world, TestDatabase.TenantB)).ShouldBe(1);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBe([Event(3, Day, null, null)], "the entries of the day still hold");
        (await EventsAsync(world, TestDatabase.TenantB, Mismatches)).ShouldBe([Event(3, Day, null, null)]);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await StatusesAsync(world, TestDatabase.TenantB)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
    }

    [Fact]
    [Trait("SEC", "SEC-006")]
    public async Task Entries_of_a_worker_whose_instants_two_hosts_left_out_of_the_order_of_seq_at_midnight_leave_both_days_Ok()
    {
        // Two hosts write to the same workers around midnight UTC (18:00 in Mexico), one a few milliseconds ahead of the other: the ledger orders by seq, so
        // an entry of the day before can come after an entry of the next day.
        var world = await WorldAsync();

        // The head anchored on the first day for the first worker is its seq 3, after its first entry of the next day, seq 2, and after all of them.
        world.Clock.Now = At(Day, 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 0, 0, 0, 10);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockOut");
        world.Clock.Now = At(Day, 23, 59, 59, 995);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");

        // The same for the second worker, with an entry after them on the next day: the head is inside the entries of that day.
        world.Clock.Now = At(Day, 8, 1);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 0, 0, 0, 20);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");
        world.Clock.Now = At(Day, 23, 59, 59, 990);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(1), 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");

        // The only entry of the first day of the third worker comes after its entry of the next day.
        world.Clock.Now = At(Day.AddDays(1), 0, 0, 0, 30);
        await AppendAsync(world, TestDatabase.TenantA, WorkerThree, EmployerTwo, "ClockIn");
        world.Clock.Now = At(Day, 23, 59, 59, 985);
        await AppendAsync(world, TestDatabase.TenantA, WorkerThree, EmployerTwo, "ClockOut");

        world.Clock.Now = At(Day.AddDays(2), 0, 10);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(2);
        world.Clock.Now = At(Day.AddDays(2), 1, 0);
        (await VerifyAsync(world, TestDatabase.TenantA)).ShouldBe(2);
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe(
            [(Day, AnchorVerificationStatuses.Ok), (Day.AddDays(1), AnchorVerificationStatuses.Ok)], "nothing was tampered with");
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldBeEmpty();
        world.Logs.Snapshot().ShouldNotContain(static log => log.Level == LogLevel.Critical, "no false alert P1");
    }

    [Fact]
    public async Task Two_runs_of_the_same_tenant_at_once_mark_the_day_once_and_publish_its_findings_once()
    {
        var world = await WorldAsync();
        await DayOneAsync(world);
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await AnchorAsync(world, TestDatabase.TenantA);
        world.Clock.Now = At(Day, 12, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");

        // Both runs read the day as Pending and verify it before either opens its transaction: the second loses the conditional update.
        world.Clock.Now = At(Day.AddDays(1), 1, 0);
        var barrier = new Barrier(2);
        var runs = await Task.WhenAll(
            Task.Run(() => VerifyAsync(world, TestDatabase.TenantA, unitOfWork: inner => new BarrierUnitOfWork(inner, barrier))),
            Task.Run(() => VerifyAsync(world, TestDatabase.TenantA, unitOfWork: inner => new BarrierUnitOfWork(inner, barrier))));

        runs.Order().ToArray().ShouldBe([0, 1], "the run that lost the conditional update marked nothing");
        (await StatusesAsync(world, TestDatabase.TenantA)).ShouldBe([(Day, AnchorVerificationStatuses.Mismatch)]);
        (await EventsAsync(world, TestDatabase.TenantA, Mismatches)).ShouldHaveSingleItem("the transaction that lost published nothing");
    }

    [Fact]
    public void The_index_matches_the_worm_document_only_when_every_field_and_every_root_say_the_same()
    {
        var tenant = TestDatabase.TenantA.Value;
        var previous = AnchorV1.Genesis(tenant);
        var employers = new[]
        {
            AnchorV1.Employer(EmployerOne, [new AnchorLeafV1(WorkerOne.Value, 2, Hash(2)), new AnchorLeafV1(WorkerTwo.Value, 1, Hash(1))]),
            AnchorV1.Employer(EmployerTwo, [new AnchorLeafV1(WorkerThree.Value, 4, Hash(4))]),
        };
        var document = AnchorDocumentV1.Create(
            tenant, Day, previous, employers, new AnchorAuditHeadV1(5, Hash(5)), new DateTimeOffset(2027, 1, 15, 0, 10, 0, 123, TimeSpan.Zero), "Jornada.Worker/1.0.0");
        var bytes = document.Canonicalize();
        var row = new DailyAnchor
        {
            AnchorDate = Day,
            AnchorSha256 = SHA256.HashData(bytes),
            PrevAnchorSha256 = previous,
            TenantRoot = document.TenantRoot.ToArray(),
            AuditSeq = 5,
            AuditEntryHash = Hash(5),
            LeafTotal = 3,
            GeneratedAtUtc = new DateTime(2027, 1, 15, 0, 10, 0, 123, DateTimeKind.Utc),
            Generator = "Jornada.Worker/1.0.0",
        };
        var roots = employers.Select(static employer => new DailyMerkleRoot
        {
            AnchorDate = Day,
            EmployerId = employer.Employer,
            LeafCount = employer.LeafCount,
            MerkleRoot = employer.Root.ToArray(),
        }).ToList();

        VerifyIntegrityJob.Indexed(tenant, row, roots, previous, bytes).ShouldNotBeNull().Canonicalize().ShouldBe(bytes);

        VerifyIntegrityJob.Indexed(tenant, row, roots, previous, null).ShouldBeNull("no blob");
        VerifyIntegrityJob.Indexed(tenant, row, roots, null, bytes).ShouldBeNull("the index skips the day before");
        VerifyIntegrityJob.Indexed(tenant, row, roots, Hash(9), bytes).ShouldBeNull("chained to another day before");
        VerifyIntegrityJob.Indexed(TestDatabase.TenantB.Value, row, roots, AnchorV1.Genesis(TestDatabase.TenantB.Value), bytes).ShouldBeNull("another tenant");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.AnchorDate = Day.AddDays(1)), roots, previous, bytes).ShouldBeNull("another day");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.AnchorSha256 = Hash(7)), roots, previous, bytes).ShouldBeNull("another hash");
        VerifyIntegrityJob.Indexed(tenant, row, roots, previous, bytes.Append((byte)'\n').ToArray()).ShouldBeNull("other bytes");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.PrevAnchorSha256 = Hash(9)), roots, previous, bytes).ShouldBeNull("PrevAnchorSha256");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.TenantRoot = Hash(9)), roots, previous, bytes).ShouldBeNull("TenantRoot");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.AuditSeq = 6), roots, previous, bytes).ShouldBeNull("AuditSeq");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.AuditEntryHash = Hash(6)), roots, previous, bytes).ShouldBeNull("AuditEntryHash");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.LeafTotal = 4), roots, previous, bytes).ShouldBeNull("LeafTotal");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.Generator = "Jornada.Worker/1.0.1"), roots, previous, bytes).ShouldBeNull("Generator");
        VerifyIntegrityJob.Indexed(tenant, Copy(row, static copy => copy.GeneratedAtUtc = copy.GeneratedAtUtc.AddMilliseconds(1)), roots, previous, bytes)
            .ShouldBeNull("GeneratedAtUtc");
        VerifyIntegrityJob.Indexed(tenant, row, roots[..1], previous, bytes).ShouldBeNull("a root missing");
        VerifyIntegrityJob.Indexed(tenant, row, [roots[0], Root(roots[1], static copy => copy.LeafCount = 2)], previous, bytes).ShouldBeNull("another leaf count");
        VerifyIntegrityJob.Indexed(tenant, row, [roots[0], Root(roots[1], static copy => copy.MerkleRoot = Hash(9))], previous, bytes).ShouldBeNull("another root");
        VerifyIntegrityJob.Indexed(tenant, row, [roots[0], Root(roots[1], static copy => copy.EmployerId = Guid.Empty)], previous, bytes).ShouldBeNull("another employer");
    }

    [Fact]
    public void The_first_differing_leaf_is_the_one_of_the_ledger_unless_the_ledger_lost_the_worker()
    {
        // The leaves are compared by instance: a record with a ReadOnlyMemory compares it by reference, and FirstDifference returns one of its inputs.
        AnchorLeafV1 Leaf(EmployeeId employee, long seq, int hash = 0) => new(employee.Value, seq, Hash(hash == 0 ? (int)seq : hash));
        AnchorLeafV1[] anchored = [Leaf(WorkerOne, 2), Leaf(WorkerTwo, 1), Leaf(WorkerThree, 4)];
        var laterSeq = Leaf(WorkerTwo, 2);
        var otherHash = Leaf(WorkerTwo, 1, 9);

        VerifyIntegrityJob.FirstDifference(anchored, [Leaf(WorkerOne, 2), Leaf(WorkerTwo, 1), Leaf(WorkerThree, 4)]).ShouldBeNull("the same leaves, by value");
        VerifyIntegrityJob.FirstDifference([], []).ShouldBeNull();
        VerifyIntegrityJob.FirstDifference(anchored, [anchored[0], laterSeq, anchored[2]]).ShouldBeSameAs(laterSeq, "a later seq");
        VerifyIntegrityJob.FirstDifference(anchored, [anchored[0], otherHash, anchored[2]]).ShouldBeSameAs(otherHash, "another hash");
        VerifyIntegrityJob.FirstDifference(anchored, [anchored[0], anchored[2]]).ShouldBeSameAs(anchored[1], "the ledger lost the worker");
        VerifyIntegrityJob.FirstDifference(anchored, [.. anchored[..2]]).ShouldBeSameAs(anchored[2], "the ledger lost the last worker");
        VerifyIntegrityJob.FirstDifference(anchored[1..], anchored).ShouldBeSameAs(anchored[0], "a worker the anchor does not have");
        VerifyIntegrityJob.FirstDifference([], anchored).ShouldBeSameAs(anchored[0]);
        VerifyIntegrityJob.FirstDifference(anchored, []).ShouldBeSameAs(anchored[0]);
    }

    [Fact]
    public void The_columns_of_an_entry_match_only_what_its_bytes_say()
    {
        var tenant = TestDatabase.TenantA.Value;
        var source = Guid.Parse("0199e000-0000-7000-8000-000000000001");
        var recordedAt = new DateTimeOffset(2027, 1, 14, 8, 0, 0, 123, TimeSpan.Zero);
        var bytes = LedgerEntryV1.Canonicalize(tenant, EmployerOne, WorkerOne.Value, 1, "PunchRecorded", source, recordedAt, new JsonObject { ["punchType"] = "ClockIn" });
        var entry = new VerifyIntegrityJob.LedgerRow(1, "PunchRecorded", source, EmployerOne, recordedAt.UtcDateTime, bytes, [], []);

        VerifyIntegrityJob.ColumnsMatch(entry).ShouldBeTrue();
        VerifyIntegrityJob.ColumnsMatch(entry with { EmployerId = EmployerTwo }).ShouldBeFalse("EmployerId");
        VerifyIntegrityJob.ColumnsMatch(entry with { EntryType = "CorrectionApplied" }).ShouldBeFalse("EntryType");
        VerifyIntegrityJob.ColumnsMatch(entry with { SourceId = Guid.Empty }).ShouldBeFalse("SourceId");
        VerifyIntegrityJob.ColumnsMatch(entry with { RecordedAtUtc = entry.RecordedAtUtc.AddMilliseconds(1) }).ShouldBeFalse("RecordedAtUtc");
        VerifyIntegrityJob.ColumnsMatch(entry with { CanonicalBytes = "{}"u8.ToArray() }).ShouldBeFalse("bytes that are not an entry");
    }

    [Fact]
    public async Task The_fan_out_enqueues_the_job_of_each_tenant_with_a_ledger_in_the_queue_critical_at_01_00_UTC()
    {
        var client = new RecordingClient();
        await new VerifyIntegrityFanOut(new Tenants([TestDatabase.TenantA, TestDatabase.TenantB]), client).RunAsync(Token);

        client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name)).Distinct().ShouldBe([
            (typeof(VerifyIntegrityJob), nameof(VerifyIntegrityJob.RunAsync), JornadaQueues.Critical, EnqueuedState.StateName),
        ]);
        client.Created.Select(static created => created.Job.Args[0]).ShouldBe([TestDatabase.TenantA, TestDatabase.TenantB]);
        (VerifyIntegritySchedule.RecurringJobId, VerifyIntegritySchedule.Cron, VerifyIntegritySchedule.TimeZone)
            .ShouldBe(("verify-integrity", "0 1 * * *", "Etc/UTC"), "05 §9.2: 01:00 UTC");
        RetryAttempts(typeof(VerifyIntegrityJob).GetMethod(nameof(VerifyIntegrityJob.RunAsync))!).ShouldBe(3);
        RetryAttempts(typeof(VerifyIntegrityFanOut).GetMethod(nameof(VerifyIntegrityFanOut.RunAsync))!).ShouldBe(5);
    }

    // The first day of most tests: two workers under the first employer (the first with two entries) and one under the second.
    private static async Task DayOneAsync(AnchorWorld world)
    {
        world.Clock.Now = At(Day, 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day, 8, 1);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day, 8, 2);
        await AppendAsync(world, TestDatabase.TenantA, WorkerThree, EmployerTwo, "ClockIn");
        world.Clock.Now = At(Day, 17, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockOut");
    }

    // Rewrites the chain of a worker of A as the owner of the database: the bytes the function gives, with every PrevHash and EntryHash recomputed.
    private static async Task RewriteChainAsync(AnchorWorld world, EmployeeId employee, Func<long, byte[], byte[]> rewrite)
    {
        await using var connection = await world.Database.OpenAsync(TestDatabase.TenantA);
        var entries = new List<(long Seq, byte[] Bytes)>();
        await using (var read = connection.CreateCommand())
        {
            read.CommandText = "SELECT Seq, CanonicalBytes FROM integ.LedgerEntry WHERE TenantId = @tenant AND EmployeeId = @employee ORDER BY Seq;";
            read.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            read.Parameters.AddWithValue("@employee", employee.Value);
            await using var reader = await read.ExecuteReaderAsync(Token);
            while (await reader.ReadAsync(Token))
            {
                entries.Add((reader.GetInt64(0), (byte[])reader.GetValue(1)));
            }
        }

        await AppendOnlyTests.ExecuteAsync(connection, "DISABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;");
        byte[] previous = LedgerV1.Genesis(TestDatabase.TenantA.Value, employee.Value);
        foreach (var (seq, bytes) in entries)
        {
            var rewritten = rewrite(seq, bytes);
            var hash = LedgerV1.EntryHash(previous, rewritten);
            await using var update = connection.CreateCommand();
            update.CommandText = """
                UPDATE integ.LedgerEntry SET CanonicalBytes = @bytes, PrevHash = @previous, EntryHash = @hash
                WHERE TenantId = @tenant AND EmployeeId = @employee AND Seq = @seq;
                """;
            update.Parameters.AddWithValue("@bytes", rewritten);
            update.Parameters.AddWithValue("@previous", previous);
            update.Parameters.AddWithValue("@hash", hash);
            update.Parameters.AddWithValue("@tenant", TestDatabase.TenantA.Value);
            update.Parameters.AddWithValue("@employee", employee.Value);
            update.Parameters.AddWithValue("@seq", seq);
            (await update.ExecuteNonQueryAsync(Token)).ShouldBe(1);
            previous = hash;
        }

        await AppendOnlyTests.ExecuteAsync(connection, "ENABLE TRIGGER integ.TR_LedgerEntry_AppendOnly ON integ.LedgerEntry;");
    }

    private static async Task<List<(DateOnly Day, string Status)>> StatusesAsync(AnchorWorld world, TenantId tenant) =>
        [.. (await IndexAsync(world, tenant)).Anchors.Select(static row => (row.AnchorDate, row.VerificationStatus))];

    // The payload of an IntegrityMismatchDetectedV1 as the outbox keeps it: the kind by its number, the day, the worker and the seq.
    private static string Event(int kind, DateOnly day, EmployeeId? employee, long? seq) =>
        new JsonObject
        {
            ["kind"] = kind,
            ["anchorDate"] = AnchorDocumentV1.FormatDate(day),
            ["employeeId"] = employee is { } id ? id.Value.ToString("D") : null,
            ["seq"] = seq,
        }.ToJsonString();

    private static byte[] Replace(byte[] bytes, string value, string replacement)
    {
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        text.ShouldContain(value);
        return System.Text.Encoding.UTF8.GetBytes(text.Replace(value, replacement, StringComparison.Ordinal));
    }

    private static DailyAnchor Copy(DailyAnchor row, Action<DailyAnchor> change)
    {
        var copy = new DailyAnchor
        {
            AnchorDate = row.AnchorDate,
            AnchorSha256 = row.AnchorSha256,
            PrevAnchorSha256 = row.PrevAnchorSha256,
            TenantRoot = row.TenantRoot,
            AuditSeq = row.AuditSeq,
            AuditEntryHash = row.AuditEntryHash,
            LeafTotal = row.LeafTotal,
            GeneratedAtUtc = row.GeneratedAtUtc,
            Generator = row.Generator,
        };
        change(copy);
        return copy;
    }

    private static DailyMerkleRoot Root(DailyMerkleRoot root, Action<DailyMerkleRoot> change)
    {
        var copy = new DailyMerkleRoot { AnchorDate = root.AnchorDate, EmployerId = root.EmployerId, LeafCount = root.LeafCount, MerkleRoot = root.MerkleRoot };
        change(copy);
        return copy;
    }

    // The Attempts of the AutomaticRetry of a method, read from its metadata: constructing the attribute asks the global log provider of Hangfire for a
    // logger, and another test of the run may have disposed the factory behind it.
    private static int RetryAttempts(MethodInfo method) =>
        (int)method.GetCustomAttributesData().Single(static data => data.AttributeType == typeof(AutomaticRetryAttribute))
            .NamedArguments.Single(static argument => argument.MemberName == nameof(AutomaticRetryAttribute.Attempts)).TypedValue.Value!;

    private static Instant At(DateOnly day, int hour, int minute) => Instant.FromUtc(day.Year, day.Month, day.Day, hour, minute);

    private static Instant At(DateOnly day, int hour, int minute, int second, int millisecond) =>
        Instant.FromUtc(day.Year, day.Month, day.Day, hour, minute, second) + Duration.FromMilliseconds(millisecond);

    private static byte[] Hash(int seed) => SHA256.HashData([(byte)seed]);

    private static string Name(string path) => AnchorBlobPaths.BlobName(path);

    private Task<AnchorWorld> WorldAsync() => AnchorWorld.CreateAsync(sql, azurite, At(Day, 0, 0));
}
