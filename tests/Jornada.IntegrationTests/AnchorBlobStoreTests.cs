using System.Security.Cryptography;
using System.Text;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace Jornada.IntegrationTests;

/// <summary>
/// The store of the daily anchors over a real Blob service (Azurite, 05 §5.6, ADR-003; BLK-F1-015 part 15c): a blob is written once with
/// <c>If-None-Match: *</c>, and a second write of the same path (the retry of 06 §10.3) leaves the first and returns it, with its ETag, for the caller to
/// compare; it reads back with its ETag and its version; and every path is <c>anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/…</c> of the tenant of the scope,
/// refused otherwise before any request (05 §4.5 (6)). The immutability policy of the real account (TST-043 with the WORM account) runs in staging, part
/// 15g. Each test has its own container.
/// </summary>
public sealed class AnchorBlobStoreTests(TzdbBlobStoreTests.Azurite azurite) : IClassFixture<TzdbBlobStoreTests.Azurite>
{
    private static readonly TenantId Tenant = TenantId.From(Guid.Parse("0199a000-0000-7000-8000-00000000000a"));

    private static readonly TenantId OtherTenant = TenantId.From(Guid.Parse("0199b000-0000-7000-8000-00000000000b"));

    private static readonly Guid Employer = Guid.Parse("0199c000-0000-7000-8000-0000000000e1");

    private static readonly Guid OtherEmployer = Guid.Parse("0199c000-0000-7000-8000-0000000000e2");

    private static readonly DateOnly Day = new(2027, 1, 5);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void ADR_IMP_009_the_paths_are_those_of_05_5_6_in_lower_case_with_the_lengths_the_rows_check()
    {
        var store = new BlobAnchorStore(new BlobContainerClient(new Uri("https://stjornadaanchordev.blob.core.windows.net/anchors")), new FixedTenant(Tenant));

        store.AnchorPath(Day).ShouldBe("anchors/v1/0199a000-0000-7000-8000-00000000000a/2027/01/05/anchor.json");
        store.LeavesPath(Day, Employer).ShouldBe("anchors/v1/0199a000-0000-7000-8000-00000000000a/2027/01/05/leaves/0199c000-0000-7000-8000-0000000000e1.jsonl.gz");
        store.AnchorPath(new DateOnly(2027, 12, 31)).ShouldContain("/2027/12/31/");

        // The same lengths that CK_DailyAnchor_BlobPath and CK_DailyMerkleRoot_LeavesBlobPath require (part 15b).
        store.AnchorPath(Day).Length.ShouldBe(70);
        store.LeavesPath(Day, Employer).Length.ShouldBe(111);
        Should.Throw<ArgumentException>(() => store.LeavesPath(Day, Guid.Empty));

        var outside = new BlobAnchorStore(new BlobContainerClient(new Uri("https://stjornadaanchordev.blob.core.windows.net/anchors")), new FixedTenant(null));
        Should.Throw<InvalidOperationException>(() => outside.AnchorPath(Day));
        Should.Throw<InvalidOperationException>(() => outside.LeavesPath(Day, Employer));
    }

