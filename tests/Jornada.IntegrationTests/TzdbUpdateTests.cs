using System.Linq.Expressions;
using System.Net;
using Hangfire;
using Hangfire.Common;
using Jornada.Infrastructure.TimeZones;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using NodaTime;
using NodaTime.TimeZones;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// TST-116 (RNF-010, 05 §12, ADR-015): <c>TzdbUpdateJob</c> stores a new <c>.nzd</c> of NodaTime only when the suite of the zones of Mexico passes with it, and
/// rejects it with an error log and the metric of the alert otherwise; an instance loads at start only a stored version that is newer than the embedded one
/// and passes the suite again. The <c>.nzd</c> is the real one embedded in NodaTime, served by a fake nodatime.org; a test that needs a version newer than the
/// embedded one says the embedded one is older.
/// </summary>
public sealed class TzdbUpdateTests
{
    private const string OldEmbedded = "2020a";

    private static readonly byte[] Nzd = ReadEmbeddedNzd();

    private static readonly string NzdVersion = TzdbDateTimeZoneSource.Default.TzdbVersion;

    private static readonly IClock Clock = new FixedClock(Instant.FromUtc(2026, 12, 4, 12, 0));

    [Fact]
    [Trait("TST", "TST-116")]
    public async Task A_newer_version_that_passes_the_suite_is_stored_and_one_already_stored_is_not_downloaded_again()
    {
        using var site = new FakeNodaTime().With("tzdb/latest.txt", $"https://nodatime.org/tzdb/tzdb{NzdVersion}.nzd\n").With($"tzdb/tzdb{NzdVersion}.nzd", Nzd);
        var store = new FakeStore();
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "tzdb.update.checks");

        (await Job(site, store).CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.Published);

        store.Saved.Keys.ShouldBe([NzdVersion]);
        store.Saved[NzdVersion].ShouldBe(Nzd);
        site.Requested.ShouldBe(["/tzdb/latest.txt", $"/tzdb/tzdb{NzdVersion}.nzd"]);

        (await Job(site, store).CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.UpToDate);
        site.Requested.Count.ShouldBe(3, "the second run only reads latest.txt");
        metrics.GetMeasurementSnapshot().Select(static m => m.Tags[JornadaTelemetry.Tags.Status]).ShouldBe(["published", "up_to_date"]);
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public async Task The_embedded_version_or_an_older_one_is_not_published()
    {
        using var site = new FakeNodaTime().With("tzdb/latest.txt", $"https://nodatime.org/tzdb/tzdb{NzdVersion}.nzd");
        var store = new FakeStore();

        (await Job(site, store, embeddedVersion: NzdVersion).CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.UpToDate);
        (await Job(site, store, embeddedVersion: "2099a").CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.UpToDate);

        store.Saved.ShouldBeEmpty();
        site.Requested.ShouldAllBe(static path => path == "/tzdb/latest.txt");
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public async Task A_version_that_fails_the_suite_is_rejected_with_its_reasons_an_error_log_and_the_metric_of_the_alert_and_nothing_is_stored()
    {
        using var site = new FakeNodaTime().With("tzdb/latest.txt", $"https://nodatime.org/tzdb/tzdb{NzdVersion}.nzd").With($"tzdb/tzdb{NzdVersion}.nzd", Nzd);
        var store = new FakeStore();
        var logger = new FakeLogger<TzdbUpdateJob>();
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "tzdb.update.checks");
        int? checkedYear = null;
        var job = Job(site, store, logger: logger, suite: (candidate, year) =>
        {
            candidate.TzdbVersion.ShouldBe(NzdVersion);
            checkedYear = year;
            return ["America/Tijuana 2027: expected UTC-08, UTC-07 from 2027-03-14T10:00:00Z and UTC-08 from 2027-11-07T09:00:00Z."];
        });

        (await job.CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.Rejected);

        checkedYear.ShouldBe(2026, "the suite starts in the current year");
        store.Saved.ShouldBeEmpty();
        var error = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        (error.Id.Id, error.Level).ShouldBe((4303, LogLevel.Error));
        error.Message.ShouldContain($"tzdb {NzdVersion} was rejected");
        error.Message.ShouldContain("America/Tijuana 2027");
        metrics.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags[JornadaTelemetry.Tags.Status].ShouldBe("rejected");
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public async Task A_real_tzdb_from_before_the_law_of_2022_fails_the_real_suite_so_it_is_neither_published_nor_loaded()
    {
        // tests/fixtures/tzdb: the tzdb 2022a of NodaTime, with daylight saving time in Mexico City and without Ciudad Juárez.
        var old = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "tzdb2022a.nzd"), TestContext.Current.CancellationToken);
        using var site = new FakeNodaTime().With("tzdb/latest.txt", "https://nodatime.org/tzdb/tzdb2022a.nzd").With("tzdb/tzdb2022a.nzd", old);
        var store = new FakeStore();
        var logger = new FakeLogger<TzdbUpdateJob>();

