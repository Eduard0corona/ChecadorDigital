using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Hangfire;
using Hangfire.Common;
using Jornada.Infrastructure.Persistence;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Anonymizers;
using Jornada.Modules.Platform.Persistence;
using Jornada.Modules.Platform.Tenants;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The local base of the networks of anonymizers (05 §7.6, F12; BLK-F1-007 part 7d; TST-064 part 3), against SQL Server in a container: the monthly job
/// reads the file of a fake iptoasn.com, keeps the ranges of the curated list and replaces the whole table in one transaction with the login of the worker;
/// the lookup of the punch path answers from the table with the login of the Api. A file that is not what it should be leaves the base as it was.
/// </summary>
public sealed class AnonymizerNetworksTests(SqlServerFixture sql)
{
    private const string FilePath = "/data/ip2asn-combined.tsv.gz";

    private static readonly string[] March =
    [
        "1.0.0.0\t1.0.0.255\t13335\tUS\tCLOUDFLARENET",
        "1.0.1.0\t1.0.3.255\t4134\tCN\tCHINANET-BACKBONE",
        "3.0.0.0\t3.0.255.255\t16509\tUS\tAMAZON-02",
        "3.1.0.0\t3.1.255.255\t16509\tUS\tAMAZON-02",
        "187.188.0.0\t187.191.255.255\t8151\tMX\tUninet S.A. de C.V.",
        "2600:1f00::\t2600:1fff:ffff:ffff:ffff:ffff:ffff:ffff\t16509\tUS\tAMAZON-02",
        "0.0.0.0\t0.255.255.255\t0\tNone\tNot routed",
    ];