    [Fact]
    public async Task A_written_blob_is_in_the_container_without_the_first_segment_with_its_type_and_reads_back_with_its_etag_and_version()
    {
        var requests = new RequestRecorder();
        var options = new BlobClientOptions();
        options.AddPolicy(requests, HttpPipelinePosition.PerRetry);
        var container = await azurite.NewContainerAsync(options);
        var store = new BlobAnchorStore(container, new FixedTenant(Tenant));
        var anchor = Encoding.UTF8.GetBytes("""{"v":1}""");
        var leaves = new byte[] { 0x1f, 0x8b, 8, 0, 0, 0, 0, 0, 0, 3, 1, 2, 3 };

        var written = await store.WriteOnceAsync(store.AnchorPath(Day), anchor, Token);
        var writtenLeaves = await store.WriteOnceAsync(store.LeavesPath(Day, Employer), leaves, Token);

        written.Created.ShouldBeTrue();
        writtenLeaves.Created.ShouldBeTrue();
        written.Blob.Content.ToArray().ShouldBe(anchor);
        (await BlobsAsync(container)).ShouldBe(
        [
            "v1/0199a000-0000-7000-8000-00000000000a/2027/01/05/anchor.json",
            "v1/0199a000-0000-7000-8000-00000000000a/2027/01/05/leaves/0199c000-0000-7000-8000-0000000000e1.jsonl.gz",
        ]);

        var properties = (await container.GetBlobClient("v1/0199a000-0000-7000-8000-00000000000a/2027/01/05/anchor.json").GetPropertiesAsync(cancellationToken: Token)).Value;
        properties.ContentType.ShouldBe("application/json");
#pragma warning disable CA5351 // Not a security hash: the Content-MD5 the service checks against the bytes it receives (the anchor is SHA-256).
        // The service computes and keeps an MD5 even without the header, so only the request tells that the store sent it for the service to check: a byte
        // changed on the way is refused (400 Md5Mismatch) and never anchored.
        requests.Snapshot()
            .Where(static request => request.Method == "PUT" && request.Path.EndsWith("/anchor.json", StringComparison.Ordinal))
            .ShouldHaveSingleItem()
            .ContentMd5.ShouldBe(Convert.ToBase64String(MD5.HashData(anchor)), "the store sends Content-MD5 (TransferValidation)");
        requests.Snapshot()
            .Where(static request => request.Method == "PUT" && request.Path.EndsWith(".jsonl.gz", StringComparison.Ordinal))
            .ShouldHaveSingleItem()
            .ContentMd5.ShouldBe(Convert.ToBase64String(MD5.HashData(leaves)), "the leaves file too");
        properties.ContentHash.ShouldBe(MD5.HashData(anchor), "the MD5 the service kept");
#pragma warning restore CA5351
        properties.Metadata.ShouldBeEmpty("no personal data in metadata (05 §13.5)");
        written.Blob.ETag.ShouldBe(properties.ETag.ToString());
        written.Blob.ETag.Length.ShouldBeInRange(1, 64, "integ.DailyAnchor.BlobETag is varchar(64)");
        written.Blob.VersionId.ShouldBe(properties.VersionId);
        (await container.GetBlobClient("v1/0199a000-0000-7000-8000-00000000000a/2027/01/05/leaves/0199c000-0000-7000-8000-0000000000e1.jsonl.gz")
            .GetPropertiesAsync(cancellationToken: Token)).Value.ContentType.ShouldBe("application/gzip");

        var read = (await store.ReadAsync(store.AnchorPath(Day), Token)).ShouldNotBeNull();
        read.Content.ToArray().ShouldBe(anchor);
        read.ETag.ShouldBe(written.Blob.ETag);
        read.VersionId.ShouldBe(written.Blob.VersionId);
        (await store.ReadAsync(store.LeavesPath(Day, Employer), Token)).ShouldNotBeNull().Content.ToArray().ShouldBe(leaves);

        (await store.ReadAsync(store.AnchorPath(Day.AddDays(1)), Token)).ShouldBeNull("the anchor of a day never written");
        (await store.ReadAsync(store.LeavesPath(Day, OtherEmployer), Token)).ShouldBeNull("nor the leaves of an employer without entries that day");
    }

    [Fact]
    public async Task TST_107_a_second_write_of_the_same_path_never_overwrites_and_returns_the_blob_that_was_there()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobAnchorStore(container, new FixedTenant(Tenant));
        var path = store.AnchorPath(Day);
        var first = await store.WriteOnceAsync(path, "first"u8.ToArray(), Token);

        // The retry of the same day with the same bytes (the worker died after the blob and before its rows, 06 §10.3): the blob stays and is returned.
        var same = await store.WriteOnceAsync(path, "first"u8.ToArray(), Token);
        same.Created.ShouldBeFalse();
        same.Blob.Content.ToArray().ShouldBe("first"u8.ToArray());
        same.Blob.ETag.ShouldBe(first.Blob.ETag, "the same blob, not a new write");

        // Other bytes for the same day: a discrepancy for the caller, never an overwrite.
        var other = await store.WriteOnceAsync(path, "second"u8.ToArray(), Token);
        other.Created.ShouldBeFalse();
        SHA256.HashData(other.Blob.Content.Span).ShouldBe(SHA256.HashData("first"u8), "what the caller compares with its own SHA-256");
        other.Blob.ETag.ShouldBe(first.Blob.ETag);
        (await store.ReadAsync(path, Token)).ShouldNotBeNull().Content.ToArray().ShouldBe("first"u8.ToArray());
        (await BlobsAsync(container)).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_first_anchor_day_of_the_tenant_is_its_earliest_document_whatever_the_leaves_and_the_other_tenants_hold()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobAnchorStore(container, new FixedTenant(Tenant));
        var otherStore = new BlobAnchorStore(container, new FixedTenant(OtherTenant));
        (await store.FirstAnchorDayAsync(Token)).ShouldBeNull("no document yet");

