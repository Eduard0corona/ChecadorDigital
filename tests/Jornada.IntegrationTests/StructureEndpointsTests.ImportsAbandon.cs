using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Azure.Storage.Blobs;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.Modules.Compliance.Contracts.Retention;
using Jornada.Modules.Organization.Importing;
using Jornada.SharedKernel;
using Jornada.SharedKernel.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NodaTime;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The abandonment of an upload that did not end in its job (resolution of the owner 8067920878 on PR #533; review comments 5055336302, 5055339165 and
/// 5055351625): never a destructive cleanup on the local outcome of a remote commit that may or may not have been applied. The reservation is adjudicated
/// first (Streaming to Aborted under the lock, in a unit of work of its own); only a confirmed abort without a job cleans the file (the blocks discarded, the
/// blob deleted, and the absence verified with Get Block List), and only a verified cleanup with no call of the writer left without an answer is recorded.
/// Over Azurite, with wrappers where the emulator cannot fail on cue: the commit of SQL or of Storage applied and then without its answer, the abort without
/// its answer, a block without its answer, Storage or the legal holds failing.
/// </summary>
public abstract partial class StructureEndpointsTests
{
    private protected const int OneMiB = 1024 * 1024;
}

public sealed partial class StructureEndpointsImportsAbandonTests(SqlServerFixture fixture) : StructureEndpointsTests(fixture)
{
    [Fact]
    public async Task RF_ADM_007_a_completion_committed_in_sql_whose_answer_is_lost_keeps_its_job_its_file_and_its_answer()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        var store = new StoreScript();
        var dispatch = new DispatchScript();
        dispatch.Rules[typeof(CompleteImportUploadCommand)] = Fail.AfterSending;
        await using var api = await ApiServer.StartAsync(identity, services => UseScript(services, container, store, dispatch));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var key = Guid.NewGuid();

        var lost = await UploadAsync(hr, key, Body("Employees", ImportCsv));
        lost.Status.ShouldBe(HttpStatusCode.InternalServerError, lost.Text);

        // The transaction went through: the job is there in Uploaded, its reservation Completed, its file in the container, and nothing destructive ran.
        var job = await ImportScalarAsync(identity.Database, "SELECT LOWER(CONVERT(char(36), Id)) FROM org.ImportJob;");
        var path = await ImportScalarAsync(identity.Database, "SELECT BlobPath FROM org.ImportJob;");
        (await ImportScalarAsync(
                identity.Database,
                $"SELECT Status + '/' + CASE WHEN FileDeletedAtUtc IS NULL THEN 'kept' ELSE 'deleted' END FROM org.ImportUpload WHERE ImportJobId = '{job}';"))
            .ShouldBe("Completed/kept");
        store.Deletes.ShouldBe(0, "the file is the job's: no cleanup is even attempted");
        (await DeletionAuditsAsync(identity.Database, path!)).ShouldBe("0");
        (await BlobsAsync(container)).ShouldBe([path!]);
        (await BlocksAsync(container, path!)).ShouldBeGreaterThan(0);

        // The same key repeats the 202 with the same import; the file it read again to compare is cleaned, the job's stays.
        dispatch.Rules.Clear();
        var again = await UploadAsync(hr, key, Body("Employees", ImportCsv));
        again.Status.ShouldBe(HttpStatusCode.Accepted, again.Text);
        again.Replayed.ShouldBe("true");
        again.Location.ShouldBe($"/api/v1/imports/{job}");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportJob;")).ShouldBe("1");
        (await BlobsAsync(container)).ShouldBe([path!]);
        (await DeletionAuditsAsync(identity.Database, path!)).ShouldBe("0", "the reservation of the job never gets an ImportFileDeleted");
    }

    [Fact]
    public async Task RF_ADM_007_a_completion_that_never_reached_sql_is_aborted_and_its_file_cleaned_verified_and_recorded()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        var store = new StoreScript();
        var dispatch = new DispatchScript();
        dispatch.Rules[typeof(CompleteImportUploadCommand)] = Fail.BeforeSending;
        await using var api = await ApiServer.StartAsync(identity, services => UseScript(services, container, store, dispatch));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        var key = Guid.NewGuid();

        (await UploadAsync(hr, key, Body("Employees", Blocks()), chunked: true)).Status.ShouldBe(HttpStatusCode.InternalServerError);

        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportJob;")).ShouldBe("0");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload WHERE Status = 'Aborted' AND FileDeletedAtUtc IS NOT NULL;")).ShouldBe("1");
        store.Deletes.ShouldBe(1);
        (await BlobsAsync(container)).ShouldBeEmpty();
        (await LeftInStorageAsync(identity.Database, container)).ShouldBeEmpty();
        (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';")).ShouldBe("0", "the key is free");

        // The verified cleanup leaves exactly one ImportFileDeleted, of the reservation, in the transaction of its record: no SHA-256, nothing personal.
        var path = await LatestPathAsync(identity.Database);
        (await DeletionAuditsAsync(identity.Database, path)).ShouldBe("1");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportFileDeleted';")).ShouldBe("1");
        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM compl.AuditEntry WHERE Action = 'ImportFileDeleted' AND ScopeJson IS NULL AND ChangesJson IS NULL;"))
            .ShouldBe("1");
    }

    [Fact]
    public async Task RF_ADM_007_an_abort_without_its_answer_makes_no_destructive_call_and_keeps_the_reference_and_the_key()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        foreach (var (fail, status) in (IEnumerable<(Fail, string)>)[(Fail.BeforeSending, "Streaming"), (Fail.AfterSending, "Aborted")])
        {
            var store = new StoreScript();
            var dispatch = new DispatchScript();
            dispatch.Rules[typeof(AbortImportUploadCommand)] = fail;
            await using var api = await ApiServer.StartAsync(identity, services => UseScript(services, container, store, dispatch));
            using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
            var key = Guid.NewGuid();

            (await UploadAsync(hr, key, Body("VacationBalances", Blocks()), chunked: true)).Status.ShouldBe(HttpStatusCode.BadRequest);

            var path = await LatestPathAsync(identity.Database);
            (await ImportScalarAsync(
                    identity.Database,
                    $"SELECT Status + '/' + CASE WHEN FileDeletedAtUtc IS NULL THEN 'null' ELSE 'set' END FROM org.ImportUpload WHERE BlobPath = '{path}';"))
                .ShouldBe($"{status}/null", fail.ToString());
            store.Deletes.ShouldBe(0, fail.ToString());
            (await DeletionAuditsAsync(identity.Database, path)).ShouldBe("0", fail.ToString());
            (await BlocksAsync(container, path)).ShouldBeGreaterThan(0, "its blocks wait for ImportMaintenanceJob");
            (await ImportScalarAsync(identity.Database, $"SELECT COUNT(*) FROM api.IdempotencyRecord WHERE IdempotencyKey = '{key}';"))
                .ShouldBe("1", "the key is not released without an adjudicated abort: its lease ends it");
        }
    }

    [Fact]
    public async Task RF_ADM_007_a_call_to_storage_applied_without_its_answer_is_cleaned_but_its_deletion_is_never_recorded()
    {
        // The commit of the blob (or a block) reaches Storage and its answer is lost: it may still land after a verification, so the path is cleaned but the
        // deletion is left for ImportMaintenanceJob; a cleanup that fails leaves the file and the reference.
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        foreach (var (script, body, cleaned) in (IEnumerable<(StoreScript, byte[], bool)>)[
            (new StoreScript { CommitLosesAnswer = true }, Body("Employees", ImportCsv), true),
            (new StoreScript { CommitLosesAnswer = true, DeleteFails = new IOException("Storage did not answer the cleanup.") }, Body("Employees", ImportCsv), false),
            (new StoreScript { StageLosesAnswer = true }, Body("Employees", Blocks()), true),
        ])
        {
            await using var api = await ApiServer.StartAsync(identity, services => UseScript(services, container, script));
            using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
            (await UploadAsync(hr, Guid.NewGuid(), body, chunked: true)).Status.ShouldNotBe(HttpStatusCode.Accepted);

            var path = await LatestPathAsync(identity.Database);
            (await ImportScalarAsync(
                    identity.Database,
                    $"SELECT Status + '/' + CASE WHEN FileDeletedAtUtc IS NULL THEN 'null' ELSE 'set' END FROM org.ImportUpload WHERE BlobPath = '{path}';"))
                .ShouldBe("Aborted/null");
            script.Deletes.ShouldBe(1);
            (await DeletionAuditsAsync(identity.Database, path)).ShouldBe("0", "no record, no ImportFileDeleted");
            if (cleaned)
            {
                (await BlocksAsync(container, path)).ShouldBe(0);
                (await BlobsAsync(container)).ShouldNotContain(path);
            }
            else
            {
                (await BlobsAsync(container)).ShouldContain(path, "the cleanup failed: the file and its reference stay");
            }

            (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportJob;")).ShouldBe("0");
        }
    }

    [Fact]
    public async Task RF_ADM_007_a_lost_lease_or_a_client_that_leaves_after_a_block_with_content_leaves_nothing_behind()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);

        // The lease of the reservation ends while the file is read, after its first block: the renewal fails, 409, and the abort cleans what was staged.
        var store = new StoreScript
        {
            AfterFirstBlock = async () =>
            {
                await ImportSqlAsync(
                    identity.Database,
                    "UPDATE org.ImportUpload SET LeaseUntilUtc = DATEADD(second, -1, SYSUTCDATETIME()), StartedAtUtc = DATEADD(minute, -5, SYSUTCDATETIME()) "
                    + "WHERE Status = 'Streaming';");
                await Task.Delay(TimeSpan.FromSeconds(3), Token);
            },
        };
        await using (var api = await ApiServer.StartAsync(identity, services =>
        {
            UseScript(services, container, store);
            services.PostConfigure<ImportUploadLimits>(static limits => limits.LeaseSeconds = 10);
        }))
        {
            using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
            var lost = await UploadAsync(hr, Guid.NewGuid(), Body("Employees", Blocks()), chunked: true);
            lost.Status.ShouldBe(HttpStatusCode.Conflict, lost.Text);
        }

        // The client leaves after 2.5 MiB (two blocks staged): the reading breaks, and the abort cleans them.
        await using (var api = await ApiServer.StartAsync(identity, services => UseScript(services, container, new StoreScript())))
        {
            using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
            var content = new StreamContent(new ForwardOnlyStream(Body("Employees", Blocks()), failAfter: (5 * OneMiB) / 2));
            content.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={Boundary}");
            using var request = new HttpRequestMessage(HttpMethod.Post, Imports) { Content = content };
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            try
            {
                using var response = await hr.SendAsync(request, Token);
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException)
            {
                // The client that left sees its own failure, or the answer of the server: either way the server ends the request.
            }

            await UntilAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload WHERE Status = 'Aborted' AND FileDeletedAtUtc IS NOT NULL;", "2");
        }

        (await ImportScalarAsync(identity.Database, "SELECT COUNT(*) FROM org.ImportUpload WHERE Status <> 'Aborted' OR FileDeletedAtUtc IS NULL;")).ShouldBe("0");
        (await BlobsAsync(container)).ShouldBeEmpty();
        (await LeftInStorageAsync(identity.Database, container)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_ADM_007_storage_or_the_legal_holds_failing_or_holding_leave_the_file_and_its_reference_without_a_false_record()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        foreach (var (script, holds, deletes, why) in (IEnumerable<(StoreScript, Func<bool>?, int, string)>)[
            (new StoreScript { DeleteFails = new IOException("Storage failed.") }, null, 1, "Storage fails"),
            (new StoreScript { DeleteFails = new TaskCanceledException("Storage did not answer in time.") }, null, 1, "Storage times out"),
            (new StoreScript(), static () => true, 0, "the tenant has a legal hold (D28)"),
            (new StoreScript(), static () => throw new TimeoutException("The holds could not be read."), 0, "the holds cannot be read (it fails closed)"),
        ])
        {
            await using var api = await ApiServer.StartAsync(identity, services => UseScript(services, container, script, holds: holds));
            using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
            (await UploadAsync(hr, Guid.NewGuid(), Body("VacationBalances", Blocks()), chunked: true)).Status.ShouldBe(HttpStatusCode.BadRequest, why);

            var path = await LatestPathAsync(identity.Database);
            (await ImportScalarAsync(
                    identity.Database,
                    $"SELECT Status + '/' + CASE WHEN FileDeletedAtUtc IS NULL THEN 'null' ELSE 'set' END FROM org.ImportUpload WHERE BlobPath = '{path}';"))
                .ShouldBe("Aborted/null", why);
            script.Deletes.ShouldBe(deletes, why);
            (await DeletionAuditsAsync(identity.Database, path)).ShouldBe("0", why);
            (await BlocksAsync(container, path)).ShouldBeGreaterThan(0, why);
        }
    }

    [Fact]
    public async Task RF_ADM_007_after_the_record_a_late_write_is_refused_and_a_second_cleanup_recreates_nothing()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        await using var identity = await IdentityServer.StartAsync(sql);
        var store = new StoreScript();
        await using var api = await ApiServer.StartAsync(identity, services => UseScript(services, container, store));
        using var hr = await PersonAsync(identity, api, Roles.HrGeneralist);
        (await UploadAsync(hr, Guid.NewGuid(), Body("VacationBalances", Blocks()), chunked: true)).Status.ShouldBe(HttpStatusCode.BadRequest);
        var path = await LatestPathAsync(identity.Database);
        var recorded = await ImportScalarAsync(identity.Database, $"SELECT CONVERT(varchar(30), FileDeletedAtUtc, 126) FROM org.ImportUpload WHERE BlobPath = '{path}';");
        recorded.ShouldNotBeNullOrEmpty();

        // The writer of the request is stopped: a block written to it after the record never reaches Storage.
        var upload = store.Uploads.Single();
        await Should.ThrowAsync<ObjectDisposedException>(async () => await upload.Content.WriteAsync(new byte[2 * OneMiB], Token));

        // A second cleanup (a retry, ImportMaintenanceJob) finds nothing and leaves nothing: the discard of a path with nothing does not recreate it.
        using (TenantScope.Begin(TestDatabase.TenantA))
        {
            var again = new BlobImportStore(container, new AmbientTenant(), OneMiB);
            await again.DeleteAsync(path, Token);
            await again.DeleteAsync(path, Token);
        }

        (await BlobsAsync(container)).ShouldBeEmpty();
        (await BlocksAsync(container, path)).ShouldBe(0);
        (await ImportScalarAsync(identity.Database, $"SELECT CONVERT(varchar(30), FileDeletedAtUtc, 126) FROM org.ImportUpload WHERE BlobPath = '{path}';"))
            .ShouldBe(recorded, "recorded once");
        (await DeletionAuditsAsync(identity.Database, path)).ShouldBe("1", "and audited once");
    }
}

