using System.Reflection;
using System.Security.Cryptography;
using Hangfire;
using Hangfire.States;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Jobs;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Persistence;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Contracts.Tenants;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>AnchorDailyRootsJob</c> (05 §5.6, §9.2; BLK-F1-015 part 15d) on real SQL Server 2022 with the migrator and a real Blob service (Azurite): the
/// <c>anchor.json</c> of each UTC day and the leaves files of its employers in the WORM container, then <c>integ.DailyAnchor</c>, its
/// <c>integ.DailyMerkleRoot</c> rows and <c>DailyAnchorCreatedV1</c> in one transaction (06 §10.3); the chain that <c>jornada-verify</c> recomputes from
/// the blobs (TST-043 without the immutability policy, which runs in staging, part 15g); the days behind; the retry that completes the rows with the blobs
/// a dead run left; and a blob that the ledger does not explain, never overwritten nor indexed. Each test has its own database and container.
/// </summary>
public sealed class AnchorDailyRootsJobTests(SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static readonly Guid EmployerOne = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static readonly Guid EmployerTwo = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");

    private static readonly EmployeeId WorkerOne = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000001"));

    private static readonly EmployeeId WorkerTwo = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000002"));

    private static readonly EmployeeId WorkerThree = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-000000000003"));

    // A worker of tenant B under the same employer id as the workers of A: a leaf of B among those of A would show in the leaves of EmployerOne.
    private static readonly EmployeeId WorkerOfB = EmployeeId.From(Guid.Parse("0199d000-0000-7000-8000-0000000000b1"));

    private static readonly DateOnly Day = new(2027, 1, 14);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-043")]
    public async Task A_day_is_anchored_in_the_worm_container_and_indexed_and_jornada_verify_recomputes_it_from_the_blobs()
    {
        var world = await WorldAsync();
        world.Clock.Now = At(Day, 8, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day, 8, 1);
        await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day, 8, 2);
        await AppendAsync(world, TestDatabase.TenantA, WorkerThree, EmployerTwo, "ClockIn");
        world.Clock.Now = At(Day, 17, 0);
        var lastOfWorkerOne = await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockOut");
        world.Clock.Now = At(Day, 23, 59) + Duration.FromMilliseconds(59_999);
        var lastOfB = await AppendAsync(world, TestDatabase.TenantB, WorkerOfB, EmployerOne, "ClockIn");

        // An entry of midnight exactly (the end of the day, not included) belongs to the anchor of the day it starts, never to the one that ends there.
        world.Clock.Now = At(Day.AddDays(1), 0, 0);
        var midnight = await AppendAsync(world, TestDatabase.TenantA, WorkerTwo, EmployerOne, "ClockOut");

        world.Clock.Now = At(Day.AddDays(1), 0, 10) + Duration.FromMilliseconds(123);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(1, "the chain of the tenant starts on the day of its first entry, which is yesterday");

        var tenant = TestDatabase.TenantA.Value;
        (await BlobsAsync(world.Container)).ShouldBe(
        [
            Name(TestDatabase.AnchorBlobPath(tenant, Day)),
            Name(TestDatabase.LeavesBlobPath(tenant, Day, EmployerOne)),
            Name(TestDatabase.LeavesBlobPath(tenant, Day, EmployerTwo)),
        ], "the other tenant is not touched by the job of this one");

        var anchor = await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, Day));
        var leavesOne = Gunzip(await ContentAsync(world.Container, TestDatabase.LeavesBlobPath(tenant, Day, EmployerOne)));
        var leavesTwo = Gunzip(await ContentAsync(world.Container, TestDatabase.LeavesBlobPath(tenant, Day, EmployerTwo)));
        var verification = AnchorVerifier.Verify(
            tenant,
            [new StoredAnchor(anchor, new Dictionary<Guid, ReadOnlyMemory<byte>> { [EmployerOne] = leavesOne, [EmployerTwo] = leavesTwo })],
            Day);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(1);

        var document = AnchorDocumentV1.Parse(anchor);
        document.Date.ShouldBe(Day);
        document.PrevAnchorSha256.ToArray().ShouldBe(AnchorV1.Genesis(tenant), "the first document of the tenant follows its genesis");
        document.Employers.Select(static employer => (employer.Employer, employer.LeafCount)).ShouldBe([(EmployerOne, 2), (EmployerTwo, 1)]);
        document.Audit.Seq.ShouldBe(0, "the tenant has no audit entry yet");
        document.Audit.EntryHash.ToArray().ShouldBe(AuditV1.Genesis(tenant), "the genesis of its audit log");
        document.GeneratedAt.ShouldBe("2027-01-15T00:10:00.123Z");
        document.Generator.ShouldBe(AnchorDailyRootsJob.Generator);
        document.Generator.ShouldStartWith("Jornada.Worker/");

        // The leaf of a worker is its last entry of the day under that employer.
        var leaves = AnchorV1.ParseLeavesFile(leavesOne);
        leaves.Select(static leaf => (leaf.Employee, leaf.Seq)).ShouldBe([(WorkerOne.Value, 2L), (WorkerTwo.Value, 1L)], "nothing of tenant B");
        leaves[0].EntryHash.ToArray().ShouldBe(lastOfWorkerOne.EntryHash.ToArray());
        AnchorV1.ParseLeavesFile(leavesTwo).Select(static leaf => leaf.Employee).ShouldBe([WorkerThree.Value]);

        var rows = await IndexAsync(world, TestDatabase.TenantA);
        var row = rows.Anchors.ShouldHaveSingleItem();
        row.AnchorDate.ShouldBe(Day);
        row.AnchorSha256.ShouldBe(SHA256.HashData(anchor), "the hash of the bytes of the blob");
        row.PrevAnchorSha256.ShouldBe(AnchorV1.Genesis(tenant));
        row.TenantRoot.ShouldBe(document.TenantRoot.ToArray());
        row.AuditSeq.ShouldBe(0);
        row.AuditEntryHash.ShouldBe(AuditV1.Genesis(tenant));
        row.LeafTotal.ShouldBe(3);
        row.BlobPath.ShouldBe(TestDatabase.AnchorBlobPath(tenant, Day));
        var properties = (await world.Container.GetBlobClient(Name(row.BlobPath)).GetPropertiesAsync(cancellationToken: Token)).Value;
        row.BlobETag.ShouldBe(properties.ETag.ToString());
        row.BlobVersionId.ShouldBe(properties.VersionId);
        row.GeneratedAtUtc.ShouldBe(new DateTime(2027, 1, 15, 0, 10, 0, 123, DateTimeKind.Utc));
        row.Generator.ShouldBe(AnchorDailyRootsJob.Generator);
        (row.VerificationStatus, row.VerifiedAtUtc).ShouldBe((AnchorVerificationStatuses.Pending, (DateTime?)null), "VerifyIntegrityJob verifies it later");
        rows.Roots.Select(static root => (root.EmployerId, root.LeafCount, root.LeavesBlobPath)).ShouldBe(
        [
            (EmployerOne, 2, TestDatabase.LeavesBlobPath(tenant, Day, EmployerOne)),
            (EmployerTwo, 1, TestDatabase.LeavesBlobPath(tenant, Day, EmployerTwo)),
        ]);
        rows.Roots[0].MerkleRoot.ShouldBe(document.Employers[0].Root.ToArray());
        rows.Roots[0].LeavesSha256.ShouldBe(SHA256.HashData(leavesOne), "LeavesSha256 is of the file without compression (ADR-IMP-009)");
        rows.Roots[1].LeavesSha256.ShouldBe(SHA256.HashData(leavesTwo));

        (await EventsAsync(world, TestDatabase.TenantA)).ShouldBe(["""{"anchorDate":"2027-01-14"}"""]);

        // The next run of the same night finds the day indexed: nothing more is written.
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(0);
        (await BlobsAsync(world.Container)).Count.ShouldBe(3);
        (await EventsAsync(world, TestDatabase.TenantA)).Count.ShouldBe(1);
        (await IndexAsync(world, TestDatabase.TenantB)).Anchors.ShouldBeEmpty("row-level security: the job of A never indexes B");

        // The job of B anchors its own day: its entry of 23:59:59.999 is still of that day, and only its own.
        (await AnchorAsync(world, TestDatabase.TenantB)).ShouldBe(1);
        var tenantB = TestDatabase.TenantB.Value;
        var anchorOfB = AnchorDocumentV1.Parse(await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenantB, Day)));
        (anchorOfB.Tenant, anchorOfB.Date).ShouldBe((tenantB, Day));
        anchorOfB.PrevAnchorSha256.ToArray().ShouldBe(AnchorV1.Genesis(tenantB));
        anchorOfB.Employers.Select(static employer => (employer.Employer, employer.LeafCount)).ShouldBe([(EmployerOne, 1)]);
        var leavesOfB = AnchorV1.ParseLeavesFile(Gunzip(await ContentAsync(world.Container, TestDatabase.LeavesBlobPath(tenantB, Day, EmployerOne))));
        var leafOfB = leavesOfB.ShouldHaveSingleItem("nothing of tenant A");
        (leafOfB.Employee, leafOfB.Seq).ShouldBe((WorkerOfB.Value, 1L));
        leafOfB.EntryHash.ToArray().ShouldBe(lastOfB.EntryHash.ToArray());
        (await IndexAsync(world, TestDatabase.TenantB)).Anchors.ShouldHaveSingleItem().AnchorDate.ShouldBe(Day);
        (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldHaveSingleItem("the job of B never indexes A").AnchorSha256.ShouldBe(row.AnchorSha256);
        (await EventsAsync(world, TestDatabase.TenantA)).Count.ShouldBe(1);
        (await EventsAsync(world, TestDatabase.TenantB)).ShouldBe(["""{"anchorDate":"2027-01-14"}"""]);

        // The next night anchors the day that starts at midnight, with the entry of midnight as its only leaf.
        world.Clock.Now = At(Day.AddDays(2), 0, 10);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        var leavesOfNextDay = AnchorV1.ParseLeavesFile(Gunzip(await ContentAsync(world.Container, TestDatabase.LeavesBlobPath(tenant, Day.AddDays(1), EmployerOne))));
        var leafOfMidnight = leavesOfNextDay.ShouldHaveSingleItem();
        (leafOfMidnight.Employee, leafOfMidnight.Seq).ShouldBe((WorkerTwo.Value, 2L));
        leafOfMidnight.EntryHash.ToArray().ShouldBe(midnight.EntryHash.ToArray());
    }

    [Fact]
    [Trait("TST", "TST-043")]
    public async Task The_days_behind_are_anchored_in_order_with_the_days_without_activity_and_at_most_MaxDaysPerRun_in_each_run()
    {
        var world = await WorldAsync();
        var first = new DateOnly(2027, 1, 10);
        world.Clock.Now = At(first, 12, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        await AddAuditHeadAsync(world.Database.ConnectionString, TestDatabase.TenantA, 7, Enumerable.Repeat((byte)7, 32).ToArray());

        world.Clock.Now = At(new DateOnly(2027, 1, 14), 0, 10);
        (await AnchorAsync(world, TestDatabase.TenantA, maxDaysPerRun: 2)).ShouldBe(2, "the 10th and the 11th");
        (await AnchorAsync(world, TestDatabase.TenantA, maxDaysPerRun: 2)).ShouldBe(2, "the 12th and the 13th");
        (await AnchorAsync(world, TestDatabase.TenantA, maxDaysPerRun: 2)).ShouldBe(0, "nothing after yesterday");

        var tenant = TestDatabase.TenantA.Value;
        var days = Enumerable.Range(0, 4).Select(first.AddDays).ToList();
        var anchors = new List<StoredAnchor>();
        foreach (var day in days)
        {
            anchors.Add(new StoredAnchor(await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, day))));
        }

        var verification = AnchorVerifier.Verify(tenant, anchors, days[^1]);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(4, "one document per day, chained, through yesterday");
        anchors.Select(static stored => AnchorDocumentV1.Parse(stored.Bytes).Employers.Count).ShouldBe([1, 0, 0, 0], "a day without activity has no employers");
        anchors.Select(static stored => AnchorDocumentV1.Parse(stored.Bytes).Audit.Seq).ShouldAllBe(static seq => seq == 7, "the head of the audit log when generated");
        (await BlobsAsync(world.Container)).Count.ShouldBe(5, "four documents and the leaves of the only employer of the 10th");

        var rows = await IndexAsync(world, TestDatabase.TenantA);
        rows.Anchors.Select(static row => row.AnchorDate).ShouldBe(days);
        rows.Anchors.Select(static row => row.LeafTotal).ShouldBe([1, 0, 0, 0]);
        rows.Roots.ShouldHaveSingleItem().AnchorDate.ShouldBe(first);
        (await EventsAsync(world, TestDatabase.TenantA)).Count.ShouldBe(4);

        // A tenant without entries starts its chain yesterday, at its own genesis.
        (await AnchorAsync(world, TestDatabase.TenantB)).ShouldBe(1);
        var other = AnchorDocumentV1.Parse(await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(TestDatabase.TenantB.Value, days[^1])));
        other.PrevAnchorSha256.ToArray().ShouldBe(AnchorV1.Genesis(TestDatabase.TenantB.Value));
        other.Employers.ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-107")]
    public async Task A_run_that_died_between_the_blobs_and_the_rows_is_completed_by_the_retry_with_the_blobs_it_left()
    {
        var world = await WorldAsync();
        world.Clock.Now = At(Day, 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        await AppendAsync(world, TestDatabase.TenantA, WorkerThree, EmployerTwo, "ClockIn");
        await AddAuditHeadAsync(world.Database.ConnectionString, TestDatabase.TenantA, 3, Enumerable.Repeat((byte)3, 32).ToArray());

        // The worker dies after the blobs (06 §10.3): the transaction never runs.
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await Should.ThrowAsync<IOException>(() => AnchorAsync(world, TestDatabase.TenantA, unitOfWork: new DeadUnitOfWork()));
        var tenant = TestDatabase.TenantA.Value;
        (await BlobsAsync(world.Container)).Count.ShouldBe(3);
        (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldBeEmpty();
        (await EventsAsync(world, TestDatabase.TenantA)).ShouldBeEmpty("the event goes in the transaction that did not run");
        var anchor = await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, Day));
        var etag = (await world.Container.GetBlobClient(Name(TestDatabase.AnchorBlobPath(tenant, Day))).GetPropertiesAsync(cancellationToken: Token)).Value.ETag;

        // The retry runs later and the audit log moved meanwhile: it adopts the blob as it is, with its instant and its head.
        await AddAuditHeadAsync(world.Database.ConnectionString, TestDatabase.TenantA, 9, Enumerable.Repeat((byte)9, 32).ToArray());
        world.Clock.Now = At(Day.AddDays(1), 0, 25);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(1);

        (await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, Day))).ShouldBe(anchor, "a WORM blob is never written again");
        (await world.Container.GetBlobClient(Name(TestDatabase.AnchorBlobPath(tenant, Day))).GetPropertiesAsync(cancellationToken: Token)).Value.ETag.ShouldBe(etag);
        var row = (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldHaveSingleItem();
        row.AnchorSha256.ShouldBe(SHA256.HashData(anchor));
        row.GeneratedAtUtc.ShouldBe(new DateTime(2027, 1, 15, 0, 10, 0, DateTimeKind.Utc), "the instant of the run that wrote the blob");
        row.AuditSeq.ShouldBe(3, "the head that run read");
        row.BlobETag.ShouldBe(etag.ToString());
        (await IndexAsync(world, TestDatabase.TenantA)).Roots.Count.ShouldBe(2);
        (await EventsAsync(world, TestDatabase.TenantA)).Count.ShouldBe(1);
    }

    [Fact]
    [Trait("SEC", "SEC-007")]
    public async Task A_worm_blob_that_the_ledger_does_not_explain_is_never_overwritten_and_the_day_is_not_indexed()
    {
        var world = await WorldAsync();
        world.Clock.Now = At(Day, 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        await AppendAsync(world, TestDatabase.TenantB, WorkerOne, EmployerOne, "ClockIn");
        var tenant = TestDatabase.TenantA.Value;

        // An anchor of the day for A that does not list the employer the ledger has.
        var foreign = AnchorDocumentV1.Create(tenant, Day, AnchorV1.Genesis(tenant), [], new AnchorAuditHeadV1(0, AuditV1.Genesis(tenant)),
            new DateTimeOffset(2027, 1, 15, 0, 10, 0, TimeSpan.Zero), "Other/1").Canonicalize();
        await WriteAsync(world, TestDatabase.TenantA, store => store.AnchorPath(Day), foreign);

        // And leaves of the day for B that are not those of its ledger.
        await WriteAsync(world, TestDatabase.TenantB, store => store.LeavesPath(Day, EmployerOne), Gzip("{}\n"u8.ToArray()));

        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await Should.ThrowAsync<InvalidOperationException>(() => AnchorAsync(world, TestDatabase.TenantA));
        await Should.ThrowAsync<InvalidOperationException>(() => AnchorAsync(world, TestDatabase.TenantB));

        (await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, Day))).ShouldBe(foreign);
        (await BlobsAsync(world.Container)).ShouldBe(
        [
            Name(TestDatabase.AnchorBlobPath(tenant, Day)),
            Name(TestDatabase.LeavesBlobPath(tenant, Day, EmployerOne)),
            Name(TestDatabase.LeavesBlobPath(TestDatabase.TenantB.Value, Day, EmployerOne)),
        ], "the leaves of A are those of its ledger; B never got to its document");
        (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldBeEmpty();
        (await IndexAsync(world, TestDatabase.TenantB)).Anchors.ShouldBeEmpty();
        (await EventsAsync(world, TestDatabase.TenantA)).ShouldBeEmpty();
        var logs = world.Logs.Snapshot();
        logs.Where(static log => log.Level == LogLevel.Critical).Select(static log => log.Message).ShouldBe(
        [
            "The WORM Anchor of the anchor of 2027-01-14 does not match the ledger; the day is not indexed (alert P1, RNF-026).",
            "The WORM Leaves of the anchor of 2027-01-14 does not match the ledger; the day is not indexed (alert P1, RNF-026).",
        ], "one alert P1 for each run: the document of A and the leaves of B (RNF-026)");
        logs.ShouldNotContain(static log => log.Message.Contains("0199d000", StringComparison.Ordinal), "no worker in the logs (05 §13.5)");
    }

    [Fact]
    public async Task Two_runs_of_the_same_tenant_at_once_leave_one_anchor_and_neither_fails()
    {
        var world = await WorldAsync();
        world.Clock.Now = At(Day, 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");

        // Both runs read that the day is not indexed and write or adopt the blobs before either opens its transaction: one inserts the rows, the other
        // collides on the primary key and accepts the row of the first, which has its anchorSha256.
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        var barrier = new Barrier(2);
        var runs = await Task.WhenAll(
            Task.Run(() => AnchorWrappedAsync(world, TestDatabase.TenantA, unitOfWork: inner => new BarrierUnitOfWork(inner, barrier))),
            Task.Run(() => AnchorWrappedAsync(world, TestDatabase.TenantA, unitOfWork: inner => new BarrierUnitOfWork(inner, barrier))));

        runs.ShouldBe([1, 1], "each run anchored the day: the one that lost on the key adopted the row of the other");
        (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldHaveSingleItem();
        (await IndexAsync(world, TestDatabase.TenantA)).Roots.ShouldHaveSingleItem();
        (await BlobsAsync(world.Container)).Count.ShouldBe(2);
        (await EventsAsync(world, TestDatabase.TenantA)).ShouldHaveSingleItem("the transaction that lost rolled back its event");
        world.Logs.Snapshot().ShouldNotContain(static log => log.Level == LogLevel.Critical);
    }

    [Fact]
    [Trait("TST", "TST-107")]
    public async Task A_first_run_that_died_before_its_rows_starts_the_chain_and_a_retry_on_a_later_day_goes_on_from_its_document()
    {
        // A tenant without entries: its first run anchors yesterday at its genesis, writes the document and dies before the rows (06 §10.3).
        var world = await WorldAsync();
        var tenant = TestDatabase.TenantA.Value;
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        await Should.ThrowAsync<IOException>(() => AnchorAsync(world, TestDatabase.TenantA, unitOfWork: new DeadUnitOfWork()));
        var first = await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, Day));
        AnchorDocumentV1.Parse(first).PrevAnchorSha256.ToArray().ShouldBe(AnchorV1.Genesis(tenant));
        (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldBeEmpty();

        // Its first entry comes the day after, and the next run is two days later: yesterday and the day of the first entry are no longer the day it wrote.
        world.Clock.Now = At(Day.AddDays(1), 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        world.Clock.Now = At(Day.AddDays(3), 0, 10);
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(3, "the day it wrote, adopted, then the day of the entry and the day after");

        // One chain from the genesis, which jornada-verify recomputes from the blobs: no second document at the genesis.
        var days = Enumerable.Range(0, 3).Select(Day.AddDays).ToList();
        (await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, Day))).ShouldBe(first, "the document of the dead run, never rewritten");
        var anchors = new List<StoredAnchor>();
        foreach (var day in days)
        {
            var leaves = new Dictionary<Guid, ReadOnlyMemory<byte>>();
            if (day == Day.AddDays(1))
            {
                leaves[EmployerOne] = Gunzip(await ContentAsync(world.Container, TestDatabase.LeavesBlobPath(tenant, day, EmployerOne)));
            }

            anchors.Add(new StoredAnchor(await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, day)), leaves));
        }

        var verification = AnchorVerifier.Verify(tenant, anchors, days[^1]);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(3);
        var rows = await IndexAsync(world, TestDatabase.TenantA);
        rows.Anchors.Select(static row => row.AnchorDate).ShouldBe(days);
        rows.Anchors[0].GeneratedAtUtc.ShouldBe(new DateTime(2027, 1, 15, 0, 10, 0, DateTimeKind.Utc), "the instant of the run that wrote it");
        rows.Anchors.Select(static row => row.LeafTotal).ShouldBe([0, 1, 0]);
    }

    [Fact]
    public async Task A_run_that_finds_the_document_of_another_run_that_read_a_later_audit_head_adopts_it_without_an_alert()
    {
        var world = await WorldAsync();
        world.Clock.Now = At(Day, 9, 0);
        await AppendAsync(world, TestDatabase.TenantA, WorkerOne, EmployerOne, "ClockIn");
        await AddAuditHeadAsync(world.Database.ConnectionString, TestDatabase.TenantA, 10, Enumerable.Repeat((byte)10, 32).ToArray());

        // The first run reads the head (10) and stops before it writes its document.
        world.Clock.Now = At(Day.AddDays(1), 0, 10);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = Task.Run(() => AnchorWrappedAsync(world, TestDatabase.TenantA, store: inner => new GatedAnchorStore(inner, reached, release.Task)));
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Token);

        // Meanwhile an audited action moves the head to 11, and a second run reads it, writes the document with it and indexes the day.
        await AddAuditHeadAsync(world.Database.ConnectionString, TestDatabase.TenantA, 11, Enumerable.Repeat((byte)11, 32).ToArray());
        (await AnchorAsync(world, TestDatabase.TenantA)).ShouldBe(1);
        var tenant = TestDatabase.TenantA.Value;
        AnchorDocumentV1.Parse(await ContentAsync(world.Container, TestDatabase.AnchorBlobPath(tenant, Day))).Audit.Seq.ShouldBe(11);

        // The first run goes on: it finds that document, reads the head again and adopts it; then it loses on the key and accepts the row of the other.
        release.SetResult();
        (await late).ShouldBe(1);
        (await IndexAsync(world, TestDatabase.TenantA)).Anchors.ShouldHaveSingleItem().AuditSeq.ShouldBe(11);
        (await EventsAsync(world, TestDatabase.TenantA)).ShouldHaveSingleItem();
        world.Logs.Snapshot().ShouldNotContain(static log => log.Level == LogLevel.Critical, "the document is legitimate: no alert P1");
    }

    [Fact]
    public async Task The_tenants_with_a_ledger_are_every_one_but_the_purged()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true, configure: static services => services.AddLogging().AddPlatformModule());
        Guid[] tenants = [.. Enumerable.Range(1, 7).Select(static n => Guid.Parse($"0199c000-0000-7000-8000-00000000080{n}"))];
        string[] statuses = ["Trial", "Active", "Grace", "Suspended", "Cancelled", "Offboarding", "Purged"];
        foreach (var (tenant, status) in tenants.Zip(statuses))
        {
            await TestDatabase.AddTenantAsync(database.ConnectionString, tenant, status);
            await SetStatusAsync(database.ConnectionString, tenant, status);
        }

        await using var scope = database.Services.CreateAsyncScope();
        var directory = scope.ServiceProvider.GetRequiredService<ITenantDirectory>();
        (await directory.ListWithLedgerAsync(Token)).ShouldBe([.. tenants[..6].Select(TenantId.From)], "a suspended or closing tenant keeps its ledger");
        (await directory.ListOperatingAsync(Token)).ShouldBe([.. tenants[..3].Select(TenantId.From)], "the other jobs keep the tenants in operation");
    }

    [Fact]
    public void A_blob_already_there_is_adopted_only_when_the_ledger_explains_it()
    {
        var tenant = TestDatabase.TenantA.Value;
        var previous = AnchorV1.Genesis(tenant);
        var employers = new[]
        {
            AnchorV1.Employer(EmployerTwo, [new AnchorLeafV1(WorkerThree.Value, 4, Hash(4))]),
            AnchorV1.Employer(EmployerOne, [new AnchorLeafV1(WorkerOne.Value, 2, Hash(2)), new AnchorLeafV1(WorkerTwo.Value, 1, Hash(1))]),
        };
        var head = new AnchorAuditHeadV1(5, Hash(5));
        var document = AnchorDocumentV1.Create(tenant, Day, previous, employers, head, new DateTimeOffset(2027, 1, 15, 0, 10, 0, TimeSpan.Zero), "Jornada.Worker/1.0.0");
        var bytes = document.Canonicalize();

        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, previous, employers, head).ShouldNotBeNull().Canonicalize().ShouldBe(bytes);
        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, previous, employers, new AnchorAuditHeadV1(8, Hash(8)))
            .ShouldNotBeNull("the audit log moved after the run that wrote it");

        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, previous, employers, new AnchorAuditHeadV1(4, Hash(4))).ShouldBeNull("a head the log has not reached");
        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, previous, employers, new AnchorAuditHeadV1(5, Hash(6))).ShouldBeNull("the same seq with another hash");
        AnchorDailyRootsJob.Adoptable(bytes, TestDatabase.TenantB.Value, Day, AnchorV1.Genesis(TestDatabase.TenantB.Value), employers, head)
            .ShouldBeNull("another tenant");
        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day.AddDays(1), previous, employers, head).ShouldBeNull("another day");
        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, Hash(9), employers, head).ShouldBeNull("chained to another day before");
        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, previous, employers[..1], head).ShouldBeNull("an employer the ledger does not have");
        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, previous, [employers[0], employers[1] with { LeafCount = 3 }], head).ShouldBeNull("another leaf count");
        AnchorDailyRootsJob.Adoptable(bytes, tenant, Day, previous, [employers[0], employers[1] with { Root = Hash(3) }], head).ShouldBeNull("another root");
        AnchorDailyRootsJob.Adoptable(
            (document with { TenantRoot = Hash(7) }).Canonicalize(), tenant, Day, previous, employers, head).ShouldBeNull("a tenantRoot that does not hold");
        AnchorDailyRootsJob.Adoptable(bytes.Append((byte)'\n').ToArray(), tenant, Day, previous, employers, head).ShouldBeNull("not canonical");
        AnchorDailyRootsJob.Adoptable("""{"v":2}"""u8.ToArray(), tenant, Day, previous, employers, head).ShouldBeNull("not a document of version 1");
    }

    [Fact]
    public async Task The_fan_out_enqueues_the_job_of_each_tenant_with_a_ledger_in_the_queue_critical()
    {
        var client = new RecordingClient();
        await new AnchorDailyRootsFanOut(new Tenants([TestDatabase.TenantA, TestDatabase.TenantB]), client).RunAsync(Token);

        client.Created.Select(static created => (created.Job.Type, created.Job.Method.Name, created.Job.Queue, created.State.Name)).Distinct().ShouldBe([
            (typeof(AnchorDailyRootsJob), nameof(AnchorDailyRootsJob.RunAsync), JornadaQueues.Critical, EnqueuedState.StateName),
        ]);
        client.Created.Select(static created => created.Job.Args[0]).ShouldBe([TestDatabase.TenantA, TestDatabase.TenantB]);
        (AnchorDailyRootsSchedule.Cron, AnchorDailyRootsSchedule.TimeZone).ShouldBe(("10 0 * * *", "Etc/UTC"), "05 §9.2: 00:10 UTC");
        RetryAttempts(typeof(AnchorDailyRootsJob).GetMethod(nameof(AnchorDailyRootsJob.RunAsync))!).ShouldBe(3);
        RetryAttempts(typeof(AnchorDailyRootsFanOut).GetMethod(nameof(AnchorDailyRootsFanOut.RunAsync))!).ShouldBe(5);
    }

    [Fact]
    public void The_worker_registers_the_anchor_and_its_verification_only_with_the_worm_store()
    {
        new ServiceCollection().AddIntegrityWorker().ShouldBeEmpty("Development and the tests have no WORM account");

        var services = new ServiceCollection()
            .AddScoped<IAnchorBlobStore>(static _ => throw new NotSupportedException())
            .AddIntegrityWorker();
        services.Select(static descriptor => descriptor.ServiceType).ShouldBe(
        [
            typeof(IAnchorBlobStore),
            typeof(AnchorDailyRootsJob),
            typeof(AnchorDailyRootsFanOut),
            typeof(IHostedService),
            typeof(VerifyIntegrityJob),
            typeof(VerifyIntegrityFanOut),
            typeof(IHostedService),
        ]);
        services.Where(static descriptor => descriptor.ServiceType == typeof(IHostedService)).Select(static descriptor => descriptor.ImplementationType)
            .ShouldBe([typeof(AnchorDailyRootsSchedule), typeof(VerifyIntegritySchedule)]);
    }

    // The Attempts of the AutomaticRetry of a method, read from its metadata: constructing the attribute asks the global log provider of Hangfire for a
    // logger, and another test of the run may have disposed the factory behind it.
    private static int RetryAttempts(MethodInfo method) =>
        (int)method.GetCustomAttributesData().Single(static data => data.AttributeType == typeof(AutomaticRetryAttribute))
            .NamedArguments.Single(static argument => argument.MemberName == nameof(AutomaticRetryAttribute.Attempts)).TypedValue.Value!;

    private static Instant At(DateOnly day, int hour, int minute) => Instant.FromUtc(day.Year, day.Month, day.Day, hour, minute);

    private static byte[] Hash(int seed) => SHA256.HashData([(byte)seed]);

    private static string Name(string path) => AnchorBlobPaths.BlobName(path);

    private Task<AnchorWorld> WorldAsync() => AnchorWorld.CreateAsync(sql, azurite, At(Day, 0, 0));

    private static async Task SetStatusAsync(string connectionString, Guid tenant, string status)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE plat.Tenant SET Status = @status WHERE Id = @id;";
        command.Parameters.AddWithValue("@status", status);
        command.Parameters.AddWithValue("@id", tenant);
        (await command.ExecuteNonQueryAsync(Token)).ShouldBe(1);
    }
}