        // Leaves of an earlier day without its document, a document of the other tenant earlier still, and the documents of this tenant across a month and
        // a year, written out of order.
        (await store.WriteOnceAsync(store.LeavesPath(Day.AddDays(-3), Employer), "x"u8.ToArray(), Token)).Created.ShouldBeTrue();
        (await otherStore.WriteOnceAsync(otherStore.AnchorPath(Day.AddDays(-10)), "x"u8.ToArray(), Token)).Created.ShouldBeTrue();
        (await store.FirstAnchorDayAsync(Token)).ShouldBeNull("leaves are not a document, and the other tenant is not this one");

        foreach (var day in new[] { new DateOnly(2027, 2, 1), new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 10) })
        {
            (await store.WriteOnceAsync(store.AnchorPath(day), "x"u8.ToArray(), Token)).Created.ShouldBeTrue();
        }

        (await store.FirstAnchorDayAsync(Token)).ShouldBe(new DateOnly(2026, 12, 31));
        (await otherStore.FirstAnchorDayAsync(Token)).ShouldBe(Day.AddDays(-10));
        await Should.ThrowAsync<InvalidOperationException>(() => new BlobAnchorStore(container, new FixedTenant(null)).FirstAnchorDayAsync(Token));
    }

    [Fact]
    public async Task Two_writes_of_the_same_path_at_once_leave_one_blob_and_both_return_it()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobAnchorStore(container, new FixedTenant(Tenant));
        var path = store.LeavesPath(Day, Employer);

        var writes = await Task.WhenAll(Enumerable.Range(0, 8).Select(index => store.WriteOnceAsync(path, new byte[] { (byte)index, 1, 2, 3 }, Token)));

        writes.Count(static write => write.Created).ShouldBe(1, "If-None-Match: * lets exactly one in");
        var winner = writes.Single(static write => write.Created).Blob;
        writes.ShouldAllBe(write => write.Blob.Content.ToArray().SequenceEqual(winner.Content.ToArray()) && write.Blob.ETag == winner.ETag);
        (await store.ReadAsync(path, Token)).ShouldNotBeNull().Content.ToArray().ShouldBe(winner.Content.ToArray());
    }

    [Fact]
    public async Task A_blob_has_from_one_byte_to_the_most_the_store_accepts_written_or_read()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobAnchorStore(container, new FixedTenant(Tenant), maxSize: 8);

        (await store.WriteOnceAsync(store.AnchorPath(Day), new byte[8], Token)).Created.ShouldBeTrue();
        await Should.ThrowAsync<ArgumentException>(() => store.WriteOnceAsync(store.AnchorPath(Day.AddDays(1)), Array.Empty<byte>(), Token));
        await Should.ThrowAsync<ArgumentException>(() => store.WriteOnceAsync(store.AnchorPath(Day.AddDays(1)), new byte[9], Token));
        (await BlobsAsync(container)).ShouldHaveSingleItem("nothing reached the service");

        // A blob that is not one of ours, larger than the most: refused before it fills the memory of the worker.
        await container.GetBlobClient(AnchorBlobPaths.BlobName(store.AnchorPath(Day.AddDays(2)))).UploadAsync(BinaryData.FromBytes(new byte[9]), Token);
        await Should.ThrowAsync<InvalidDataException>(() => store.ReadAsync(store.AnchorPath(Day.AddDays(2)), Token));
        (await store.ReadAsync(store.AnchorPath(Day), Token)).ShouldNotBeNull().Content.Length.ShouldBe(8);
    }

    [Fact]
    public async Task A_path_of_another_tenant_or_in_any_other_form_is_refused_before_any_request()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobAnchorStore(container, new FixedTenant(Tenant));
        var otherStore = new BlobAnchorStore(container, new FixedTenant(OtherTenant));
        var anchor = store.AnchorPath(Day);
        var leaves = store.LeavesPath(Day, Employer);
        var otherAnchor = otherStore.AnchorPath(Day);
        (await otherStore.WriteOnceAsync(otherAnchor, new byte[] { 7 }, Token)).Created.ShouldBeTrue();

        var prefix = "anchors/v1/0199a000-0000-7000-8000-00000000000a";
        foreach (var refused in new[]
        {
            otherAnchor,
            otherStore.LeavesPath(Day, Employer),
            anchor.ToUpperInvariant(),
            AnchorBlobPaths.BlobName(anchor),
            "/" + anchor,
            anchor + "/x",
            anchor.Replace("/v1/", "/v2/", StringComparison.Ordinal),
            anchor.Replace("anchors/", "exports/", StringComparison.Ordinal),
            $"{prefix}/2027/02/30/anchor.json",
            $"{prefix}/2027/1/05/anchor.json",
            $"{prefix}/27/01/05/anchor.json",
            $"{prefix}/2027/01/05/anchor.JSON",
            $"{prefix}/2027/01/05/manifest.json",
            $"{prefix}/2027/01/05/../05/anchor.json",
            $"{prefix}/2027/01/05/leaves/{Employer:D}.jsonl",
            $"{prefix}/2027/01/05/leaves/{Employer:N}.jsonl.gz",
            $"{prefix}/2027/01/05/leaves/{Employer.ToString("D").ToUpperInvariant()}.jsonl.gz",
            $"{prefix}/2027/01/05/leaves/{Guid.Empty:D}.jsonl.gz",
            $"{prefix}/2027/01/05/nom151/{Employer:D}.jsonl.gz",
            $"{prefix}/2027/01/05/leaves/{Employer:D}.jsonl.gz/x",
            leaves.Replace("0199a000-0000-7000-8000-00000000000a", "0199a000000070008000-00000000000a", StringComparison.Ordinal),
            string.Empty,
        })
        {
            await Should.ThrowAsync<ArgumentException>(() => store.WriteOnceAsync(refused, new byte[] { 1 }, Token), refused);
            await Should.ThrowAsync<ArgumentException>(() => store.ReadAsync(refused, Token), refused);
        }

        (await BlobsAsync(container)).ShouldBe([AnchorBlobPaths.BlobName(otherAnchor)], "control: the other tenant's anchor is there, and nothing else was written");

        // The other tenant's anchor is never read through this scope, even with its exact path; and outside a tenant nothing is written nor read.
        var outside = new BlobAnchorStore(container, new FixedTenant(null));
        await Should.ThrowAsync<InvalidOperationException>(() => outside.WriteOnceAsync(anchor, new byte[] { 1 }, Token));
        await Should.ThrowAsync<InvalidOperationException>(() => outside.ReadAsync(otherAnchor, Token));
        (await otherStore.ReadAsync(otherAnchor, Token)).ShouldNotBeNull().Content.ToArray().ShouldBe(new byte[] { 7 });
    }

    [Fact]
    public void The_store_is_registered_only_with_the_https_URI_of_the_container_anchors()
    {
        new ServiceCollection().AddJornadaAnchorStore(new ConfigurationBuilder().Build()).ShouldBeEmpty("Development and the tests have no WORM account");

        using var services = new ServiceCollection()
            .AddScoped<ITenantContext>(static _ => new FixedTenant(Tenant))
            .AddJornadaAnchorStore(Configuration("https://stjornadaanchordev.blob.core.windows.net/anchors"))
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IAnchorBlobStore>().ShouldBeOfType<BlobAnchorStore>().AnchorPath(Day).ShouldStartWith("anchors/v1/");

        foreach (var refused in new[]
        {
            "https://stjornadaanchordev.blob.core.windows.net/exports",
            "https://stjornadaanchordev.blob.core.windows.net/Anchors",
            "https://stjornadaanchordev.blob.core.windows.net/anchors/v1",
            "https://stjornadaanchordev.blob.core.windows.net/anchors?sv=2025-01-01&sig=x",
            "http://stjornadaanchordev.blob.core.windows.net/anchors",
            "anchors",
        })
        {
            Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJornadaAnchorStore(Configuration(refused)), refused)
                .Message.ShouldContain("Anchors:ContainerUri");
        }
    }

    private static IConfiguration Configuration(string uri) =>
        new ConfigurationBuilder().AddInMemoryCollection([new(AnchorsServiceCollectionExtensions.ContainerUriKey, uri)]).Build();

    private static async Task<List<string>> BlobsAsync(BlobContainerClient container)
    {
        List<string> names = [];
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions(), Token))
        {
            names.Add(blob.Name);
        }

        return names;
    }

    // Records the method, the path and the Content-MD5 of every request the client sends, after the SDK has added its headers.
    private sealed class RequestRecorder : HttpPipelineSynchronousPolicy
    {
        private readonly List<(string Method, string Path, string? ContentMd5)> _requests = [];

        public IReadOnlyList<(string Method, string Path, string? ContentMd5)> Snapshot()
        {
            lock (_requests)
            {
                return [.. _requests];
            }
        }

        public override void OnSendingRequest(HttpMessage message)
        {
            message.Request.Headers.TryGetValue("Content-MD5", out var contentMd5);
            lock (_requests)
            {
                _requests.Add((message.Request.Method.ToString(), message.Request.Uri.Path, contentMd5));
            }
        }
    }

    private sealed class FixedTenant(TenantId? tenant) : ITenantContext
    {
        public TenantId? TenantId => tenant;
    }
}