public abstract partial class StructureEndpointsTests
{
    // A file of 3 MiB: three blocks of UseScript go to Storage before the end of the body.
    private protected static byte[] Blocks()
    {
        var file = new byte[3 * OneMiB];
        file.AsSpan().Fill((byte)'d');
        return file;
    }

    // The ImportFileDeleted entries of the reservation of the file at path.
    private protected static async Task<string?> DeletionAuditsAsync(TestDatabase database, string path) => await ImportScalarAsync(database, $"""
        SELECT COUNT(*) FROM compl.AuditEntry
        WHERE Action = 'ImportFileDeleted' AND EntityType = 'ImportUpload'
            AND EntityId = (SELECT LOWER(CONVERT(char(36), Id)) FROM org.ImportUpload WHERE BlobPath = '{path}');
        """);

    private protected static async Task<string> LatestPathAsync(TestDatabase database) =>
        (await ImportScalarAsync(database, "SELECT TOP (1) BlobPath FROM org.ImportUpload ORDER BY StartedAtUtc DESC;"))!;

    // The abort of a client that left ends after its answer: waits for it, at most 30 s.
    private protected static async Task UntilAsync(TestDatabase database, string query, string expected)
    {
        for (var attempt = 0; attempt < 60 && await ImportScalarAsync(database, query) != expected; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), Token);
        }

        (await ImportScalarAsync(database, query)).ShouldBe(expected, query);
    }

    // The store of the deployed API over the emulator (blocks of 1 MiB), with what a test breaks; the dispatcher and the legal holds too, when given.
    private protected static void UseScript(
        IServiceCollection services, BlobContainerClient container, StoreScript store, DispatchScript? dispatch = null, Func<bool>? holds = null)
    {
        TurnOn(services);
        services.Replace(ServiceDescriptor.Scoped<IImportBlobStore>(provider =>
            new ScriptedStore(new BlobImportStore(container, provider.GetRequiredService<ITenantContext>(), OneMiB), store)));
        if (dispatch is not null)
        {
            var original = services.Last(static descriptor => descriptor.ServiceType == typeof(IDispatcher)).ImplementationType!;
            services.Replace(ServiceDescriptor.Scoped<IDispatcher>(provider =>
                new ScriptedDispatcher((IDispatcher)ActivatorUtilities.CreateInstance(provider, original), dispatch)));
        }

        if (holds is not null)
        {
            services.Replace(ServiceDescriptor.Scoped<ILegalHoldQueries>(_ => new ScriptedHolds(holds)));
        }
    }

    private protected enum Fail
    {
        BeforeSending,
        AfterSending,
    }

    // Which commands fail, and how: before they are sent (nothing reached SQL) or after (committed, and the answer lost).
    private protected sealed class DispatchScript
    {
        public Dictionary<Type, Fail> Rules { get; } = [];
    }

    private protected sealed class ScriptedDispatcher(IDispatcher inner, DispatchScript script) : IDispatcher
    {
        public async Task<Result<TResult>> Send<TResult>(ICommand<TResult> command, CancellationToken cancellationToken)
        {
            var rule = script.Rules.TryGetValue(command.GetType(), out var fail) ? fail : (Fail?)null;
            if (rule == Fail.BeforeSending)
            {
                throw new IOException("The connection broke before the command reached SQL.");
            }

            var result = await inner.Send(command, cancellationToken);
            return rule == Fail.AfterSending ? throw new IOException("The answer of the commit was lost.") : result;
        }

        public Task<Result<TResult>> Query<TResult>(IQuery<TResult> query, CancellationToken cancellationToken) => inner.Query(query, cancellationToken);
    }

    private protected sealed class ScriptedHolds(Func<bool> answer) : ILegalHoldQueries
    {
        public ValueTask<LegalHoldVerdict> IsHeldAsync(
            TenantId tenant, PersonalDataSubject subject, DataCategory category, DateInterval? dataDays, CancellationToken cancellationToken) =>
            throw new NotSupportedException("An import asks at the level of the tenant.");

        public ValueTask<bool> HasAnyHoldAsync(TenantId tenant, CancellationToken cancellationToken) => ValueTask.FromResult(answer());
    }

    private protected sealed class AmbientTenant : ITenantContext
    {
        public TenantId? TenantId => TenantScope.Current;
    }

    // What a test breaks in the store: the commit or a block applied and then without its answer, the cleanup failing, a pause after the first block. It
    // counts the cleanups and keeps the uploads.
    private protected sealed class StoreScript
    {
        private int _deletes;

        public bool CommitLosesAnswer { get; init; }

        public bool StageLosesAnswer { get; init; }

        public Exception? DeleteFails { get; init; }

        public Func<Task>? AfterFirstBlock { get; init; }

        public int Deletes => _deletes;

        public ConcurrentQueue<IImportBlobUpload> Uploads { get; } = new();

        public void Deleted() => Interlocked.Increment(ref _deletes);
    }

    private protected sealed class ScriptedStore(IImportBlobStore inner, StoreScript script) : IImportBlobStore
    {
        public string NewPath() => inner.NewPath();

        public IImportBlobUpload Start(string path)
        {
            var upload = new Upload(inner.Start(path), script);
            script.Uploads.Enqueue(upload);
            return upload;
        }

        public Task<byte[]?> ReadAsync(string path, long maxBytes, CancellationToken cancellationToken) => inner.ReadAsync(path, maxBytes, cancellationToken);

        public Task DeleteAsync(string path, CancellationToken cancellationToken)
        {
            script.Deleted();
            return script.DeleteFails is { } failure ? Task.FromException(failure) : inner.DeleteAsync(path, cancellationToken);
        }

        private sealed class Upload : IImportBlobUpload
        {
            private readonly IImportBlobUpload _inner;
            private readonly StoreScript _script;

            public Upload(IImportBlobUpload inner, StoreScript script)
            {
                _inner = inner;
                _script = script;
                Content = new ScriptedContent(inner.Content, script, this);
            }

            public Stream Content { get; }

            public bool SentAny => _inner.SentAny;

            public bool InDoubt => Lost || _inner.InDoubt;

            public bool Lost { get; set; }

            public async Task CommitAsync(CancellationToken cancellationToken)
            {
                await _inner.CommitAsync(cancellationToken);
                if (_script.CommitLosesAnswer)
                {
                    Lost = true;
                    throw new IOException("The answer of the commit was lost.");
                }
            }

            public ValueTask DisposeAsync() => _inner.DisposeAsync();
        }

        private sealed class ScriptedContent(Stream inner, StoreScript script, Upload upload) : Stream
        {
            private long _written;

            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => inner.CanWrite;

            public override long Length => _written;

            public override long Position
            {
                get => _written;
                set => throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count) =>
                WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

            public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                var before = _written;
                _written += buffer.Length;
                await inner.WriteAsync(buffer, cancellationToken);
                if (before < OneMiB && _written >= OneMiB)
                {
                    if (script.StageLosesAnswer)
                    {
                        upload.Lost = true;
                        throw new IOException("The answer of the block was lost.");
                    }

                    if (script.AfterFirstBlock is { } pause)
                    {
                        await pause();
                    }
                }
            }

            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();
        }
    }
}
