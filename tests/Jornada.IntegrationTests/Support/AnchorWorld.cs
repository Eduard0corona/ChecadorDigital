using System.IO.Compression;
using System.Linq.Expressions;
using System.Text.Json.Nodes;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Jornada.Application;
using Jornada.Application.Authorization;
using Jornada.Infrastructure.Anchors;
using Jornada.Infrastructure.Tenancy;
using Jornada.Modules.Integrity;
using Jornada.Modules.Integrity.Anchors;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.Integrity.Persistence;
using Jornada.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// The world of the tests of the daily anchor (BLK-F1-015 parts 15d and 15e): a database of its own with the ledger and the outbox, a container of its own
/// in Azurite behind <see cref="BlobAnchorStore"/>, a clock the test moves and the logs of the run. The helpers append to the ledger, run
/// <see cref="AnchorDailyRootsJob"/> and <see cref="VerifyIntegrityJob"/> and read back the index, the outbox and the blobs, each in the scope of its tenant.
/// </summary>
/// <param name="Database">The database.</param>
/// <param name="Container">The container <c>anchors</c> of the test.</param>
/// <param name="Clock">The clock of the jobs.</param>
/// <param name="Logs">The messages logged while the test runs.</param>
internal sealed record AnchorWorld(TestDatabase Database, BlobContainerClient Container, FieldEncryptionTests.MutableClock Clock, AnchorWorld.CapturedLogs Logs)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A new world whose clock starts at <paramref name="now"/>.</summary>
    /// <param name="sql">The SQL Server of the tests.</param>
    /// <param name="azurite">The Blob service of the tests.</param>
    /// <param name="now">The instant of the clock.</param>
    /// <param name="withReporting">Whether the database has the schema <c>rep</c> too (the exports, BLK-F1-030 part 30d-2).</param>
    /// <param name="configure">What the test adds to the services, after those of the world.</param>
    /// <param name="withPlatform">Whether the database has the schema <c>plat</c> too (the public registry of verification, BLK-F1-031 part 31d).</param>
    public static async Task<AnchorWorld> CreateAsync(
        SqlServerFixture sql, TzdbBlobStoreTests.Azurite azurite, Instant now, bool withReporting = false, Action<IServiceCollection>? configure = null,
        bool withPlatform = false)
    {
        ArgumentNullException.ThrowIfNull(azurite);
        var container = await azurite.NewContainerAsync();
        var clock = new FieldEncryptionTests.MutableClock(now);
        var logs = new CapturedLogs();
        var database = await TestDatabase.CreateAsync(sql, withLedger: true, withOutbox: true, withReporting: withReporting, withPlatform: withPlatform, configure: services =>
        {
            services.AddLogging(builder => builder.AddProvider(logs));
            services.AddMetrics();
            services.AddSingleton<IClock>(clock);
            services.AddIntegrityModule();
            services.AddScoped<IAnchorBlobStore>(provider => new BlobAnchorStore(container, provider.GetRequiredService<ITenantContext>()));

            // The query of a chain asks Organization for the scope of the caller (05 §4.6); these tests only chain, so a scope that reaches no one.
            services.AddScoped<IEmployeeScopeFilter, NoOneInScope>();
            configure?.Invoke(services);
        });
        return new AnchorWorld(database, container, clock, logs);
    }

    /// <summary>Appends a <c>PunchRecorded</c> to the chain of <paramref name="employee"/> under <paramref name="employer"/>, at the instant of the clock.</summary>
    public static Task<LedgerReceipt> AppendAsync(AnchorWorld world, TenantId tenant, EmployeeId employee, Guid employer, string punchType) =>
        AppendAsync(world, tenant, employee, employer, Guid.CreateVersion7(), new JsonObject { ["punchType"] = punchType });

    /// <summary>
    /// Appends a <c>PunchRecorded</c> with its source and its body to the chain of <paramref name="employee"/> under <paramref name="employer"/>, at the
    /// instant of the clock: the entries of the golden packages, whose bytes depend only on what the test gives (BLK-F1-031 part 31b-2).
    /// </summary>
    public static Task<LedgerReceipt> AppendAsync(AnchorWorld world, TenantId tenant, EmployeeId employee, Guid employer, Guid source, JsonObject body) =>
        AppendAsync(world, tenant, employee, employer, LedgerEntryTypes.PunchRecorded, source, body);

    /// <summary>
    /// Appends a fact of <paramref name="type"/> with its source and its body to the chain of <paramref name="employee"/> under <paramref name="employer"/>,
    /// at the instant of the clock: an act on the agreement with the body Compliance chains (BLK-F1-030 part 30f).
    /// </summary>
    public static async Task<LedgerReceipt> AppendAsync(
        AnchorWorld world, TenantId tenant, EmployeeId employee, Guid employer, string type, Guid source, JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(world);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        var ledger = scope.ServiceProvider.GetRequiredService<IIntegrityLedger>();
        LedgerReceipt? receipt = null;
        var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync<int>(
            async cancellationToken =>
            {
                receipt = await ledger.AppendAsync(
                    new LedgerFact(employee, employer, type, source, body),
                    cancellationToken);
                return 1;
            },
            Token);
        result.IsSuccess.ShouldBeTrue();
        return receipt.ShouldNotBeNull();
    }

    /// <summary>One run of <see cref="AnchorDailyRootsJob"/> over the tenant.</summary>
    public static async Task<int> AnchorAsync(AnchorWorld world, TenantId tenant, int maxDaysPerRun = 62, IUnitOfWork? unitOfWork = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var job = new AnchorDailyRootsJob(
            services.GetRequiredService<IntegrityDbContext>(),
            services.GetRequiredService<IAnchorBlobStore>(),
            unitOfWork ?? services.GetRequiredService<IUnitOfWork>(),
            services.GetRequiredService<IOutbox>(),
            services.GetRequiredService<IClock>(),
            services.GetRequiredService<ILogger<AnchorDailyRootsJob>>())
        {
            MaxDaysPerRun = maxDaysPerRun,
        };
        return await job.RunAsync(tenant, Token);
    }

    /// <summary>One run of <see cref="AnchorDailyRootsJob"/> over the tenant whose unit of work or store wraps the one of its own scope.</summary>
    public static async Task<int> AnchorWrappedAsync(
        AnchorWorld world, TenantId tenant, Func<IUnitOfWork, IUnitOfWork>? unitOfWork = null, Func<IAnchorBlobStore, IAnchorBlobStore>? store = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var job = new AnchorDailyRootsJob(
            services.GetRequiredService<IntegrityDbContext>(),
            (store ?? (static inner => inner))(services.GetRequiredService<IAnchorBlobStore>()),
            (unitOfWork ?? (static inner => inner))(services.GetRequiredService<IUnitOfWork>()),
            services.GetRequiredService<IOutbox>(),
            services.GetRequiredService<IClock>(),
            services.GetRequiredService<ILogger<AnchorDailyRootsJob>>());
        return await job.RunAsync(tenant, Token);
    }

    /// <summary>One run of <see cref="VerifyIntegrityJob"/> over the tenant, whose unit of work may wrap the one of its own scope.</summary>
    public static async Task<int> VerifyAsync(
        AnchorWorld world, TenantId tenant, int maxDaysPerRun = 62, int chainPageSize = 1000, Func<IUnitOfWork, IUnitOfWork>? unitOfWork = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var job = new VerifyIntegrityJob(
            services.GetRequiredService<IntegrityDbContext>(),
            services.GetRequiredService<IAnchorBlobStore>(),
            (unitOfWork ?? (static inner => inner))(services.GetRequiredService<IUnitOfWork>()),
            services.GetRequiredService<IOutbox>(),
            services.GetRequiredService<IClock>(),
            services.GetRequiredService<ILogger<VerifyIntegrityJob>>())
        {
            MaxDaysPerRun = maxDaysPerRun,
            ChainPageSize = chainPageSize,
        };
        return await job.RunAsync(tenant, Token);
    }

    /// <summary>Writes a blob through the store, in the scope of the tenant; the path must be free.</summary>
    public static async Task WriteAsync(AnchorWorld world, TenantId tenant, Func<IAnchorBlobStore, string> path, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(path);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IAnchorBlobStore>();
        (await store.WriteOnceAsync(path(store), content, Token)).Created.ShouldBeTrue();
    }

    /// <summary>The path of a blob of the tenant, as the store gives it.</summary>
    public static async Task<string> PathAsync(AnchorWorld world, TenantId tenant, Func<IAnchorBlobStore, string> path)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(path);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        return path(scope.ServiceProvider.GetRequiredService<IAnchorBlobStore>());
    }

    /// <summary>The rows of <c>integ.DailyAnchor</c> and <c>integ.DailyMerkleRoot</c> of the tenant, by day and employer.</summary>
    public static async Task<(List<DailyAnchor> Anchors, List<DailyMerkleRoot> Roots)> IndexAsync(AnchorWorld world, TenantId tenant)
    {
        ArgumentNullException.ThrowIfNull(world);
        using var tenantScope = TenantScope.Begin(tenant);
        await using var scope = world.Database.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IntegrityDbContext>();
        var anchors = await context.DailyAnchors.AsNoTracking().OrderBy(static row => row.AnchorDate).ToListAsync(Token);
        var roots = (await context.DailyMerkleRoots.AsNoTracking().ToListAsync(Token))
            .OrderBy(static root => root.AnchorDate)
            .ThenBy(static root => root.EmployerId.ToString("D"), StringComparer.Ordinal)
            .ToList();
        return (anchors, roots);
    }

    /// <summary>The payloads of the events of a type of a tenant in the outbox. The outbox has no row-level security (05 §3.4), so the query filters by tenant.</summary>
    public static async Task<List<string>> EventsAsync(AnchorWorld world, TenantId tenant, string type = "DailyAnchorCreatedV1")
    {
        ArgumentNullException.ThrowIfNull(world);
        await using var connection = new SqlConnection(world.Database.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            SELECT PayloadJson FROM outbox.OutboxMessage WHERE Type = @type AND TenantId = @tenant ORDER BY OccurredAtUtc, MessageId;
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@type", type);
        var payloads = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Token);
        while (await reader.ReadAsync(Token))
        {
            payloads.Add(reader.GetString(0));
        }

        return payloads;
    }

    /// <summary>Moves the head of the audit log of a tenant (06 ENT-AuditChainHead), as the owner of the database through row-level security.</summary>
    public static async Task AddAuditHeadAsync(string connectionString, TenantId tenant, long seq, byte[] entryHash)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Token);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenant, @read_only = 1;
            IF EXISTS (SELECT 1 FROM integ.AuditChainHead WHERE TenantId = @tenant)
                UPDATE integ.AuditChainHead SET LastSeq = @seq, LastEntryHash = @hash, UpdatedAtUtc = SYSUTCDATETIME() WHERE TenantId = @tenant;
            ELSE
                INSERT INTO integ.AuditChainHead (TenantId, LastSeq, LastEntryHash, UpdatedAtUtc) VALUES (@tenant, @seq, @hash, SYSUTCDATETIME());
            """;
        command.Parameters.AddWithValue("@tenant", tenant.Value);
        command.Parameters.AddWithValue("@seq", seq);
        command.Parameters.AddWithValue("@hash", entryHash);
        await command.ExecuteNonQueryAsync(Token);
    }

    /// <summary>The bytes of the blob at a path of the store.</summary>
    public static async Task<byte[]> ContentAsync(BlobContainerClient container, string path)
    {
        ArgumentNullException.ThrowIfNull(container);
        return (await container.GetBlobClient(AnchorBlobPaths.BlobName(path)).DownloadContentAsync(Token)).Value.Content.ToArray();
    }

    /// <summary>The names of the blobs of the container.</summary>
    public static async Task<List<string>> BlobsAsync(BlobContainerClient container)
    {
        ArgumentNullException.ThrowIfNull(container);
        List<string> names = [];
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions(), Token))
        {
            names.Add(blob.Name);
        }

        return names;
    }

    public static byte[] Gunzip(byte[] content)
    {
        using var source = new MemoryStream(content);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var target = new MemoryStream();
        gzip.CopyTo(target);
        return target.ToArray();
    }

    public static byte[] Gzip(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        using var target = new MemoryStream();
        using (var gzip = new GZipStream(target, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(content);
        }

        return target.ToArray();
    }

    /// <summary>A unit of work of a worker that dies before its transaction (06 §10.3).</summary>
    internal sealed class DeadUnitOfWork : IUnitOfWork
    {
        public Task<Result<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> action, CancellationToken cancellationToken) =>
            throw new IOException("The worker died before the transaction.");
    }

    /// <summary>The tenants in operation, as the test says.</summary>
    /// <summary>
    /// A unit of work that holds its run until the other run reaches its transaction too, so that both have read the day before either writes: as not
    /// indexed, with the blobs written or adopted, in the anchor; as <c>Pending</c>, and verified, in the verification.
    /// </summary>
    internal sealed class BarrierUnitOfWork(IUnitOfWork inner, Barrier barrier) : IUnitOfWork
    {
        public Task<Result<T>> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<Result<T>>> action, CancellationToken cancellationToken)
        {
            barrier.SignalAndWait(TimeSpan.FromSeconds(30), cancellationToken).ShouldBeTrue("the other run never reached its transaction");
            return inner.ExecuteInTransactionAsync(action, cancellationToken);
        }
    }

    /// <summary>A store that stops its run before it writes the document <c>anchor.json</c>, until the test releases it.</summary>
    internal sealed class GatedAnchorStore(IAnchorBlobStore inner, TaskCompletionSource reached, Task release) : IAnchorBlobStore
    {
        public string AnchorPath(DateOnly day) => inner.AnchorPath(day);

        public string LeavesPath(DateOnly day, Guid employerId) => inner.LeavesPath(day, employerId);

        public async Task<AnchorBlobWrite> WriteOnceAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        {
            if (path.EndsWith("/anchor.json", StringComparison.Ordinal))
            {
                reached.TrySetResult();
                await release.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }

            return await inner.WriteOnceAsync(path, content, cancellationToken);
        }

        public Task<AnchorBlob?> ReadAsync(string path, CancellationToken cancellationToken) => inner.ReadAsync(path, cancellationToken);

        public Task<DateOnly?> FirstAnchorDayAsync(CancellationToken cancellationToken) => inner.FirstAnchorDayAsync(cancellationToken);
    }

    internal sealed class Tenants(IReadOnlyList<TenantId> tenants) : ILedgerTenants
    {
        public Task<IReadOnlyList<TenantId>> ListAsync(CancellationToken cancellationToken) => Task.FromResult(tenants);
    }

    /// <summary>A scope that reaches no one.</summary>
    internal sealed class NoOneInScope : IEmployeeScopeFilter
    {
        public Expression<Func<EmployeeId, bool>> InScope(EmployeeScope scope) => static employee => false;

        public ValueTask<bool> ContainsAsync(EmployeeScope scope, EmployeeId employee, CancellationToken cancellationToken) => ValueTask.FromResult(false);

        public ValueTask<IReadOnlyList<EmployeeId>> EmployeesAsync(EmployeeScope scope, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<EmployeeId>>([]);
    }

    /// <summary>A client of Hangfire that only records what it is asked to enqueue.</summary>
    internal sealed class RecordingClient : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Created { get; } = [];

        public string Create(Job job, IState state)
        {
            Created.Add((job, state));
            return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }

    /// <summary>The messages logged while a test runs, with their level.</summary>
    internal sealed class CapturedLogs : ILoggerProvider
    {
        private readonly List<(LogLevel Level, string Message)> _logs = [];

        public IReadOnlyList<(LogLevel Level, string Message)> Snapshot()
        {
            lock (_logs)
            {
                return [.. _logs];
            }
        }

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private void Add(LogLevel level, string message)
        {
            lock (_logs)
            {
                _logs.Add((level, message));
            }
        }

        private sealed class Logger(CapturedLogs logs) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                logs.Add(logLevel, formatter(state, exception));
        }
    }
}
