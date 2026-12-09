using System.Security.Cryptography;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The store of the files of the exports over a real Blob service (Azurite, 05 §11.4, §13.5; BLK-F1-029 part 29g-2): a file is in the container only once
/// committed, with every byte written, in blocks, and its type; an upload abandoned half-way leaves nothing; a blob is never overwritten; a committed file
/// reads back from its first byte (its download, part 29i-2); and every path is <c>{tenantId}/{exportJobId}/{uuid}</c> of the tenant of the scope, refused
/// otherwise before any request (05 §4.5 (6), TST-052). Each test has its own container.
/// </summary>
public sealed class ExportBlobStoreTests(TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private const string Csv = "text/csv; charset=utf-8";

    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199a000-0000-7000-8000-00000000000a"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199b000-0000-7000-8000-00000000000b"));

    private static readonly Guid Export = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_committed_file_is_in_the_container_at_its_path_with_every_byte_in_blocks_and_its_type()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobExportStore(container, new FixedTenant(Tenant), blockSize: 7);
        var content = Enumerable.Range(0, 100).Select(static index => (byte)(index % 251)).ToArray();
        var path = store.NewPath(Export);

        await using (var upload = store.Start(path, Csv))
        {
            // Sync and async writes of every size: shorter than a block, across blocks, and exactly a block.
            upload.Content.Write(content, 0, 3);
            await upload.Content.WriteAsync(content.AsMemory(3, 20), Token);
            upload.Content.Write(content.AsSpan(23, 7));
            await upload.Content.FlushAsync(Token);
            (await BlobsAsync(container)).ShouldBeEmpty("a flush makes nothing visible");
            await upload.Content.WriteAsync(content.AsMemory(30), Token);
            upload.Content.Position.ShouldBe(100);
            await upload.CommitAsync(Token);

            Should.Throw<InvalidOperationException>(() => upload.Content.WriteByte(0)).Message.ShouldContain("committed");
            (await Should.ThrowAsync<InvalidOperationException>(() => upload.CommitAsync(Token))).Message.ShouldContain("committed");
        }

        (await BlobsAsync(container)).ShouldBe([path]);
        var blob = container.GetBlobClient(path);
        var download = (await blob.DownloadContentAsync(Token)).Value;
        download.Content.ToArray().ShouldBe(content);
        SHA256.HashData(download.Content.ToArray()).ShouldBe(SHA256.HashData(content));
        download.Details.ContentType.ShouldBe(Csv);
        download.Details.Metadata.ShouldBeEmpty("no personal data in the name nor in metadata (05 §13.5)");
        (await container.GetBlockBlobClient(path).GetBlockListAsync(cancellationToken: Token)).Value.CommittedBlocks.Count().ShouldBe(15, "100 bytes in blocks of 7");
    }

    [Fact]
    public async Task An_upload_disposed_before_its_commit_leaves_nothing_in_the_container()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobExportStore(container, new FixedTenant(Tenant), blockSize: 4);
        var path = store.NewPath(Export);

        await using (var upload = store.Start(path, Csv))
        {
            // What a CSV writer leaves when a read fails half-way: some blocks staged and the rest flushed.
            await upload.Content.WriteAsync(new byte[10], Token);
            await upload.Content.FlushAsync(Token);
        }

        (await BlobsAsync(container)).ShouldBeEmpty("blocks that were never committed are not a blob");
        (await container.GetBlobClient(path).ExistsAsync(Token)).Value.ShouldBeFalse();

        await using (var empty = store.Start(store.NewPath(Export), Csv))
        {
        }

        (await BlobsAsync(container)).ShouldBeEmpty("nor is an upload never written");
    }

    [Fact]
    public async Task A_committed_file_is_never_overwritten_and_deleting_it_twice_finds_it_once()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobExportStore(container, new FixedTenant(Tenant));
        var path = store.NewPath(Export);
        await CommitAsync(store, path, [1, 2, 3]);

        await using (var again = store.Start(path, Csv))
        {
            await again.Content.WriteAsync(new byte[] { 9 }, Token);
            var refused = await Should.ThrowAsync<RequestFailedException>(() => again.CommitAsync(Token));
            refused.Status.ShouldBeOneOf(409, 412);
        }

        (await container.GetBlobClient(path).DownloadContentAsync(Token)).Value.Content.ToArray().ShouldBe(new byte[] { 1, 2, 3 }, "the first file stays as it was");
        (await store.DeleteAsync(path, Token)).ShouldBeTrue();
        (await store.DeleteAsync(path, Token)).ShouldBeFalse();
        (await BlobsAsync(container)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TST_052_a_committed_file_reads_back_from_its_first_byte_a_missing_one_is_null_and_one_of_another_tenant_is_refused()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobExportStore(container, new FixedTenant(Tenant), blockSize: 5);
        var content = Enumerable.Range(0, 64).Select(static index => (byte)(255 - index)).ToArray();
        var path = store.NewPath(Export);
        await CommitAsync(store, path, content);

        await using (var read = await store.OpenReadAsync(path, Token))
        {
            using var copy = new MemoryStream();
            await read.ShouldNotBeNull().CopyToAsync(copy, Token);
            copy.ToArray().ShouldBe(content);
        }

        (await store.OpenReadAsync(store.NewPath(Export), Token)).ShouldBeNull("a file that is not in the container, as one the lifecycle already removed");

        // The other tenant's file is never read through this scope, even with its exact path: refused before any request (05 §4.5 (6)).
        var otherStore = new BlobExportStore(container, new FixedTenant(OtherTenant));
        var other = otherStore.NewPath(Export);
        await CommitAsync(otherStore, other, [7]);
        await Should.ThrowAsync<ArgumentException>(() => store.OpenReadAsync(other, Token));
        await Should.ThrowAsync<ArgumentException>(() => store.OpenReadAsync(path.ToUpperInvariant(), Token));
        await Should.ThrowAsync<InvalidOperationException>(() => new BlobExportStore(container, new FixedTenant(null)).OpenReadAsync(path, Token));
    }

    [Fact]
    public async Task A_path_is_of_an_export_of_the_tenant_of_the_scope_in_lower_case_and_random_and_anything_else_is_refused_before_any_request()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobExportStore(container, new FixedTenant(Tenant));

        var path = store.NewPath(Export);
        path.ShouldStartWith($"{Tenant.Value:D}/{Export:D}/");
        path.ShouldBe(path.ToLowerInvariant());
        Guid.TryParseExact(path.Split('/')[2], "D", out _).ShouldBeTrue();
        store.NewPath(Export).ShouldNotBe(path, "a new UUID for every file, never guessable (05 §4.5 (3))");
        Should.Throw<ArgumentException>(() => store.NewPath(Guid.Empty));

        var other = new BlobExportStore(container, new FixedTenant(OtherTenant)).NewPath(Export);
        foreach (var refused in new[]
        {
            other,
            path.ToUpperInvariant(),
            path + "/x",
            $"{Tenant.Value:D}/{Export:D}",
            $"{Tenant.Value:D}/{Export:D}/../{Guid.NewGuid():D}",
            $"{Tenant.Value:D}/{Export:D}/jornadas.csv",
            $"{Tenant.Value:D}/{Guid.Empty:D}/{Guid.NewGuid():D}",
            $"{Tenant.Value:N}/{Export:D}/{Guid.NewGuid():D}",
            "/" + path,
            string.Empty,
        })
        {
            Should.Throw<ArgumentException>(() => store.Start(refused, Csv), refused);
            await Should.ThrowAsync<ArgumentException>(() => store.DeleteAsync(refused, Token), refused);
        }

        await CommitAsync(new BlobExportStore(container, new FixedTenant(OtherTenant)), other, [7]);
        (await BlobsAsync(container)).ShouldBe([other], "control: the other tenant writes under its own prefix, and its file stays");

        var outside = new BlobExportStore(container, new FixedTenant(null));
        Should.Throw<InvalidOperationException>(() => outside.NewPath(Export));
        Should.Throw<InvalidOperationException>(() => outside.Start(path, Csv));
    }

    private static async Task CommitAsync(BlobExportStore store, string path, byte[] content)
    {
        await using var upload = store.Start(path, Csv);
        await upload.Content.WriteAsync(content, Token);
        await upload.CommitAsync(Token);
    }

    private static async Task<List<string>> BlobsAsync(BlobContainerClient container)
    {
        List<string> names = [];
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions(), Token))
        {
            names.Add(blob.Name);
        }

        return names;
    }

    private sealed class FixedTenant(TenantId? tenant) : ITenantContext
    {
        public TenantId? TenantId => tenant;
    }
}
