using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Azure;
using Hangfire;
using Hangfire.Common;
using Jornada.Infrastructure.Basemaps;
using Jornada.Infrastructure.Persistence;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Platform;
using Jornada.Modules.Platform.Anonymizers;
using Jornada.Modules.Platform.Geography;
using Jornada.Modules.Platform.Persistence;
using Jornada.Modules.Platform.Tenants;
using Jornada.SharedKernel.Telemetry;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The monthly load of the municipalities of the Marco Geoestadístico (05 §7.2, BLK-F1-010 part 10c-3), against SQL Server in a container: the job reads
/// the file that operation publishes in the container <c>basemaps</c> (here, a fake store) and replaces <c>plat.Municipality</c> in one transaction with
/// the login of the worker; the locator reads it with the login of the Api. A file that is not what it should be leaves the base as it was.
/// </summary>
public sealed class MunicipalitiesJobTests(SqlServerFixture sql)
{
    // The exterior rings of Culiacán and Hermosillo go clockwise, as a shapefile keeps them: the load turns them, or geography would read the rest of the
    // planet as the municipality.
    private static readonly string[] March =
    [
        Feature("25006", "Culiacán", "Polygon", "[[[-107.6,24.6],[-107.6,25.0],[-107.2,25.0],[-107.2,24.6],[-107.6,24.6]]]"),
        Feature("25018", "Navolato", "Polygon", "[[[-108.0,24.2],[-107.6,24.2],[-107.6,24.6],[-108.0,24.6],[-108.0,24.2]]]"),
        Feature("26030", "Hermosillo", "Polygon", "[[[-111.2,28.9],[-111.2,29.3],[-110.8,29.3],[-110.8,28.9],[-111.2,28.9]]]"),
        Feature(
            "03003",
            "La Paz",
            "MultiPolygon",
            "[[[[-110.6,23.8],[-110.0,23.8],[-110.0,24.3],[-110.6,24.3],[-110.6,23.8]]],[[[-110.45,24.45],[-110.3,24.45],[-110.3,24.6],[-110.45,24.6],[-110.45,24.45]]]]"),
    ];

    private static readonly string[] April =
    [
        Feature("25006", "Culiacán", "Polygon", "[[[-107.6,24.6],[-107.2,24.6],[-107.2,25.0],[-107.6,25.0],[-107.6,24.6]]]"),
        Feature("26030", "Hermosillo", "Polygon", "[[[-111.2,28.9],[-110.8,28.9],[-110.8,29.3],[-111.2,29.3],[-111.2,28.9]]]"),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_monthly_job_replaces_the_base_with_the_municipalities_of_the_file_and_the_locator_reads_them()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        var app = await LoginAsync(database, "jornada_app_role");
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "municipalities.updates");
        var logger = new FakeLogger<MunicipalitiesJob>();

        var store = new FakeBasemaps().With(MunicipalitiesJob.BlobName, Gzip(March));
        (await Job(store, worker, logger).UpdateAsync(Token)).ShouldBe(MunicipalitiesOutcome.Replaced);