        (await Job(site, store, embeddedVersion: OldEmbedded, logger: logger).CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.Rejected);

        store.Saved.ShouldBeEmpty();
        var error = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        (error.Id.Id, error.Level).ShouldBe((4303, LogLevel.Error));
        error.Message.ShouldContain("America/Ciudad_Juarez: missing.");
        error.Message.ShouldContain("America/Mexico_City 2026: expected UTC-06 all year, without daylight saving time.");

        // The same file in the store, as if an older suite had let it pass: an instance does not load it.
        store.Saved["2022a"] = old;
        var start = new FakeLogger();
        (await TzdbStartup.ChooseAsync(store, OldEmbedded, Clock, TzdbFiles.Suite, start, TestContext.Current.CancellationToken)).ShouldBeNull();
        (start.Collector.LatestRecord.Id.Id, start.Collector.LatestRecord.Level).ShouldBe((4313, LogLevel.Error));
        start.Collector.LatestRecord.Message.ShouldContain("America/Mexico_City 2026");
    }

    [Theory]
    [Trait("TST", "TST-116")]
    [InlineData("not a .nzd at all", "not a readable .nzd")]
    [InlineData("other version", "the file is the tzdb")]
    [InlineData("too big", "weighs more than")]
    public async Task A_file_that_is_not_the_nzd_it_says_it_is_is_rejected_before_the_suite(string served, string reason)
    {
        var version = served == "other version" ? "2099z" : NzdVersion;
        byte[] content = served switch
        {
            "not a .nzd at all" => "<html>maintenance</html>"u8.ToArray(),
            "too big" => new byte[TzdbFiles.MaxSize + 1],
            _ => Nzd,
        };
        using var site = new FakeNodaTime().With("tzdb/latest.txt", $"https://nodatime.org/tzdb/tzdb{version}.nzd").With($"tzdb/tzdb{version}.nzd", content);
        var store = new FakeStore();
        var logger = new FakeLogger<TzdbUpdateJob>();
        var suiteRan = false;
        var job = Job(site, store, logger: logger, suite: (_, _) =>
        {
            suiteRan = true;
            return [];
        });

        (await job.CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.Rejected);

        suiteRan.ShouldBeFalse();
        store.Saved.ShouldBeEmpty();
        logger.Collector.LatestRecord.Message.ShouldContain(reason);
    }

    [Theory]
    [Trait("TST", "TST-116")]
    [InlineData("https://nodatime.org/tzdb/tzdb2026f.nzd", "2026f")]
    [InlineData("  https://nodatime.org/tzdb/tzdb2026f.nzd\r\n", "2026f")]
    [InlineData("https://NODATIME.org/tzdb/tzdb2027aa.nzd", "2027aa")]
    [InlineData("http://nodatime.org/tzdb/tzdb2026f.nzd", null)]
    [InlineData("https://nodatime.org.example.com/tzdb/tzdb2026f.nzd", null)]
    [InlineData("https://example.com/tzdb/tzdb2026f.nzd", null)]
    [InlineData("https://nodatime.org:8443/tzdb/tzdb2026f.nzd", null)]
    [InlineData("https://user@nodatime.org/tzdb/tzdb2026f.nzd", null)]
    [InlineData("https://nodatime.org/tzdb/tzdb2026f.nzd?x=1", null)]
    [InlineData("https://nodatime.org/tzdb/tzdb2026f.nzd#x", null)]
    [InlineData("https://nodatime.org/other/tzdb2026f.nzd", null)]
    [InlineData("https://nodatime.org/tzdb/../tzdb/latest.nzd", null)]
    [InlineData("https://nodatime.org/tzdb/tzdb2026f.nzd.exe", null)]
    [InlineData("/tzdb/tzdb2026f.nzd", null)]
    [InlineData("", null)]
    public void Latest_txt_must_name_a_nzd_under_the_tzdb_folder_of_nodatime_org(string text, string? version)
    {
        var parsed = TzdbUpdateJob.TryParseNzdUri(text, out var uri, out var named);

        parsed.ShouldBe(version is not null);
        if (version is not null)
        {
            named.ShouldBe(version);
            uri.ShouldBe(new Uri($"https://nodatime.org/tzdb/tzdb{version}.nzd"));
        }
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public async Task An_answer_of_latest_txt_outside_nodatime_org_is_rejected_and_never_followed()
    {
        using var site = new FakeNodaTime().With("tzdb/latest.txt", "https://attacker.example/tzdb/tzdb2099a.nzd");
        var store = new FakeStore();

        (await Job(site, store).CheckAsync(TestContext.Current.CancellationToken)).ShouldBe(TzdbUpdateOutcome.Rejected);

        site.Requested.ShouldBe(["/tzdb/latest.txt"]);
        store.Saved.ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public async Task A_redirect_of_nodatime_org_is_a_failure_and_its_destination_is_never_asked_for()
    {
        using var site = new FakeNodaTime()
            .With("tzdb/latest.txt", "https://nodatime.org/tzdb/tzdb2099a.nzd")
            .Redirect("tzdb/tzdb2099a.nzd", "https://attacker.example/tzdb2099a.nzd");
        var store = new FakeStore();

        await Should.ThrowAsync<HttpRequestException>(() => Job(site, store).CheckAsync(TestContext.Current.CancellationToken));

        site.Requested.ShouldBe(["/tzdb/latest.txt", "/tzdb/tzdb2099a.nzd"]);
        store.Saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_failure_of_nodatime_org_is_an_exception_so_Hangfire_retries_the_job()
    {
        using var site = new FakeNodaTime();
        var store = new FakeStore();

        await Should.ThrowAsync<HttpRequestException>(() => Job(site, store).CheckAsync(TestContext.Current.CancellationToken));
        store.Saved.ShouldBeEmpty();
    }

    [Fact]
    [Trait("TST", "TST-116")]
    public async Task At_start_an_instance_takes_the_newest_stored_version_only_when_it_is_newer_and_passes_the_suite_again()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var store = new FakeStore();
        var logger = new FakeLogger();
        (await TzdbStartup.ChooseAsync(store, OldEmbedded, Clock, TzdbFiles.Suite, logger, cancellation)).ShouldBeNull("nothing stored");

        store.Saved[NzdVersion] = Nzd;
        var chosen = await TzdbStartup.ChooseAsync(store, OldEmbedded, Clock, TzdbFiles.Suite, logger, cancellation);
        chosen.ShouldNotBeNull().TzdbVersion.ShouldBe(NzdVersion);
        chosen.ForId("America/Tijuana").GetUtcOffset(Instant.FromUtc(2027, 7, 1, 0, 0)).ShouldBe(Offset.FromHours(-7));

        (await TzdbStartup.ChooseAsync(store, NzdVersion, Clock, TzdbFiles.Suite, logger, cancellation)).ShouldBeNull("the embedded one is that version");
        logger.Collector.Count.ShouldBe(0);

        var rejected = await TzdbStartup.ChooseAsync(store, OldEmbedded, Clock, static (_, _) => ["America/Cancun 2026: expected UTC-05 all year, without daylight saving time."], logger, cancellation);
        rejected.ShouldBeNull();
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4313, LogLevel.Error));
        logger.Collector.LatestRecord.Message.ShouldContain("America/Cancun 2026");
    }

    [Fact]
    public async Task At_start_a_store_that_fails_leaves_the_embedded_database_and_a_warning_without_the_message_of_the_SDK()
    {
        var store = new FakeStore { Failure = new InvalidOperationException("https://stjornadadev.blob.core.windows.net/tzdb?sig=secret") };
        var logger = new FakeLogger();

        (await TzdbStartup.ChooseAsync(store, OldEmbedded, Clock, TzdbFiles.Suite, logger, TestContext.Current.CancellationToken)).ShouldBeNull();

        var warning = logger.Collector.GetSnapshot().ShouldHaveSingleItem();
        (warning.Id.Id, warning.Level).ShouldBe((4312, LogLevel.Warning));
        warning.Message.ShouldContain(nameof(InvalidOperationException));
        warning.Message.ShouldNotContain("stjornadadev");
        warning.Exception.ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_store_the_start_does_nothing()
    {
        var services = new ServiceCollection().AddLogging().AddJornadaTzdb(new ConfigurationBuilder().Build()).BuildServiceProvider();

        services.GetService<ITzdbStore>().ShouldBeNull();
        await services.LoadJornadaTzdbAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("http://stjornadadev.blob.core.windows.net/tzdb")]
    [InlineData("https://stjornadadev.blob.core.windows.net/")]
    [InlineData("https://stjornadadev.blob.core.windows.net/tzdb/2026f")]
    [InlineData("https://stjornadadev.blob.core.windows.net/tzdb?sv=2025-01-01&sig=x")]
    [InlineData("https://user:pass@stjornadadev.blob.core.windows.net/tzdb")]
    [InlineData("tzdb")]
    public void The_container_must_be_an_https_URI_without_credentials(string uri)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new(TzdbServiceCollectionExtensions.ContainerUriKey, uri)]).Build();

        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJornadaTzdb(configuration)).Message.ShouldContain("Tzdb:ContainerUri");
    }

    [Fact]
    public void The_worker_schedules_the_job_only_with_a_store_and_talks_to_nodatime_org_without_redirects_nor_decompression()
    {
        var none = new ServiceCollection().AddLogging().AddJornadaTzdb(new ConfigurationBuilder().Build()).AddJornadaTzdbUpdates();
        none.ShouldNotContain(static descriptor => descriptor.ServiceType == typeof(IHostedService));

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new(TzdbServiceCollectionExtensions.ContainerUriKey, "https://stjornadadev.blob.core.windows.net/tzdb")])
            .Build();
        using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IRecurringJobManager>(new RecordingJobs()) // AddJornadaJobServer, in the worker
            .AddJornadaTzdb(configuration)
            .AddJornadaTzdbUpdates()
            .BuildServiceProvider();

        services.GetRequiredService<ITzdbStore>().ShouldBeOfType<BlobTzdbStore>();
        services.GetServices<IHostedService>().ShouldHaveSingleItem().ShouldBeOfType<TzdbUpdateSchedule>();
        services.GetRequiredService<TzdbUpdateJob>().ShouldNotBeNull();
        var client = services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(TzdbUpdateJob));
        client.BaseAddress.ShouldBe(TzdbUpdateJob.Origin);
        client.MaxResponseContentBufferSize.ShouldBe(TzdbFiles.MaxSize);

        // The primary handler of the client of the job, as the factory builds it: a 3xx comes back to the job, which fails on it (the test of the
        // redirect above), instead of being followed to another origin; and the body is never decompressed past its limit.
        var factoryOptions = services.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>().Get(nameof(TzdbUpdateJob));
        var builder = new PrimaryHandlerBuilder();
        foreach (var action in factoryOptions.HttpMessageHandlerBuilderActions)
        {
            action(builder);
        }

        using var primary = builder.PrimaryHandler.ShouldBeOfType<SocketsHttpHandler>();
        primary.AllowAutoRedirect.ShouldBeFalse();
        primary.AutomaticDecompression.ShouldBe(DecompressionMethods.None);
    }

    [Fact]
    public async Task The_schedule_is_weekly_in_the_maintenance_queue_and_a_storage_that_fails_does_not_stop_the_worker()
    {
        var jobs = new RecordingJobs();
        await new TzdbUpdateSchedule(jobs, new FakeLogger<TzdbUpdateSchedule>()).StartAsync(TestContext.Current.CancellationToken);

        var (id, job, cron, options) = jobs.Added.ShouldHaveSingleItem();
        id.ShouldBe("tzdb-update");
        job.Type.ShouldBe(typeof(TzdbUpdateJob));
        job.Method.Name.ShouldBe(nameof(TzdbUpdateJob.RunAsync));
        job.Queue.ShouldBe("maintenance");
        cron.ShouldBe("17 4 * * 1");
        options.TimeZone.Id.ShouldBe("America/Mexico_City");

        var logger = new FakeLogger<TzdbUpdateSchedule>();
        await new TzdbUpdateSchedule(new RecordingJobs { Failure = new TimeoutException() }, logger).StartAsync(TestContext.Current.CancellationToken);
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4321, LogLevel.Error));
    }

    private static TzdbUpdateJob Job(
        FakeNodaTime site, FakeStore store, string embeddedVersion = OldEmbedded, ILogger<TzdbUpdateJob>? logger = null, TzdbSuite? suite = null) =>
        new(new HttpClient(site, disposeHandler: false) { BaseAddress = TzdbUpdateJob.Origin }, store, Clock, logger ?? new FakeLogger<TzdbUpdateJob>())
        {
            EmbeddedVersion = embeddedVersion,
            Suite = suite ?? TzdbFiles.Suite,
        };

    private static byte[] ReadEmbeddedNzd()
    {
        using var stream = typeof(DateTimeZoneProviders).Assembly.GetManifestResourceStream("NodaTime.TimeZones.Tzdb.nzd").ShouldNotBeNull();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private sealed class FixedClock(Instant now) : IClock
    {
        public Instant GetCurrentInstant() => now;
    }

    private sealed class FakeStore : ITzdbStore
    {
        public Dictionary<string, byte[]> Saved { get; } = new(StringComparer.Ordinal);

        public Exception? Failure { get; init; }

        public Task<StoredTzdb?> GetNewestAsync(CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            var newest = Saved.Keys.Order(Comparer<string>.Create(TzdbVersions.Compare)).LastOrDefault();
            return Task.FromResult(newest is null ? null : new StoredTzdb(newest, Saved[newest]));
        }

        public Task<bool> ContainsAsync(string version, CancellationToken cancellationToken) => Task.FromResult(Saved.ContainsKey(version));

        public Task SaveAsync(string version, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            Saved.TryAdd(version, content.ToArray());
            return Task.CompletedTask;
        }
    }

    /// <summary>nodatime.org: the files it serves by path, and the paths asked for; any other path is a 404.</summary>
    private sealed class FakeNodaTime : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Uri> _redirects = new(StringComparer.Ordinal);

        public List<string> Requested { get; } = [];

        public FakeNodaTime With(string path, string text) => With(path, System.Text.Encoding.UTF8.GetBytes(text));

        public FakeNodaTime With(string path, byte[] content)
        {
            _files["/" + path] = content;
            return this;
        }

        /// <summary>Answers the path with a 302 to <paramref name="location"/>.</summary>
        public FakeNodaTime Redirect(string path, string location)
        {
            _redirects["/" + path] = new Uri(location);
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri.ShouldNotBeNull().Host.ShouldBe("nodatime.org");
            var path = request.RequestUri.AbsolutePath;
            Requested.Add(path);
            if (_redirects.TryGetValue(path, out var location))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = location } });
            }

            return Task.FromResult(_files.TryGetValue(path, out var content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    /// <summary>A builder of the handlers of a named client that only keeps what the configuration of the client sets as its primary handler.</summary>
    private sealed class PrimaryHandlerBuilder : HttpMessageHandlerBuilder
    {
        public override string? Name { get; set; } = nameof(TzdbUpdateJob);

        public override HttpMessageHandler PrimaryHandler { get; set; } = new HttpClientHandler();

        public override IList<DelegatingHandler> AdditionalHandlers { get; } = [];

        public override HttpMessageHandler Build() => throw new NotSupportedException();
    }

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
