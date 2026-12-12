using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using Hangfire;
using Hangfire.Common;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Jobs;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Integrity;
using Jornada.Modules.Integrity.Anchors;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Telemetry;
using Jornada.Verifier;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>PlatformAnchorJob</c> (05 §5.6, "raíz de plataforma"; ADR-IMP-013; BLK-F1-031 part 31g-2): the <c>platform.json</c> of each UTC day, written once
/// with its leaves file from the <c>anchor.json</c> of each tenant in WORM, chained to the day before. This part runs the job over the WORM container in
/// memory (<see cref="MemoryPlatformStore"/>) and a clock the test moves: the first day, the days behind, a run that died or ran at the same time, and a
/// blob the anchors do not explain; the schedule and what the worker registers. The part <c>.Worm</c> runs it on a real Blob service (Azurite), with the
/// proof of a tenant and the endpoint of the API. One class, so the counter of the job sees only the runs of its own tests.
/// </summary>
public sealed partial class PlatformAnchorJobTests(TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static readonly TenantId TenantA = TestDatabase.TenantA;

    private static readonly TenantId TenantB = TestDatabase.TenantB;

    private static readonly TenantId TenantC = TenantId.From(Guid.Parse("0199e000-0000-7000-8000-00000000000c"));

    private static readonly Guid Employer = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static readonly Guid Worker = Guid.Parse("0199d000-0000-7000-8000-000000000001");

    private static readonly DateOnly Day = new(2027, 1, 14);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_first_run_writes_yesterday_from_the_genesis_with_the_anchor_of_each_tenant_that_has_one()
    {
        var store = new MemoryPlatformStore();
        var anchorA = store.AddAnchor(TenantA, Day, 1);
        var anchorB = store.AddAnchor(TenantB, Day, 2);
        store.AddAnchor(TenantA, Day.AddDays(-1), 3);
        var tenants = new ListedTenants([TenantA, TenantB, TenantC]);
        var logger = new FakeLogger<PlatformAnchorJob>();
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "anchors.platform.days");

        (await Job(store, tenants, At(Day.AddDays(1), 0, 40) + Duration.FromMilliseconds(250), logger).RunAsync(Token)).ShouldBe(1);

        store.PlatformNames().ShouldBe([AnchorBlobPaths.PlatformLeaves(Day), AnchorBlobPaths.PlatformDocument(Day)], "the chain starts yesterday: 13 is not in it");
        var bytes = store.Document(Day);
        Jcs.IsCanonical(bytes).ShouldBeTrue();
        var document = PlatformDocumentV1.Parse(bytes);
        document.Date.ShouldBe(Day);
        document.PrevPlatformSha256.ToArray().ShouldBe(PlatformAnchorV1.Genesis(), "the first day of the platform follows its genesis (ADR-IMP-013, point 8)");
        document.GeneratedAt.ShouldBe("2027-01-15T00:40:00.250Z");
        document.Generator.ShouldBe(AnchorDailyRootsJob.Generator, "the same generator as the anchors of the tenants");

        // One leaf for each tenant with its anchor.json of the day, the SHA-256 of its bytes as WORM holds them; C has none, so it is not in the day.
        Leaves(store.Leaves(Day)).ShouldBe(Expected(PlatformLeafV1.Of(TenantA.Value, anchorA), PlatformLeafV1.Of(TenantB.Value, anchorB)));
        document.Root.ToArray().ShouldBe(PlatformAnchorV1.Root([PlatformLeafV1.Of(TenantA.Value, anchorA), PlatformLeafV1.Of(TenantB.Value, anchorB)]));
        var verification = PlatformAnchorVerifier.Verify([new StoredPlatformAnchor(bytes, Gunzip(store.Leaves(Day)))], Day);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());

        tenants.Calls.ShouldBe(1);
        var written = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        (written.Id.Id, written.Level).ShouldBe((1521, LogLevel.Information));
        written.Message.ShouldBe("The platform root of 2027-01-14 holds 2 of the 3 tenants with a ledger (adopted from another run: False).");
        NamesNoTenant(logger);
        metrics.GetMeasurementSnapshot().Select(static measurement => (measurement.Value, measurement.Tags[JornadaTelemetry.Tags.Status]))
            .ShouldBe([(1L, (object?)"written")]);
    }

    [Fact]
    public async Task A_run_with_nothing_to_write_lists_no_tenant_and_the_next_day_chains_to_the_bytes_of_the_day_before()
    {
        var store = new MemoryPlatformStore();
        store.AddAnchor(TenantA, Day, 1);
        var tenants = new ListedTenants([TenantA, TenantB]);
        (await Job(store, tenants, At(Day.AddDays(1), 0, 40)).RunAsync(Token)).ShouldBe(1);
        var writes = store.Writes.Count;

        // Hangfire may run it again the same day (a retry, a manual trigger): yesterday is written, so nothing is read nor written.
        (await Job(store, tenants, At(Day.AddDays(1), 23, 59)).RunAsync(Token)).ShouldBe(0);
        store.Writes.Count.ShouldBe(writes);
        tenants.Calls.ShouldBe(1, "the tenants are listed only when there is a day to write");

        store.AddAnchor(TenantB, Day.AddDays(1), 2);
        (await Job(store, tenants, At(Day.AddDays(2), 0, 40)).RunAsync(Token)).ShouldBe(1);

        var second = PlatformDocumentV1.Parse(store.Document(Day.AddDays(1)));
        second.PrevPlatformSha256.ToArray().ShouldBe(SHA256.HashData(store.Document(Day)), "prevPlatformSha256 is the SHA-256 of the bytes of the day before");
        var verification = PlatformAnchorVerifier.Verify(Stored(store, Day, Day.AddDays(1)), Day.AddDays(1));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_days_behind_are_written_in_order_at_most_MaxDaysPerRun_and_the_next_run_goes_on()
    {
        var store = new MemoryPlatformStore();
        store.AddAnchor(TenantA, Day, 1);
        var tenants = new ListedTenants([TenantA, TenantB]);
        (await Job(store, tenants, At(Day.AddDays(1), 0, 40)).RunAsync(Token)).ShouldBe(1);

        // The worker was down for five days; the anchors of the tenants are there (their own job caught up), but not on every day.
        store.AddAnchor(TenantA, Day.AddDays(2), 2);
        store.AddAnchor(TenantB, Day.AddDays(4), 3);
        var logger = new FakeLogger<PlatformAnchorJob>();
        (await Job(store, tenants, At(Day.AddDays(6), 0, 40), logger, maxDaysPerRun: 3).RunAsync(Token)).ShouldBe(3);

        store.PlatformDays().ShouldBe([Day, Day.AddDays(1), Day.AddDays(2), Day.AddDays(3)]);
        var behind = logger.Collector.LatestRecord;
        (behind.Id.Id, behind.Level).ShouldBe((1523, LogLevel.Warning));
        behind.Message.ShouldBe("The platform root is behind: 3 days written in this run, the next one from 2027-01-18 goes in the next run.");

        (await Job(store, tenants, At(Day.AddDays(6), 1, 40), maxDaysPerRun: 3).RunAsync(Token)).ShouldBe(2);
        store.PlatformDays().ShouldBe([.. Enumerable.Range(0, 6).Select(static offset => Day.AddDays(offset))]);
        var verification = PlatformAnchorVerifier.Verify(Stored(store, Day, Day.AddDays(5)), Day.AddDays(5));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(6);

        // A day without any anchor is in the chain too, with no leaves: the chain of the platform has no gaps (ADR-IMP-013).
        Leaves(store.Leaves(Day.AddDays(1))).ShouldBeEmpty();
        store.Leaves(Day.AddDays(1)).Length.ShouldBe(20, "the gzip of an empty leaves file (ADR-IMP-013, point 9), never an empty blob");
        PlatformDocumentV1.Parse(store.Document(Day.AddDays(1))).Root.ToArray().ShouldBe(PlatformAnchorV1.Root([]));
        Leaves(store.Leaves(Day.AddDays(4))).ShouldHaveSingleItem().Tenant.ShouldBe(Convert.ToHexStringLower(PlatformAnchorV1.TenantHash(TenantB.Value)));
    }

    [Fact]
    public async Task A_first_run_that_died_after_its_leaves_file_starts_the_chain_there_and_its_leaves_are_adopted()
    {
        var store = new MemoryPlatformStore();
        var anchorA = store.AddAnchor(TenantA, Day, 1);

        // The first run (00:40 of the 15th) found only the anchor of A, wrote its leaves file and died; the anchor of B arrived later that day.
        var dead = Gzip(PlatformAnchorV1.LeavesFile([PlatformLeafV1.Of(TenantA.Value, anchorA)]));
        store.Put(AnchorBlobPaths.PlatformLeaves(Day), dead);
        store.AddAnchor(TenantB, Day, 2);
        store.AddAnchor(TenantA, Day.AddDays(1), 3);
        var logger = new FakeLogger<PlatformAnchorJob>();
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "anchors.platform.days");

        (await Job(store, new ListedTenants([TenantA, TenantB]), At(Day.AddDays(2), 0, 40), logger).RunAsync(Token)).ShouldBe(2);

        store.PlatformDays().ShouldBe([Day, Day.AddDays(1)], "the chain starts at the first day with a blob of the platform, not at yesterday");
        store.Leaves(Day).ShouldBe(dead, "a WORM blob is never written again");
        var first = PlatformDocumentV1.Parse(store.Document(Day));
        first.PrevPlatformSha256.ToArray().ShouldBe(PlatformAnchorV1.Genesis());
        first.Root.ToArray().ShouldBe(PlatformAnchorV1.Root([PlatformLeafV1.Of(TenantA.Value, anchorA)]), "B stays out of the day the dead run began (SUPUESTO 20)");
        var verification = PlatformAnchorVerifier.Verify(Stored(store, Day, Day.AddDays(1)), Day.AddDays(1));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());

        logger.Collector.GetSnapshot().Select(static record => record.Message).ShouldBe(
        [
            "The platform root of 2027-01-14 holds 1 of the 2 tenants with a ledger (adopted from another run: True).",
            "The platform root of 2027-01-15 holds 1 of the 2 tenants with a ledger (adopted from another run: False).",
        ]);
        metrics.GetMeasurementSnapshot().Select(static measurement => measurement.Tags[JornadaTelemetry.Tags.Status]).ShouldBe(["adopted", "written"]);
    }

    [Fact]
    public async Task A_document_another_run_wrote_meanwhile_is_adopted_and_the_next_day_chains_to_its_bytes()
    {
        var store = new MemoryPlatformStore();
        var anchorA = store.AddAnchor(TenantA, Day, 1);
        store.AddAnchor(TenantA, Day.AddDays(1), 2);

        // Another run of the same day (a second worker) writes the document of the 14th between the leaves file and the document of this one.
        var other = PlatformDocumentV1.Create(
            Day, PlatformAnchorV1.Genesis(), [PlatformLeafV1.Of(TenantA.Value, anchorA)], new DateTimeOffset(2027, 1, 15, 0, 40, 0, 7, TimeSpan.Zero), "Jornada.Worker/0.9.0")
            .Canonicalize();
        store.BeforeWrite = path =>
        {
            if (path == AnchorBlobPaths.PlatformDocument(Day))
            {
                store.Put(path, other);
            }
        };

        (await Job(store, new ListedTenants([TenantA]), At(Day.AddDays(1), 0, 40)).RunAsync(Token)).ShouldBe(1);
        (await Job(store, new ListedTenants([TenantA]), At(Day.AddDays(2), 0, 40)).RunAsync(Token)).ShouldBe(1);

        store.Document(Day).ShouldBe(other, "the document of the other run stays, with its generatedAt and its generator");
        PlatformDocumentV1.Parse(store.Document(Day.AddDays(1))).PrevPlatformSha256.ToArray().ShouldBe(SHA256.HashData(other));
        var verification = PlatformAnchorVerifier.Verify(Stored(store, Day, Day.AddDays(1)), Day.AddDays(1));
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
    }

    [Fact]
    public async Task A_blob_of_the_day_that_the_anchors_do_not_explain_is_never_overwritten_and_the_chain_of_the_platform_stops_there()
    {
        var anchor = AnchorOf(TenantA, Day, 1);
        var leaf = PlatformLeafV1.Of(TenantA.Value, anchor);
        var cases = new (string Because, string Path, byte[] Content, string Blob)[]
        {
            ("a leaf of the tenant with another anchor", AnchorBlobPaths.PlatformLeaves(Day), Gzip(PlatformAnchorV1.LeavesFile([PlatformLeafV1.Of(TenantA.Value, AnchorOf(TenantA, Day, 9))])), "Leaves"),
            ("a leaf of a tenant without a ledger", AnchorBlobPaths.PlatformLeaves(Day), Gzip(PlatformAnchorV1.LeavesFile([leaf, PlatformLeafV1.Of(TenantC.Value, anchor)])), "Leaves"),
            ("a leaves file that is not gzip", AnchorBlobPaths.PlatformLeaves(Day), PlatformAnchorV1.LeavesFile([leaf]), "Leaves"),
            ("a document with another root", AnchorBlobPaths.PlatformDocument(Day), DocumentOf(Day, PlatformAnchorV1.Genesis(), []), "Document"),
            ("a document chained to another day before", AnchorBlobPaths.PlatformDocument(Day), DocumentOf(Day, SHA256.HashData([1]), [leaf]), "Document"),
        };

        foreach (var (because, path, content, blob) in cases)
        {
            var store = new MemoryPlatformStore();
            store.Put(AnchorBlobPaths.Anchor(TenantA, Day), anchor);
            store.BeforeWrite = written =>
            {
                if (written == path && store.Read(path) is null)
                {
                    store.Put(path, content);
                }
            };
            var logger = new FakeLogger<PlatformAnchorJob>();

            await Should.ThrowAsync<InvalidOperationException>(() => Job(store, new ListedTenants([TenantA]), At(Day.AddDays(1), 0, 40), logger).RunAsync(Token), because);

            store.Read(path).ShouldBe(content, because);
            if (blob == "Leaves")
            {
                store.Read(AnchorBlobPaths.PlatformDocument(Day)).ShouldBeNull(because + ": no document over leaves the anchors do not explain");
            }

            var alert = logger.Collector.LatestRecord;
            (alert.Id.Id, alert.Level).ShouldBe((1522, LogLevel.Critical), because);
            alert.Message.ShouldBe(
                $"The WORM {blob} of the platform root of 2027-01-14 is not one the anchors explain; it is not overwritten and the chain stops there (alert P1, RNF-026).",
                because);
        }
    }

    [Fact]
    public async Task A_last_document_that_is_not_the_one_of_its_day_stops_the_chain_before_any_write()
    {
        var document = DocumentOf(Day, PlatformAnchorV1.Genesis(), []);
        foreach (var (because, content) in new (string, byte[])[]
        {
            ("not canonical", [.. document, (byte)'\n']),
            ("not a document of version 1", """{"v":2}"""u8.ToArray()),
            ("the document of another day", DocumentOf(Day.AddDays(-1), PlatformAnchorV1.Genesis(), [])),
        })
        {
            var store = new MemoryPlatformStore();
            store.Put(AnchorBlobPaths.PlatformDocument(Day), content);
            store.AddAnchor(TenantA, Day.AddDays(1), 1);
            var tenants = new ListedTenants([TenantA]);
            var logger = new FakeLogger<PlatformAnchorJob>();

            await Should.ThrowAsync<InvalidOperationException>(() => Job(store, tenants, At(Day.AddDays(2), 0, 40), logger).RunAsync(Token), because);

            store.Writes.ShouldBeEmpty(because);
            tenants.Calls.ShouldBe(0, because);
            (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((1522, LogLevel.Critical), because);
        }
    }

    [Fact]
    public async Task An_anchor_json_that_is_not_the_anchor_of_its_tenant_and_day_is_witnessed_as_it_is_with_an_alert()
    {
        var store = new MemoryPlatformStore();
        var ofB = AnchorOf(TenantB, Day, 2);
        byte[] notCanonical = [.. AnchorOf(TenantB, Day, 3), (byte)'\n'];
        store.Put(AnchorBlobPaths.Anchor(TenantA, Day), ofB);
        store.Put(AnchorBlobPaths.Anchor(TenantB, Day), notCanonical);
        var anchorC = store.AddAnchor(TenantC, Day, 4);
        var logger = new FakeLogger<PlatformAnchorJob>();

        (await Job(store, new ListedTenants([TenantA, TenantB, TenantC]), At(Day.AddDays(1), 0, 40), logger).RunAsync(Token)).ShouldBe(1);

        // The root of the platform witnesses what WORM holds; VerifyIntegrityJob reports the anchor of each tenant that does not hold.
        Leaves(store.Leaves(Day)).ShouldBe(
            Expected(PlatformLeafV1.Of(TenantA.Value, ofB), PlatformLeafV1.Of(TenantB.Value, notCanonical), PlatformLeafV1.Of(TenantC.Value, anchorC)));
        logger.Collector.GetSnapshot().Where(static record => record.Level == LogLevel.Critical).Select(static record => (record.Id.Id, record.Message)).ShouldBe(
        [
            (1524, "A WORM anchor.json of 2027-01-14 is not the canonical anchor of its tenant and day; the platform root witnesses its bytes as they are (alert P1, RNF-026)."),
            (1524, "A WORM anchor.json of 2027-01-14 is not the canonical anchor of its tenant and day; the platform root witnesses its bytes as they are (alert P1, RNF-026)."),
        ]);
        NamesNoTenant(logger);
    }

    [Fact]
    public void A_blob_already_there_is_adopted_only_when_the_anchors_explain_it()
    {
        var leafA = PlatformLeafV1.Of(TenantA.Value, AnchorOf(TenantA, Day, 1));
        var leafB = PlatformLeafV1.Of(TenantB.Value, AnchorOf(TenantB, Day, 2));
        var previous = SHA256.HashData([7]);
        var bytes = DocumentOf(Day, previous, [leafA, leafB]);

        PlatformAnchorJob.Adoptable(bytes, Day, previous, [leafB, leafA]).ShouldBeTrue("the same leaves in any order");
        PlatformAnchorJob.Adoptable(
            PlatformDocumentV1.Create(Day, previous, [leafA, leafB], new DateTimeOffset(2027, 1, 16, 3, 0, 0, TimeSpan.Zero), "Jornada.Worker/0.9.0").Canonicalize(),
            Day, previous, [leafA, leafB]).ShouldBeTrue("another generatedAt and generator: the run that wrote it");
        PlatformAnchorJob.Adoptable(bytes, Day.AddDays(1), previous, [leafA, leafB]).ShouldBeFalse("another day");
        PlatformAnchorJob.Adoptable(bytes, Day, SHA256.HashData([8]), [leafA, leafB]).ShouldBeFalse("chained to another day before");
        PlatformAnchorJob.Adoptable(bytes, Day, previous, [leafA]).ShouldBeFalse("another root");
        PlatformAnchorJob.Adoptable(bytes.Append((byte)'\n').ToArray(), Day, previous, [leafA, leafB]).ShouldBeFalse("not canonical");
        PlatformAnchorJob.Adoptable("""{"v":2}"""u8.ToArray(), Day, previous, [leafA, leafB]).ShouldBeFalse("not a document of version 1");

        PlatformAnchorJob.AdoptableLeaves(Gzip(PlatformAnchorV1.LeavesFile([leafA])), [leafA, leafB]).ShouldNotBeNull().ShouldHaveSingleItem();
        PlatformAnchorJob.AdoptableLeaves(LeavesGzip.Compress(PlatformAnchorV1.LeavesFile([])), [leafA, leafB]).ShouldNotBeNull().ShouldBeEmpty();
        PlatformAnchorJob.AdoptableLeaves(Gzip(PlatformAnchorV1.LeavesFile([leafA, leafB])), [leafA]).ShouldBeNull("a tenant this run did not find");
        PlatformAnchorJob.AdoptableLeaves(Gzip(PlatformAnchorV1.LeavesFile([leafA with { AnchorSha256 = SHA256.HashData([9]) }])), [leafA]).ShouldBeNull("another anchor");
        PlatformAnchorJob.AdoptableLeaves(PlatformAnchorV1.LeavesFile([leafA]), [leafA]).ShouldBeNull("not gzip");
        PlatformAnchorJob.AdoptableLeaves(Gzip("""{"v":1}"""u8.ToArray()), [leafA]).ShouldBeNull("not a leaves file");
    }

    [Fact]
    public async Task The_schedule_is_daily_at_00_40_UTC_in_the_queue_critical_and_a_storage_that_fails_does_not_stop_the_worker()
    {
        var jobs = new RecordingJobs();
        await new PlatformAnchorSchedule(jobs, new FakeLogger<PlatformAnchorSchedule>()).StartAsync(Token);

        var (id, job, cron, options) = jobs.Added.ShouldHaveSingleItem();
        id.ShouldBe("platform-anchor");
        job.Type.ShouldBe(typeof(PlatformAnchorJob));
        job.Method.Name.ShouldBe(nameof(PlatformAnchorJob.RunAsync));
        job.Queue.ShouldBe(JornadaQueues.Critical);
        cron.ShouldBe("40 0 * * *");
        options.TimeZone.Id.ShouldBe("Etc/UTC");
        typeof(PlatformAnchorJob).GetCustomAttribute<PlatformJobAttribute>().ShouldNotBeNull("it runs without a tenant: no SQL of any tenant is read");
        RetryAttempts(typeof(PlatformAnchorJob).GetMethod(nameof(PlatformAnchorJob.RunAsync))!).ShouldBe(3);

        // After the anchors of the tenants (00:10) and before their verification (01:00), all of the same UTC day.
        new[] { AnchorDailyRootsSchedule.Cron, PlatformAnchorSchedule.Cron, VerifyIntegritySchedule.Cron }.ShouldBe(["10 0 * * *", "40 0 * * *", "0 1 * * *"]);
        new[] { AnchorDailyRootsSchedule.TimeZone, PlatformAnchorSchedule.TimeZone, VerifyIntegritySchedule.TimeZone }.Distinct().ShouldBe(["Etc/UTC"]);

        var logger = new FakeLogger<PlatformAnchorSchedule>();
        await new PlatformAnchorSchedule(new RecordingJobs { Failure = new TimeoutException() }, logger).StartAsync(Token);
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((1525, LogLevel.Error));
        logger.Collector.LatestRecord.Message.ShouldBe("The recurring PlatformAnchorJob could not be registered (TimeoutException); the next start of the worker registers it again.");
    }

    [Fact]
    public void The_worker_registers_the_job_of_the_platform_only_with_the_store_of_the_platform_and_the_api_only_reads_it()
    {
        var onlyTenants = new ServiceCollection().AddScoped<IAnchorBlobStore>(static _ => throw new NotSupportedException()).AddIntegrityWorker();
        onlyTenants.ShouldNotContain(static descriptor => descriptor.ServiceType == typeof(PlatformAnchorJob));

        var services = new ServiceCollection()
            .AddScoped<IAnchorBlobStore>(static _ => throw new NotSupportedException())
            .AddSingleton<IPlatformAnchorStore>(static _ => throw new NotSupportedException())
            .AddIntegrityWorker();
        services.Select(static descriptor => descriptor.ServiceType).ShouldBe(
        [
            typeof(IAnchorBlobStore),
            typeof(IPlatformAnchorStore),
            typeof(AnchorDailyRootsJob),
            typeof(AnchorDailyRootsFanOut),
            typeof(IHostedService),
            typeof(VerifyIntegrityJob),
            typeof(VerifyIntegrityFanOut),
            typeof(IHostedService),
            typeof(PlatformAnchorJob),
            typeof(IHostedService),
        ]);
        services.Where(static descriptor => descriptor.ServiceType == typeof(IHostedService)).Select(static descriptor => descriptor.ImplementationType)
            .ShouldBe([typeof(AnchorDailyRootsSchedule), typeof(VerifyIntegritySchedule), typeof(PlatformAnchorSchedule)]);

        // Without the WORM container (Development, the tests) there is neither; the API reads the published side, and only the worker writes.
        new ServiceCollection().AddJornadaAnchorStore(new ConfigurationBuilder().Build()).AddJornadaPlatformAnchorStore().ShouldBeEmpty();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new(AnchorsServiceCollectionExtensions.ContainerUriKey, "https://stjornadaanchordev.blob.core.windows.net/anchors")])
            .Build();
        using var api = new ServiceCollection().AddJornadaAnchorStore(configuration).BuildServiceProvider();
        api.GetRequiredService<IPlatformAnchorReader>().ShouldBeOfType<BlobPlatformAnchorStore>();
        api.GetService<IPlatformAnchorStore>().ShouldBeNull("the API never writes the container");
        using var worker = new ServiceCollection().AddJornadaAnchorStore(configuration).AddJornadaPlatformAnchorStore().BuildServiceProvider();
        worker.GetRequiredService<IPlatformAnchorStore>().ShouldBeOfType<BlobPlatformAnchorStore>();
    }

    private static PlatformAnchorJob Job(
        IPlatformAnchorStore store, ILedgerTenants tenants, Instant now, ILogger<PlatformAnchorJob>? logger = null, int maxDaysPerRun = 62) =>
        new(tenants, store, new FieldEncryptionTests.MutableClock(now), logger ?? new FakeLogger<PlatformAnchorJob>()) { MaxDaysPerRun = maxDaysPerRun };

    private static Instant At(DateOnly day, int hour, int minute) => Instant.FromUtc(day.Year, day.Month, day.Day, hour, minute);

    /// <summary>The canonical <c>anchor.json</c> of a tenant for a day, with one leaf whose seq is <paramref name="seed"/>.</summary>
    private static byte[] AnchorOf(TenantId tenant, DateOnly day, int seed) =>
        AnchorDocumentV1.Create(
                tenant.Value,
                day,
                AnchorV1.Genesis(tenant.Value),
                [AnchorV1.Employer(Employer, [new AnchorLeafV1(Worker, seed, SHA256.HashData([(byte)seed]))])],
                new AnchorAuditHeadV1(0, AuditV1.Genesis(tenant.Value)),
                new DateTimeOffset(day.AddDays(1).ToDateTime(new TimeOnly(0, 10)), TimeSpan.Zero),
                "Jornada.Worker/1.0.0")
            .Canonicalize();

    private static byte[] DocumentOf(DateOnly day, byte[] previous, IReadOnlyList<PlatformLeafV1> leaves) =>
        PlatformDocumentV1.Create(day, previous, leaves, new DateTimeOffset(day.AddDays(1).ToDateTime(new TimeOnly(0, 40)), TimeSpan.Zero), "Jornada.Worker/1.0.0")
            .Canonicalize();

    private static List<(string Tenant, string Anchor)> Leaves(byte[] gzip) =>
        [.. PlatformAnchorV1.ParseLeavesFile(Gunzip(gzip)).Select(static leaf => (Convert.ToHexStringLower(leaf.Tenant.Span), Convert.ToHexStringLower(leaf.AnchorSha256.Span)))];

    private static List<(string Tenant, string Anchor)> Expected(params PlatformLeafV1[] leaves) =>
        [.. PlatformAnchorV1.OrderLeaves(leaves).Select(static leaf => (Convert.ToHexStringLower(leaf.Tenant.Span), Convert.ToHexStringLower(leaf.AnchorSha256.Span)))];

    private static List<StoredPlatformAnchor> Stored(MemoryPlatformStore store, DateOnly from, DateOnly through)
    {
        List<StoredPlatformAnchor> stored = [];
        for (var day = from; day <= through; day = day.AddDays(1))
        {
            stored.Add(new StoredPlatformAnchor(store.Document(day), Gunzip(store.Leaves(day))));
        }

        return stored;
    }

    // Nothing logged names a tenant: neither its id nor the hash of its id.
    private static void NamesNoTenant(FakeLogger<PlatformAnchorJob> logger)
    {
        foreach (var tenant in new[] { TenantA, TenantB, TenantC })
        {
            var id = tenant.Value.ToString("D", CultureInfo.InvariantCulture);
            var hash = Convert.ToHexStringLower(PlatformAnchorV1.TenantHash(tenant.Value));
            logger.Collector.GetSnapshot().ShouldAllBe(record => !record.Message.Contains(id, StringComparison.OrdinalIgnoreCase) && !record.Message.Contains(hash, StringComparison.Ordinal));
        }
    }

    // The Attempts of the AutomaticRetry of a method, read from its metadata (as AnchorDailyRootsJobTests does).
    private static int RetryAttempts(MethodInfo method) =>
        (int)method.GetCustomAttributesData().Single(static data => data.AttributeType == typeof(AutomaticRetryAttribute))
            .NamedArguments.Single(static argument => argument.MemberName == nameof(AutomaticRetryAttribute.Attempts)).TypedValue.Value!;

    /// <summary>The tenants with a ledger, as the test says, with how many times the job listed them.</summary>
    private sealed class ListedTenants(IReadOnlyList<TenantId> tenants) : ILedgerTenants
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(tenants);
        }
    }

    /// <summary>
    /// The WORM container in memory, by the paths of <see cref="AnchorBlobPaths"/>: a blob is written once, and a second write returns the first, as
    /// <c>BlobPlatformAnchorStore</c> does with <c>If-None-Match: *</c>. <see cref="BeforeWrite"/> runs before each write: another run that writes first.
    /// </summary>
    private sealed class MemoryPlatformStore : IPlatformAnchorStore
    {
        private readonly SortedDictionary<string, AnchorBlob> _blobs = new(StringComparer.Ordinal);

        public List<string> Writes { get; } = [];

        public Action<string>? BeforeWrite { get; set; }

        public byte[] AddAnchor(TenantId tenant, DateOnly day, int seed)
        {
            var anchor = AnchorOf(tenant, day, seed);
            Put(AnchorBlobPaths.Anchor(tenant, day), anchor);
            return anchor;
        }

        public void Put(string path, byte[] content) => _blobs[path] = new AnchorBlob(content.ToArray(), $"\"0x{_blobs.Count:X}\"", null);

        public byte[]? Read(string path) => _blobs.TryGetValue(path, out var blob) ? blob.Content.ToArray() : null;

        public byte[] Document(DateOnly day) => Read(AnchorBlobPaths.PlatformDocument(day)).ShouldNotBeNull();

        public byte[] Leaves(DateOnly day) => Read(AnchorBlobPaths.PlatformLeaves(day)).ShouldNotBeNull();

        public List<string> PlatformNames() => [.. _blobs.Keys.Where(static path => path.StartsWith(AnchorBlobPaths.PlatformPrefix, StringComparison.Ordinal))];

        public List<DateOnly> PlatformDays() =>
            [.. _blobs.Keys.Select(static path => AnchorBlobPaths.TryPlatformDay(path, out var day, out var document) && document ? day : (DateOnly?)null).OfType<DateOnly>()];

        public Task<AnchorBlob?> ReadDocumentAsync(DateOnly day, CancellationToken cancellationToken) => Task.FromResult(Blob(AnchorBlobPaths.PlatformDocument(day)));

        public Task<AnchorBlob?> ReadLeavesAsync(DateOnly day, CancellationToken cancellationToken) => Task.FromResult(Blob(AnchorBlobPaths.PlatformLeaves(day)));

        public Task<AnchorBlob?> ReadTenantAnchorAsync(TenantId tenant, DateOnly day, CancellationToken cancellationToken) =>
            Task.FromResult(Blob(AnchorBlobPaths.Anchor(tenant, day)));

        public Task<AnchorBlobWrite> WriteDocumentOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
            Task.FromResult(WriteOnce(AnchorBlobPaths.PlatformDocument(day), content));

        public Task<AnchorBlobWrite> WriteLeavesOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
            Task.FromResult(WriteOnce(AnchorBlobPaths.PlatformLeaves(day), content));

        public Task<PlatformAnchorDays> DaysAsync(CancellationToken cancellationToken)
        {
            DateOnly? first = null;
            DateOnly? last = null;
            foreach (var path in _blobs.Keys)
            {
                if (AnchorBlobPaths.TryPlatformDay(path, out var day, out var document))
                {
                    first ??= day;
                    last = document ? day : last;
                }
            }

            return Task.FromResult(new PlatformAnchorDays(first, last));
        }

        private AnchorBlob? Blob(string path) => _blobs.GetValueOrDefault(path);

        private AnchorBlobWrite WriteOnce(string path, ReadOnlyMemory<byte> content)
        {
            if (content.IsEmpty)
            {
                throw new ArgumentException("A blob of an anchor has at least one byte.", nameof(content));
            }

            BeforeWrite?.Invoke(path);
            if (_blobs.TryGetValue(path, out var existing))
            {
                return new AnchorBlobWrite(existing, Created: false);
            }

            Writes.Add(path);
            Put(path, content.ToArray());
            return new AnchorBlobWrite(_blobs[path], Created: true);
        }
    }

    /// <summary>The recurring jobs of Hangfire, only recorded (as TzdbUpdateTests does).</summary>
    private sealed class RecordingJobs : IRecurringJobManager
    {
        public List<(string Id, Job Job, string Cron, RecurringJobOptions Options)> Added { get; } = [];

        public Exception? Failure { get; init; }

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Added.Add((recurringJobId, job, cronExpression, options));
        }

        public void Trigger(string recurringJobId) => throw new NotSupportedException();

        public void RemoveIfExists(string recurringJobId) => throw new NotSupportedException();
    }
}