        store.Requested.ShouldBe([MunicipalitiesJob.BlobName]);
        (await RowsAsync(database)).ShouldBe([
            "03003 03 La Paz BCS America/Mazatlan",
            "25006 25 Culiacán Sin. America/Mazatlan",
            "25018 25 Navolato Sin. America/Mazatlan",
            "26030 26 Hermosillo Son. America/Hermosillo",
        ]);
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4341, LogLevel.Information));
        logger.Collector.LatestRecord.Message.ShouldBe("The local base of the municipalities now has 4 municipalities of 3 states.");
        await ShouldLocateAsync(app, new()
        {
            [(24.809100m, -107.394000m)] = "25006",
            [(24.4m, -107.8m)] = "25018",
            [(29.072967m, -110.955919m)] = "26030",
            [(24.52m, -110.38m)] = "03003",

            // The sea, El Paso and Madrid: no municipality, which a ring left clockwise would hold.
            [(24.4m, -109.0m)] = null,
            [(31.7619m, -106.485m)] = null,
            [(40.4168m, -3.7038m)] = null,
        });

        // A month later: the municipalities that left the file leave the base too.
        (await Job(new FakeBasemaps().With(MunicipalitiesJob.BlobName, Gzip(April)), worker).UpdateAsync(Token)).ShouldBe(MunicipalitiesOutcome.Replaced);
        (await RowsAsync(database)).Select(static row => row[..5]).ShouldBe(["25006", "26030"]);
        await ShouldLocateAsync(app, new() { [(24.4m, -107.8m)] = null, [(24.809100m, -107.394000m)] = "25006" });

        metrics.GetMeasurementSnapshot().Select(static m => m.Tags[JornadaTelemetry.Tags.Status]).ShouldBe(["replaced", "replaced"]);
    }

    [Theory]
    [InlineData("few-municipalities", "the file has 2 municipalities, fewer than 3.")]
    [InlineData("few-states", "the file has municipalities of 2 states, fewer than 3.")]
    [InlineData("format", "Line 2 of the municipalities: CVEGEO is not the code of a municipality")]
    [InlineData("repeated", "Line 3 of the municipalities: the municipality 25006 is repeated.")]
    [InlineData("not-gzip", null)]
    [InlineData("too-big", "the file weighs more than 64 bytes.")]
    [InlineData("inflates-too-much", "The stream gives more than 512 bytes.")]
    [InlineData("line-too-long", "Line 1 of the municipalities weighs more than 128 bytes.")]
    public async Task A_file_that_is_not_what_it_should_be_is_rejected_with_the_alert_and_the_base_keeps_what_it_had(string served, string? reason)
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        (await Job(new FakeBasemaps().With(MunicipalitiesJob.BlobName, Gzip(March)), worker).UpdateAsync(Token)).ShouldBe(MunicipalitiesOutcome.Replaced);
        var before = await RowsAsync(database);

        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "municipalities.updates");
        var logger = new FakeLogger<MunicipalitiesJob>();
        var bad = new FakeBasemaps();
        var job = Job(bad, worker, logger);
        switch (served)
        {
            case "few-municipalities":
                bad.With(MunicipalitiesJob.BlobName, Gzip(April));
                job = Job(bad, worker, logger, minimumMunicipalities: 3);
                break;
            case "few-states":
                bad.With(MunicipalitiesJob.BlobName, Gzip(April));
                job = Job(bad, worker, logger, minimumStates: 3);
                break;
            case "format":
                bad.With(MunicipalitiesJob.BlobName, Gzip([March[0], March[1].Replace("25018", "33018", StringComparison.Ordinal), March[2]]));
                break;
            case "repeated":
                bad.With(MunicipalitiesJob.BlobName, Gzip([March[0], March[1], March[0]]));
                break;
            case "not-gzip":
                var plain = Encoding.UTF8.GetBytes(string.Join('\n', March));
                bad.With(MunicipalitiesJob.BlobName, plain);
                // The reason is the one of GZipStream for these bytes, not one of the lines or of the limits (MINOR of #214).
                reason = GzipFailure(plain);
                reason.ShouldNotStartWith("Line ");
                break;
            case "too-big":
                bad.With(MunicipalitiesJob.BlobName, Gzip(March));
                job = Job(bad, worker, logger, maxDownloadSize: 64);
                break;
            case "inflates-too-much":
                // A few bytes of gzip that inflate to 64 KiB of zeros: the decompression stops at its limit, before any line is read.
                bad.With(MunicipalitiesJob.BlobName, GzipBytes(new byte[64 * 1024]));
                job = Job(bad, worker, logger, maxTextSize: 512);
                break;
            case "line-too-long":
                bad.With(MunicipalitiesJob.BlobName, Gzip(March));
                job = Job(bad, worker, logger, maxLineBytes: 128);
                break;
        }

        (await job.UpdateAsync(Token)).ShouldBe(MunicipalitiesOutcome.Rejected);

        (await RowsAsync(database)).ShouldBe(before, "a rejected file never touches the base");
        metrics.GetMeasurementSnapshot().Select(static m => m.Tags[JornadaTelemetry.Tags.Status]).ShouldBe(["rejected"]);
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4342, LogLevel.Error));
        logger.Collector.LatestRecord.Message.ShouldContain(reason.ShouldNotBeNull());
        logger.Collector.LatestRecord.Message.ShouldNotContain("Navolato", Case.Sensitive, "a value of the file never reaches the log");
        logger.Collector.LatestRecord.Message.ShouldNotContain("-107.", Case.Sensitive);
    }

    [Fact]
    public async Task Without_the_file_the_base_keeps_what_it_had_with_a_warning_and_a_failure_of_Blob_Storage_is_retried_by_Hangfire()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        using var metrics = new MetricCollector<long>(JornadaTelemetry.Meter, "municipalities.updates");
        var logger = new FakeLogger<MunicipalitiesJob>();

        (await Job(new FakeBasemaps(), worker, logger).UpdateAsync(Token)).ShouldBe(MunicipalitiesOutcome.Missing);

        (await RowsAsync(database)).ShouldBeEmpty();
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4343, LogLevel.Warning));
        metrics.GetMeasurementSnapshot().Select(static m => m.Tags[JornadaTelemetry.Tags.Status]).ShouldBe(["missing"]);

        var down = new FakeBasemaps { Failure = new RequestFailedException(503, "Service Unavailable") };
        await Should.ThrowAsync<RequestFailedException>(() => Job(down, worker).UpdateAsync(Token));
    }

    [Fact]
    public async Task A_boundary_that_SQL_Server_refuses_or_that_holds_more_than_a_hemisphere_rolls_the_whole_load_back()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        (await Job(new FakeBasemaps().With(MunicipalitiesJob.BlobName, Gzip(March)), worker).UpdateAsync(Token)).ShouldBe(MunicipalitiesOutcome.Replaced);
        var before = await RowsAsync(database);
        var factory = new GeometryFactory(new PrecisionModel(), 4326);
        var square = factory.CreatePolygon([new(-107.6, 24.6), new(-107.2, 24.6), new(-107.2, 25.0), new(-107.6, 25.0), new(-107.6, 24.6)]);
        var writer = new WKBWriter(ByteOrder.LittleEndian, handleSRID: false, emitZ: false, emitM: false);

        // What MunicipalityFile never leaves (a ring clockwise: the rest of the planet), and bytes that are no WKB at all.
        foreach (var (boundary, reason) in new[]
                 {
                     (writer.Write(square.Reverse()), "the boundary of the municipality 25006 is not a valid geography of less than a hemisphere."),
                     ([0x01, 0x03, 0x00, 0x00, 0x00, 0xFF], "SQL Server refused a boundary as a geography (error "),
                 })
        {
            var load = await MunicipalityLoadReader.BeginAsync(worker, Token);
            await using (load)
            {
                await load.AddAsync(
                    [
                        new MunicipalityRow("26030", "26", "Hermosillo", "Son.", "America/Hermosillo", writer.Write(square)),
                        new MunicipalityRow("25006", "25", "Culiacán", "Sin.", "America/Mazatlan", boundary),
                    ],
                    Token);
                (await load.ReplaceAsync(Token)).ShouldNotBeNull().ShouldStartWith(reason);
            }

            (await RowsAsync(database)).ShouldBe(before, "the whole load is rolled back");
        }
    }

    [Fact]
    public async Task Only_the_worker_writes_the_base_and_the_Api_only_reads_it()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var app = await LoginAsync(database, "jornada_app_role");
        const string Insert = """
            INSERT INTO plat.Municipality (Code, StateCode, Name, StateAbbrev, TimeZone, Boundary)
            VALUES ('25006', '25', N'Culiacán', 'Sin.', 'America/Mazatlan',
                geography::STGeomFromText('POLYGON((-107.6 24.6, -107.2 24.6, -107.2 25.0, -107.6 25.0, -107.6 24.6))', 4326));
            """;

        await using (var connection = new SqlConnection(app))
        {
            await connection.OpenAsync(Token);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, Insert))).Number.ShouldBe(229, "INSERT denied");
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM plat.Municipality;"))).Number.ShouldBe(229);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE plat.Municipality SET Name = N'x';"))).Number.ShouldBe(229);
        }

        var worker = await LoginAsync(database, "jornada_worker_role");
        await using (var connection = new SqlConnection(worker))
        {
            await connection.OpenAsync(Token);
            await AppendOnlyTests.ExecuteAsync(connection, Insert);
            (await Should.ThrowAsync<SqlException>(() => AppendOnlyTests.ExecuteAsync(connection, "UPDATE plat.Municipality SET Name = N'x';"))).Number
                .ShouldBe(229, "nobody edits a row: the load replaces them all");
            await AppendOnlyTests.ExecuteAsync(connection, "DELETE FROM plat.Municipality;");
        }
    }

    [Fact]
    public async Task The_worker_schedules_the_monthly_job_and_runs_it_at_once_only_while_the_base_is_empty()
    {
        await using var database = await TestDatabase.CreateAsync(sql, withRoles: true);
        var worker = await LoginAsync(database, "jornada_worker_role");
        var jobs = new RecordingJobs();
        var schedule = new MunicipalitiesSchedule(jobs, new SqlConnectionStringSource(() => worker), new FakeLogger<MunicipalitiesSchedule>());

        await schedule.StartAsync(Token);

        var added = jobs.Added.ShouldHaveSingleItem();
        added.Id.ShouldBe(MunicipalitiesSchedule.RecurringJobId);
        added.Cron.ShouldBe("17 4 4 * *");
        added.Job.Queue.ShouldBe("maintenance");
        added.Job.Type.ShouldBe(typeof(MunicipalitiesJob));
        added.Options.TimeZone.Id.ShouldBe("America/Mexico_City");
        jobs.Triggered.ShouldBe([MunicipalitiesSchedule.RecurringJobId], "the base is empty: the first deployment loads it at once");

        await Job(new FakeBasemaps().With(MunicipalitiesJob.BlobName, Gzip(March)), worker).UpdateAsync(Token);

        await schedule.StartAsync(Token);
        jobs.Added.Count.ShouldBe(2);
        jobs.Triggered.Count.ShouldBe(1, "with the base loaded, the month waits for its date");

        var logger = new FakeLogger<MunicipalitiesSchedule>();
        await new MunicipalitiesSchedule(new RecordingJobs(), new SqlConnectionStringSource(static () => throw new InvalidOperationException("No connection string.")), logger)
            .StartAsync(Token);
        (logger.Collector.LatestRecord.Id.Id, logger.Collector.LatestRecord.Level).ShouldBe((4344, LogLevel.Error));
        logger.Collector.LatestRecord.Message.ShouldContain(nameof(InvalidOperationException));
        logger.Collector.LatestRecord.Message.ShouldNotContain("No connection string");
    }

    [Fact]
    public void The_worker_registers_the_load_only_with_the_container_of_the_base_maps()
    {
        using (var none = Worker(new ConfigurationBuilder().Build()))
        {
            none.GetService<IBasemapStore>().ShouldBeNull();
            none.GetService<MunicipalitiesJob>().ShouldBeNull();
            none.GetServices<IHostedService>().Select(static service => service.GetType()).ShouldBe([typeof(AnonymizerNetworksSchedule), typeof(ProvisionTenantsSchedule)]);
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new(BasemapsServiceCollectionExtensions.ContainerUriKey, "https://stjornadadev.blob.core.windows.net/basemaps")])
            .Build();
        using var services = Worker(configuration);
        services.GetRequiredService<IBasemapStore>().ShouldBeOfType<BlobBasemapStore>();
        services.GetRequiredService<MunicipalitiesJob>().ShouldNotBeNull();
        services.GetServices<IHostedService>().Select(static service => service.GetType())
            .ShouldBe([typeof(AnonymizerNetworksSchedule), typeof(ProvisionTenantsSchedule), typeof(MunicipalitiesSchedule)]);
    }

    [Theory]
    [InlineData("http://stjornadadev.blob.core.windows.net/basemaps")]
    [InlineData("https://stjornadadev.blob.core.windows.net/")]
    [InlineData("https://stjornadadev.blob.core.windows.net/basemaps/inegi")]
    [InlineData("https://stjornadadev.blob.core.windows.net/basemaps?sv=2025-01-01&sig=x")]
    [InlineData("https://user:pass@stjornadadev.blob.core.windows.net/basemaps")]
    [InlineData("basemaps")]
    public void The_container_must_be_an_https_URI_without_credentials(string uri)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([new(BasemapsServiceCollectionExtensions.ContainerUriKey, uri)]).Build();

        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJornadaBasemaps(configuration)).Message.ShouldContain("Basemaps:ContainerUri");
    }

    private static ServiceProvider Worker(IConfiguration configuration) =>
        new ServiceCollection()
            .AddLogging()
            .AddSingleton<IRecurringJobManager>(new RecordingJobs()) // AddJornadaJobServer, in the worker
            .AddSingleton(new SqlConnectionStringSource(static () => "Server=unused")) // AddJornadaPersistence
            .AddJornadaBasemaps(configuration)
            .AddPlatformWorker()
            .BuildServiceProvider();

    private static MunicipalitiesJob Job(
        FakeBasemaps store,
        string connectionString,
        ILogger<MunicipalitiesJob>? logger = null,
        int minimumMunicipalities = 1,
        int minimumStates = 1,
        long maxDownloadSize = 32L * 1024 * 1024,
        long maxTextSize = 256L * 1024 * 1024,
        int maxLineBytes = 1024 * 1024) =>
        new(store, new SqlConnectionStringSource(() => connectionString), logger ?? new FakeLogger<MunicipalitiesJob>())
        {
            MinimumMunicipalities = minimumMunicipalities,
            MinimumStates = minimumStates,
            MaxDownloadSize = maxDownloadSize,
            MaxTextSize = maxTextSize,
            MaxLineBytes = maxLineBytes,
            BatchSize = 2,
        };

    private static string Feature(string code, string name, string type, string coordinates) =>
        $"{{\"type\":\"Feature\",\"properties\":{{\"CVEGEO\":\"{code}\",\"CVE_ENT\":\"{code[..2]}\",\"CVE_MUN\":\"{code[2..]}\",\"NOMGEO\":\"{name}\"}},"
        + $"\"geometry\":{{\"type\":\"{type}\",\"coordinates\":{coordinates}}}}}";

    private static async Task ShouldLocateAsync(string connectionString, Dictionary<(decimal Latitude, decimal Longitude), string?> expected)
    {
        await using var context = new PlatformDbContext(PlatformDatabase.Options(connectionString));
        var locator = new SqlMunicipalityLocator(context);
        foreach (var ((latitude, longitude), code) in expected)
        {
            ((await locator.LocateAsync(latitude, longitude, Token))?.Code).ShouldBe(code, $"{latitude}, {longitude}");
        }
    }

    private static async Task<List<string>> RowsAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT Code, StateCode, Name, StateAbbrev, TimeZone, Boundary.STIsValid(), Boundary.EnvelopeAngle() FROM plat.Municipality ORDER BY Code;", connection);
        await using var reader = await command.ExecuteReaderAsync(Token);
        List<string> rows = [];
        while (await reader.ReadAsync(Token))
        {
            reader.GetBoolean(5).ShouldBeTrue(reader.GetString(0));
            reader.GetDouble(6).ShouldBeLessThan(90, reader.GetString(0));
            rows.Add($"{reader.GetString(0)} {reader.GetString(1)} {reader.GetString(2)} {reader.GetString(3)} {reader.GetString(4)}");
        }

        return rows;
    }

    /// <summary>A login with only <paramref name="role"/>, as the identities of the hosts have in each environment (05 §4.4).</summary>
    private static async Task<string> LoginAsync(TestDatabase database, string role)
    {
        var login = "munic_" + Guid.NewGuid().ToString("N")[..12];
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        await using (var connection = await database.OpenAsync())
        {
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
            await AppendOnlyTests.ExecuteAsync(connection, $"CREATE USER [{login}] FOR LOGIN [{login}]; ALTER ROLE {role} ADD MEMBER [{login}];");
        }

        return new SqlConnectionStringBuilder(database.ConnectionString) { UserID = login, Password = password, IntegratedSecurity = false }.ConnectionString;
    }

    /// <summary>What <see cref="GZipStream"/> says of bytes that are not gzip.</summary>
    private static string GzipFailure(byte[] bytes)
    {
        using var gzip = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        return Should.Throw<InvalidDataException>(() => gzip.CopyTo(Stream.Null)).Message;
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

    /// <summary>The container <c>basemaps</c>: the blobs it has by name, and the names asked for; any other name is not there.</summary>
    private sealed class FakeBasemaps : IBasemapStore
    {
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

        public List<string> Requested { get; } = [];

        /// <summary>When set, every read fails with it (Blob Storage does not answer).</summary>
        public Exception? Failure { get; init; }

        public FakeBasemaps With(string name, byte[] content)
        {
            _blobs[name] = content;
            return this;
        }

        public Task<BasemapFile?> OpenAsync(string name, CancellationToken cancellationToken)
        {
            Requested.Add(name);
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(_blobs.TryGetValue(name, out var content) ? new BasemapFile(new MemoryStream(content, writable: false), content.Length) : null);
        }

        // The job reads the whole file; the ranges are for the map of the API (part 10f-1).
        public Task<BasemapSlice?> ReadAsync(string name, long offset, long length, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<BasemapInfo?> GetInfoAsync(string name, CancellationToken cancellationToken) => throw new NotSupportedException();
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
