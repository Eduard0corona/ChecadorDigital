using System.Collections.Concurrent;
using System.Text;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Jornada.Application;
using Jornada.Infrastructure.Importing;
using Jornada.Infrastructure.Tenancy;
using Jornada.IntegrationTests.Support;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The one cleanup of the file of an import (<see cref="IImportBlobStore.DeleteAsync"/>; resolution of the owner 8067920878 on PR #533, review comments
/// 5055336302 and 5055351625) over Azurite, with the semantics of Delete Blob of Azure where the emulator differs: Azure does not reach a path that has
/// only uncommitted blocks (404, and the blocks stay up to 7 days), while Azurite deletes them. So the blocks are discarded with an empty list, the blob is
/// deleted, and the absence is verified with Get Block List; a blob that is there is never overwritten.
/// </summary>
public sealed class ImportBlobStoreTests
{
    private const int OneMiB = 1024 * 1024;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RF_ADM_007_the_cleanup_discards_the_uncommitted_blocks_that_delete_blob_does_not_reach_deletes_and_verifies()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var storage = new AzureDeleteSemantics();
        var container = await azurite.NewContainerAsync(Options(storage));
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        var store = new BlobImportStore(container, new AmbientTenant(), OneMiB);
        var path = store.NewPath();
        await AbandonAsync(store, path, 3 * OneMiB);
        (await UncommittedAsync(container, path)).ShouldBe(3, "an upload abandoned before its commit leaves its blocks in Storage");

        storage.Requests.Clear();
        await store.DeleteAsync(path, Token);

        storage.Requests.ToArray().ShouldBe(["PUT comp=blocklist If-None-Match:*", "DELETE", "GET comp=blocklist"], "discard, delete, verify: in that order");
        (await NamesAsync(container)).ShouldBeEmpty();
        (await UncommittedAsync(container, path)).ShouldBe(0);

        // Again (a retry, ImportMaintenanceJob): nothing there, nothing left.
        await store.DeleteAsync(path, Token);
        (await NamesAsync(container)).ShouldBeEmpty();
    }

    [Fact]
    public async Task RF_ADM_007_a_cleanup_whose_deletion_does_not_take_throws_and_a_blob_that_is_there_is_never_overwritten()
    {
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var storage = new AzureDeleteSemantics(deletes: false);
        var container = await azurite.NewContainerAsync(Options(storage));
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        var store = new BlobImportStore(container, new AmbientTenant(), OneMiB);

        // Uncommitted blocks only: the discard leaves an empty placeholder that the deletion does not take: the verification sees it and throws.
        var abandoned = store.NewPath();
        await AbandonAsync(store, abandoned, 2 * OneMiB);
        await Should.ThrowAsync<InvalidOperationException>(() => store.DeleteAsync(abandoned, Token));
        (await NamesAsync(container)).ShouldContain(abandoned);

        // A committed blob (a commit that went through): the discard with If-None-Match: * does not overwrite it; it stays whole when the deletion fails.
        var committed = store.NewPath();
        await using (var upload = store.Start(committed))
        {
            await upload.Content.WriteAsync(Encoding.UTF8.GetBytes("numero,nombres\n1,Ana\n"), Token);
            await upload.CommitAsync(Token);
        }

        await Should.ThrowAsync<InvalidOperationException>(() => store.DeleteAsync(committed, Token));
        (await container.GetBlobClient(committed).DownloadContentAsync(Token)).Value.Content.ToString().ShouldBe("numero,nombres\n1,Ana\n");
    }

    [Fact]
    public async Task RF_ADM_007_a_read_answers_no_file_only_when_the_blob_is_not_found_and_a_missing_container_throws_so_the_attempt_is_retried()
    {
        // Review of #535 (5056803578): only BlobNotFound is "the file is missing" (the import fails with ImportFileMissing); ContainerNotFound, also a 404,
        // is a container missing or misconfigured, so it throws and the attempt falls and is retried, without failing an import whose file may be there.
        await using var azurite = new TzdbBlobStoreTests.Azurite();
        await azurite.InitializeAsync();
        var container = await azurite.NewContainerAsync();
        using var tenantScope = TenantScope.Begin(TestDatabase.TenantA);
        var store = new BlobImportStore(container, new AmbientTenant(), OneMiB);

        var committed = store.NewPath();
        await using (var upload = store.Start(committed))
        {
            await upload.Content.WriteAsync(Encoding.UTF8.GetBytes("numero,nombres\n1,Ana\n"), Token);
            await upload.CommitAsync(Token);
        }

        (await store.ReadAsync(committed, 1024, Token)).ShouldBe(Encoding.UTF8.GetBytes("numero,nombres\n1,Ana\n"));
        (await store.ReadAsync(store.NewPath(), 1024, Token)).ShouldBeNull("BlobNotFound: no file at that path");

        await container.DeleteAsync(cancellationToken: Token);
        var failure = await Should.ThrowAsync<Azure.RequestFailedException>(() => store.ReadAsync(committed, 1024, Token));
        failure.Status.ShouldBe(404);
        failure.ErrorCode.ShouldBe(BlobErrorCode.ContainerNotFound.ToString());
    }

    // Writes size bytes in blocks and disposes the upload without its commit, as a request that was refused or left.
    private static async Task AbandonAsync(BlobImportStore store, string path, int size)
    {
        await using var upload = store.Start(path);
        var bytes = new byte[size];
        bytes.AsSpan().Fill((byte)'e');
        await upload.Content.WriteAsync(bytes, Token);
        upload.SentAny.ShouldBeTrue();
        upload.InDoubt.ShouldBeFalse();
    }

    private static BlobClientOptions Options(HttpPipelinePolicy policy)
    {
        var options = new BlobClientOptions();
        options.AddPolicy(policy, HttpPipelinePosition.PerCall);
        return options;
    }

    private static async Task<List<string>> NamesAsync(BlobContainerClient container)
    {
        List<string> names = [];
        await foreach (var item in container.GetBlobsAsync(new GetBlobsOptions { States = BlobStates.Uncommitted }, Token))
        {
            names.Add(item.Name);
        }

        return names;
    }

    private static async Task<int> UncommittedAsync(BlobContainerClient container, string path)
    {
        try
        {
            return (await container.GetBlockBlobClient(path).GetBlockListAsync(BlockListTypes.Uncommitted, cancellationToken: Token)).Value.UncommittedBlocks.Count();
        }
        catch (Azure.RequestFailedException exception) when (exception.Status == 404)
        {
            return 0;
        }
    }

    private sealed class AmbientTenant : ITenantContext
    {
        public TenantId? TenantId => TenantScope.Current;
    }

    /// <summary>
    /// Delete Blob as Azure answers it: a path without a committed blob is not found (its uncommitted blocks stay), or every deletion fails to take when
    /// <c>deletes</c> is false. It records the requests (method, <c>comp</c> and <c>If-None-Match</c>).
    /// </summary>
    private sealed class AzureDeleteSemantics(bool deletes = true) : HttpPipelinePolicy
    {
        private readonly ConcurrentDictionary<string, bool> _committed = new();

        public ConcurrentQueue<string> Requests { get; } = new();

        public override void Process(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
        {
            var path = Before(message);
            ProcessNext(message, pipeline);
            After(message, path);
        }

        public override async ValueTask ProcessAsync(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
        {
            var path = Before(message);
            await ProcessNextAsync(message, pipeline);
            After(message, path);
        }

        private string Before(HttpMessage message)
        {
            var request = message.Request;
            var path = request.Uri.Path;
            var comp = request.Uri.Query.Split('&', '?').FirstOrDefault(static part => part.StartsWith("comp=", StringComparison.Ordinal));
            var condition = request.Headers.TryGetValue("If-None-Match", out var value) ? $"If-None-Match:{value}" : null;
            Requests.Enqueue(string.Join(' ', new[] { request.Method.Method, comp, condition }.Where(static part => part is not null)));
            if (request.Method == RequestMethod.Delete && (!deletes || !_committed.ContainsKey(path)))
            {
                // Sent to a path with nothing, the emulator answers what Azure answers here: 404 BlobNotFound, and nothing is deleted.
                request.Uri.Path = path + "-nothing";
            }

            return path;
        }

        private void After(HttpMessage message, string path)
        {
            if (message.Request.Method == RequestMethod.Put && message.Request.Uri.Query.Contains("comp=blocklist", StringComparison.Ordinal)
                && message.Response.Status == 201)
            {
                _committed[path] = true;
            }
        }
    }
}