    private static readonly string[] April =
    [
        "1.0.0.0\t1.0.0.255\t13335\tUS\tCLOUDFLARENET",
        "185.65.134.0\t185.65.135.255\t39351\tSE\t31173 Services AB",
        "187.188.0.0\t187.191.255.255\t8151\tMX\tUninet S.A. de C.V.",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("TST", "TST-064")]
    public async Task F12_the_monthly_job_replaces_the_base_with_the_ranges_of_the_list_and_the_punch_path_reads_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        var app = await LoginAsync(database, "jornada_app_role");
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "anonymizer.networks.updates");

        using var site = new FakeIpToAsn().With(FilePath, Gzip(March));
        (await Job(site, worker).UpdateAsync(Token)).ShouldBe(AnonymizerNetworksOutcome.Replaced);

        site.Requested.ShouldBe([FilePath]);
        (await RowsAsync(database)).ShouldBe([
            "4 1.0.0.0-1.0.0.255 13335",
            "4 3.0.0.0-3.1.255.255 16509",
            "6 2600:1f00::-2600:1fff:ffff:ffff:ffff:ffff:ffff:ffff 16509",
        ]);
        await ShouldBeAnonymizersAsync(app, new()
        {
            ["3.0.0.0"] = true,
            ["3.1.255.255"] = true,
            ["::ffff:3.0.0.7"] = true,
            ["2600:1f00::1"] = true,
            ["2.255.255.255"] = false,
            ["3.2.0.0"] = false,
            ["2600:2000::"] = false,
            ["187.188.1.1"] = false,
            ["201.150.10.45"] = false,
        });

        // A month later: the ranges that left the routing table of the list leave the base too.
        using var april = new FakeIpToAsn().With(FilePath, Gzip(April));
        (await Job(april, worker).UpdateAsync(Token)).ShouldBe(AnonymizerNetworksOutcome.Replaced);
        (await RowsAsync(database)).ShouldBe(["4 1.0.0.0-1.0.0.255 13335", "4 185.65.134.0-185.65.135.255 39351"]);
        await ShouldBeAnonymizersAsync(app, new() { ["3.0.0.7"] = false, ["185.65.135.1"] = true, ["2600:1f00::1"] = false });

        metrics.GetMeasurementSnapshot().Select(static m => m.Tags[JornadaTelemetry.Tags.Status]).ShouldBe(["replaced", "replaced"]);
    }

    [Theory]
    [Trait("TST", "TST-064")]
    [InlineData("few-lines", "lines, fewer than")]
    [InlineData("few-ranges", "ranges of the list, fewer than")]
    [InlineData("format", "Line 2 of ip2asn-combined.tsv")]
    [InlineData("not-gzip", "")]
    [InlineData("not-utf8", "not text in UTF-8")]
    [InlineData("too-big", "weighs more than")]
    [InlineData("too-big-chunked", "gives more than 64 bytes")]
    [InlineData("inflates-too-much", "gives more than 512 bytes")]
    public async Task F12_a_file_that_is_not_what_it_should_be_is_rejected_with_the_alert_and_the_base_keeps_what_it_had(string served, string reason)
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        using (var site = new FakeIpToAsn().With(FilePath, Gzip(March)))
        {
            (await Job(site, worker).UpdateAsync(Token)).ShouldBe(AnonymizerNetworksOutcome.Replaced);
        }

        var before = await RowsAsync(database);
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "anonymizer.networks.updates");
        var logger = new FakeLogger<AnonymizerNetworksJob>();
        using var bad = new FakeIpToAsn();
        var job = Job(bad, worker, logger);
        switch (served)
        {
            case "few-lines":
                bad.With(FilePath, Gzip(April));
                job = Job(bad, worker, logger, minimumLines: 4);
                break;
            case "few-ranges":
                bad.With(FilePath, Gzip(April));
                job = Job(bad, worker, logger, minimumRanges: 3);
                break;
            case "format":
                bad.With(FilePath, Gzip([March[0], "3.0.0.0 3.0.255.255 16509 US AMAZON-02", March[2]]));
                break;
            case "not-gzip":
                bad.With(FilePath, Encoding.UTF8.GetBytes(string.Join('\n', March)));
                break;
            case "not-utf8":
                bad.With(FilePath, GzipBytes([.. Encoding.UTF8.GetBytes(March[2] + "\n"), 0x33, 0xFF, 0xFE, 0x0A]));
                break;
            case "too-big":
                bad.With(FilePath, Gzip(March), contentLength: 65);
                job = Job(bad, worker, logger, maxDownloadSize: 64);
                break;
            case "too-big-chunked":
                // No Content-Length to refuse up front: the download stops at its limit as it reads.
                bad.With(FilePath, Gzip(March), chunked: true);
                job = Job(bad, worker, logger, maxDownloadSize: 64);
                break;
            case "inflates-too-much":
                // A few bytes of gzip that inflate to 64 KiB of zeros: the decompression stops at its limit, before any line is read.
                bad.With(FilePath, GzipBytes(new byte[64 * 1024]));
                job = Job(bad, worker, logger, maxTextSize: 512);
                break;
        }

        (await job.UpdateAsync(Token)).ShouldBe(AnonymizerNetworksOutcome.Rejected);

        (await RowsAsync(database)).ShouldBe(before, "a rejected file never touches the base");
        metrics.GetMeasurementSnapshot().Select(static m => m.Tags[JornadaTelemetry.Tags.Status]).ShouldBe(["rejected"]);
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4332, LogLevel.Error));
        logger.Collector.LatestRecord.Message.ShouldContain(reason);
    }

    [Fact]
    [Trait("TST", "TST-064")]
    public async Task F12_a_redirect_or_a_failure_of_iptoasn_is_an_exception_so_Hangfire_retries_and_the_destination_is_never_asked_for()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");

        using var redirect = new FakeIpToAsn().Redirect(FilePath, "https://attacker.example/ip2asn-combined.tsv.gz");
        await Should.ThrowAsync<HttpRequestException>(() => Job(redirect, worker).UpdateAsync(Token));
        redirect.Requested.ShouldBe([FilePath]);

        using var down = new FakeIpToAsn();
        await Should.ThrowAsync<HttpRequestException>(() => Job(down, worker).UpdateAsync(Token));
        (await RowsAsync(database)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_the_worker_writes_the_base_and_the_Api_only_reads_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var app = await LoginAsync(database, "jornada_app_role");
        const string insert = "INSERT INTO plat.AnonymizerNetwork (Family, RangeStart, RangeEnd, Asn) VALUES (4, 0x03000000, 0x030000FF, 16509);";

        await using (var connection = new SqlConnection(app))
        {
            await connection.OpenAsync(Token);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, insert))).Number.ShouldBe(229, "INSERT denied");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM plat.AnonymizerNetwork;"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE plat.AnonymizerNetwork SET Asn = 1;"))).Number.ShouldBe(229);
        }

        // The CHECK of the table hold for a row written by hand too: a range of one family, of its length and in order.
        await using var owner = await database.OpenAsync();
        foreach (var (row, constraint) in new[]
                 {
                     ("(5, 0x03000000, 0x030000FF, 16509)", "CK_AnonymizerNetwork_Family"),
                     ("(4, 0x030000FF, 0x03000000, 16509)", "CK_AnonymizerNetwork_Range"),
                     ("(6, 0x03000000, 0x030000FF, 16509)", "CK_AnonymizerNetwork_Range"),
                     ("(4, 0x03000000, 0x0300, 16509)", "CK_AnonymizerNetwork_Range"),
                     ("(4, 0x03000000, 0x030000FF, 0)", "CK_AnonymizerNetwork_Asn"),
                     ("(4, 0x03000000, 0x030000FF, 4294967296)", "CK_AnonymizerNetwork_Asn"),
                 })
        {
            var refused = await Should.ThrowAsync<SqlException>(
                () => AppendOnlyTests.ExecuteAsync(owner, $"INSERT INTO plat.AnonymizerNetwork (Family, RangeStart, RangeEnd, Asn) VALUES {row};"));
            refused.Message.ShouldContain(constraint, Case.Sensitive, row);
        }
    }

    [Fact]
    public async Task The_worker_schedules_the_monthly_job_and_runs_it_at_once_only_while_the_base_is_empty()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        var jobs = new RecordingJobs();
        var schedule = new AnonymizerNetworksSchedule(jobs, new SqlConnectionStringSource(() => worker), new FakeLogger<AnonymizerNetworksSchedule>());

        await schedule.StartAsync(Token);

        var added = jobs.Added.ShouldHaveSingleItem();
        added.Id.ShouldBe(AnonymizerNetworksSchedule.RecurringJobId);
        added.Cron.ShouldBe("43 3 3 * *");
        added.Job.Queue.ShouldBe("maintenance");
        added.Job.Type.ShouldBe(typeof(AnonymizerNetworksJob));
        added.Options.TimeZone.Id.ShouldBe("America/Mexico_City");
        jobs.Triggered.ShouldBe([AnonymizerNetworksSchedule.RecurringJobId], "the base is empty: the first deployment loads it at once");

        using (var site = new FakeIpToAsn().With(FilePath, Gzip(March)))
        {
            await Job(site, worker).UpdateAsync(Token);
        }

        await schedule.StartAsync(Token);
        jobs.Added.Count.ShouldBe(2);
        jobs.Triggered.Count.ShouldBe(1, "with the base loaded, the month waits for its date");
    }

    [Fact]
    public async Task The_client_of_the_job_never_follows_a_redirect_and_a_schedule_without_SQL_does_not_stop_the_worker()
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IRecurringJobManager>(new RecordingJobs()) // AddJornadaJobServer, in the worker
            .AddSingleton(new SqlConnectionStringSource(static () => "Server=unused")) // AddJornadaPersistence
            .AddPlatformWorker()
            .BuildServiceProvider();

        services.GetServices<IHostedService>().Select(static service => service.GetType()).ShouldBe([typeof(AnonymizerNetworksSchedule), typeof(ProvisionTenantsSchedule)]);
        services.GetRequiredService<AnonymizerNetworksJob>().ShouldNotBeNull();
        services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(AnonymizerNetworksJob)).BaseAddress.ShouldBe(AnonymizerNetworksJob.Origin);

        // The primary handler of the client, as the factory builds it: a 3xx comes back to the job, which fails on it, instead of being followed to another
        // origin; and the body reaches the job compressed, where its decompression has a limit.
        var factoryOptions = services.GetRequiredService<IOptionsMonitor<HttpClientFactoryOptions>>().Get(nameof(AnonymizerNetworksJob));
        var builder = new PrimaryHandlerBuilder();
        foreach (var action in factoryOptions.HttpMessageHandlerBuilderActions)
        {
            action(builder);
        }

        using var primary = builder.PrimaryHandler.ShouldBeOfType<SocketsHttpHandler>();
        primary.AllowAutoRedirect.ShouldBeFalse();
        primary.AutomaticDecompression.ShouldBe(DecompressionMethods.None);

        var jobs = new RecordingJobs();
        var logger = new FakeLogger<AnonymizerNetworksSchedule>();
        await new AnonymizerNetworksSchedule(jobs, new SqlConnectionStringSource(static () => throw new InvalidOperationException("No connection string.")), logger)
            .StartAsync(Token);
        jobs.Added.ShouldHaveSingleItem();
        jobs.Triggered.ShouldBeEmpty();
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4333, LogLevel.Error));
    }

    private static AnonymizerNetworksJob Job(
        FakeIpToAsn site,
        string connectionString,
        ILogger<AnonymizerNetworksJob>? logger = null,
        int minimumLines = 1,
        int minimumRanges = 1,
        long maxDownloadSize = 32L * 1024 * 1024,
        long maxTextSize = 256L * 1024 * 1024) =>
        new(new HttpClient(site, disposeHandler: false) { BaseAddress = AnonymizerNetworksJob.Origin }, new SqlConnectionStringSource(() => connectionString),
            logger ?? new FakeLogger<AnonymizerNetworksJob>())
        {
            MinimumLines = minimumLines,
            MinimumRanges = minimumRanges,
            MaxDownloadSize = maxDownloadSize,
            MaxTextSize = maxTextSize,
        };

    private static async Task ShouldBeAnonymizersAsync(string connectionString, Dictionary<string, bool> expected)
    {
        await using var context = new PlatformDbContext(PlatformDatabase.Options(connectionString));
        var lookup = new SqlAnonymizerNetworks(context);
        foreach (var (address, anonymizer) in expected)
        {
            (await lookup.IsAnonymizerAsync(IPAddress.Parse(address), Token)).ShouldBe(anonymizer, address);
        }
    }

    private static async Task<List<string>> RowsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = new SqlCommand("SELECT Family, RangeStart, RangeEnd, Asn FROM plat.AnonymizerNetwork ORDER BY Family, RangeStart;", connection);
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<string> rows = [];
        while (await reader.ReadAsync(Token))
        {
            rows.Add($"{reader.GetByte(0)} {new IPAddress((byte[])reader[1])}-{new IPAddress((byte[])reader[2])} {reader.GetInt64(3)}");
        }

        return rows;
    }

    /// <summary>A login with only <paramref name="role"/>, as the identities of the hosts have in each environment (05 §4.4).</summary>
    private static async Task<string> LoginAsync(TestDatabase database, string role)
    {
        var login = "anon_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE {role} ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    private static byte[] Gzip(string[] lines) => GzipBytes(Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));

    private static byte[] GzipBytes(byte[] content)
    {
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(content);
        }

        return compressed.ToArray();
    }

    /// <summary>iptoasn.com: the files it serves by path, and the paths asked for; any other path is a 404.</summary>
    private sealed class FakeIpToAsn : HttpMessageHandler
    {
        private readonly Dictionary<string, (byte[] Content, long? Length, bool Chunked)> _files = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Uri> _redirects = new(StringComparer.Ordinal);

        public List<string> Requested { get; } = [];

        /// <summary>Serves <paramref name="content"/> at <paramref name="path"/>, with its length or <paramref name="contentLength"/>, or chunked without one.</summary>
        public FakeIpToAsn With(string path, byte[] content, long? contentLength = null, bool chunked = false)
        {
            _files[path] = (content, contentLength, chunked);
            return this;
        }

        public FakeIpToAsn Redirect(string path, string location)
        {
            _redirects[path] = new Uri(location);
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri.ShouldNotBeNull().Host.ShouldBe("iptoasn.com");
            var path = request.RequestUri.AbsolutePath;
            Requested.Add(path);
            if (_redirects.TryGetValue(path, out var location))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = location } });
            }

            if (!_files.TryGetValue(path, out var file))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            var content = new ByteArrayContent(file.Content);
            if (file.Chunked)
            {
                content.Headers.ContentLength = null;
            }
            else if (file.Length is { } length)
            {
                content.Headers.ContentLength = length;
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            response.Headers.TransferEncodingChunked = file.Chunked;
            return Task.FromResult(response);
        }
    }

    /// <summary>A builder of the handlers of a named client that only keeps what the configuration of the client sets as its primary handler.</summary>
    private sealed class PrimaryHandlerBuilder : HttpMessageHandlerBuilder
    {
        public override string? Name { get; set; } = nameof(AnonymizerNetworksJob);

        public override HttpMessageHandler PrimaryHandler { get; set; } = new HttpClientHandler();

        public override IList<DelegatingHandler> AdditionalHandlers { get; } = [];

        public override HttpMessageHandler Build() => throw new NotSupportedException();
    }

    private sealed class RecordingJobs : IRecurringJobManager
    {
        public List<(string Id, Job Job, string Cron, RecurringJobOptions Options)> Added { get; } = [];

        public List<string> Triggered { get; } = [];

        public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) =>
            Added.Add((recurringJobId, job, cronExpression, options));

        public void Trigger(string recurringJobId) => Triggered.Add(recurringJobId);

        public void RemoveIfExists(string recurringJobId) => throw new NotSupportedException();
    }
}
