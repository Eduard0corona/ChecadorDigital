extern alias Api;
using System.Net;
using System.Text.Json.Nodes;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Jornada.Application;
using Jornada.Infrastructure.Anchors;
using Jornada.Modules.Integrity.Anchors;
using Jornada.SharedKernel;
using Jornada.Verifier;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Shouldly;
using static Jornada.IntegrationTests.Support.AnchorWorld;

namespace Jornada.IntegrationTests;

/// <summary>
/// <c>PlatformAnchorJob</c> on a real Blob service (Azurite, ADR-003), each test with its own container: the folder of the platform in the container
/// <c>anchors</c> next to the folders of the tenants, written once; the anchors of the tenants as their own store wrote them; a second run of the day that
/// leaves the same bytes; a chain of several days that <c>jornada-verify</c> recomputes from the blobs; the proof of a tenant from the leaves file, which
/// verifies against its <c>anchor.json</c>; and <c>GET /anchors/platform/{date}</c> of the real API host serving the bytes of the blob. The immutability
/// policy of the real account runs in staging (BLK-F1-015 part 15g).
/// </summary>
public sealed partial class PlatformAnchorJobTests
{
    [Fact]
    public async Task The_store_of_the_platform_writes_once_in_its_own_folder_and_lists_its_days()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobPlatformAnchorStore(container);
        (await store.DaysAsync(Token)).ShouldBe(new PlatformAnchorDays(null, null));

        // The anchor of a tenant, by the store of its scope: the platform reads it, and it is not a day of the platform.
        var tenantStore = new BlobAnchorStore(container, new FixedTenant(TenantA));
        var anchor = AnchorOf(TenantA, Day, 1);
        (await tenantStore.WriteOnceAsync(tenantStore.AnchorPath(Day), anchor, Token)).Created.ShouldBeTrue();
        (await store.ReadTenantAnchorAsync(TenantA, Day, Token)).ShouldNotBeNull().Content.ToArray().ShouldBe(anchor);
        (await store.ReadTenantAnchorAsync(TenantB, Day, Token)).ShouldBeNull();
        (await store.DaysAsync(Token)).ShouldBe(new PlatformAnchorDays(null, null));

        var leaves = Gzip(PlatformAnchorV1.LeavesFile([PlatformLeafV1.Of(TenantA.Value, anchor)]));
        (await store.WriteLeavesOnceAsync(Day, leaves, Token)).Created.ShouldBeTrue();
        (await store.DaysAsync(Token)).ShouldBe(new PlatformAnchorDays(Day, null), "a leaves file without its document: a run that died");
        var document = DocumentOf(Day, PlatformAnchorV1.Genesis(), [PlatformLeafV1.Of(TenantA.Value, anchor)]);
        var written = await store.WriteDocumentOnceAsync(Day, document, Token);
        written.Created.ShouldBeTrue();
        (await store.WriteLeavesOnceAsync(Day.AddDays(1), LeavesGzip.Compress(PlatformAnchorV1.LeavesFile([])), Token)).Created.ShouldBeTrue();
        (await store.DaysAsync(Token)).ShouldBe(new PlatformAnchorDays(Day, Day));

        // Written once: a second write of the same day leaves the first one and returns it.
        var again = await store.WriteDocumentOnceAsync(Day, DocumentOf(Day, PlatformAnchorV1.Genesis(), []), Token);
        again.Created.ShouldBeFalse();
        again.Blob.Content.ToArray().ShouldBe(document);
        again.Blob.ETag.ShouldBe(written.Blob.ETag);
        (await store.ReadDocumentAsync(Day, Token)).ShouldNotBeNull().Content.ToArray().ShouldBe(document);
        (await store.ReadLeavesAsync(Day, Token)).ShouldNotBeNull().Content.ToArray().ShouldBe(leaves);
        (await store.ReadDocumentAsync(Day.AddDays(1), Token)).ShouldBeNull();

        (await BlobsAsync(container)).ShouldBe(
        [
            "v1/0199a000-0000-7000-8000-00000000000a/2027/01/14/anchor.json",
            "v1/platform/2027/01/14/leaves.jsonl.gz",
            "v1/platform/2027/01/14/platform.json",
            "v1/platform/2027/01/15/leaves.jsonl.gz",
        ]);
        (await container.GetBlobClient("v1/platform/2027/01/14/platform.json").GetPropertiesAsync(cancellationToken: Token)).Value.ContentType.ShouldBe("application/json");
        (await container.GetBlobClient("v1/platform/2027/01/14/leaves.jsonl.gz").GetPropertiesAsync(cancellationToken: Token)).Value.ContentType.ShouldBe("application/gzip");

        // The store of a tenant never reaches the folder of the platform (its paths are only those of its tenant, 05 §4.5 (6)).
        await Should.ThrowAsync<ArgumentException>(() => tenantStore.WriteOnceAsync(AnchorBlobPaths.PlatformDocument(Day.AddDays(1)), document, Token));
        await Should.ThrowAsync<ArgumentException>(() => tenantStore.ReadAsync(AnchorBlobPaths.PlatformDocument(Day), Token));

        // The size of a blob is bounded both ways, before any request.
        var small = new BlobPlatformAnchorStore(container, maxSize: 8);
        await Should.ThrowAsync<ArgumentException>(() => small.WriteDocumentOnceAsync(Day.AddDays(2), new byte[9], Token));
        await Should.ThrowAsync<InvalidDataException>(() => small.ReadDocumentAsync(Day, Token));
        (await BlobsAsync(container)).Count.ShouldBe(4);
    }

    [Fact]
    public async Task The_job_witnesses_the_anchors_in_worm_and_another_run_of_the_day_leaves_the_same_bytes()
    {
        var container = await azurite.NewContainerAsync();
        var anchorA = await WriteAnchorAsync(container, TenantA, Day, 1);
        var anchorB = await WriteAnchorAsync(container, TenantB, Day, 2);
        var store = new BlobPlatformAnchorStore(container);
        var tenants = new ListedTenants([TenantA, TenantB, TenantC]);

        (await Job(store, tenants, At(Day.AddDays(1), 0, 40)).RunAsync(Token)).ShouldBe(1);

        var names = await BlobsAsync(container);
        names.Where(static name => name.StartsWith("v1/platform/", StringComparison.Ordinal))
            .ShouldBe(["v1/platform/2027/01/14/leaves.jsonl.gz", "v1/platform/2027/01/14/platform.json"], "nothing for the tenant without an anchor");
        names.Count.ShouldBe(4);
        var document = await ContentAsync(container, AnchorBlobPaths.PlatformDocument(Day));
        var leaves = await ContentAsync(container, AnchorBlobPaths.PlatformLeaves(Day));
        var etags = await ETagsAsync(container);
        Leaves(leaves).ShouldBe(Expected(PlatformLeafV1.Of(TenantA.Value, anchorA), PlatformLeafV1.Of(TenantB.Value, anchorB)));
        var verification = PlatformAnchorVerifier.Verify([new StoredPlatformAnchor(document, Gunzip(leaves))], Day);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());

        // Later that day: yesterday is written, nothing to do.
        (await Job(store, tenants, At(Day.AddDays(1), 9, 0)).RunAsync(Token)).ShouldBe(0);

        // A run that began before the first one wrote (another worker at 00:40, or a retry that read the container before): it computes the same day,
        // finds both blobs, adopts them and changes nothing.
        var logger = new FakeLogger<PlatformAnchorJob>();
        (await Job(new StaleDays(store), tenants, At(Day.AddDays(1), 0, 41), logger).RunAsync(Token)).ShouldBe(1);
        logger.Collector.GetSnapshot().ShouldHaveSingleItem().Message
            .ShouldBe("The platform root of 2027-01-14 holds 2 of the 3 tenants with a ledger (adopted from another run: True).");
        (await ContentAsync(container, AnchorBlobPaths.PlatformDocument(Day))).ShouldBe(document);
        (await ContentAsync(container, AnchorBlobPaths.PlatformLeaves(Day))).ShouldBe(leaves);
        (await ETagsAsync(container)).ShouldBe(etags, "no blob was written again");
    }

    [Fact]
    public async Task Several_days_chain_jornada_verify_recomputes_them_from_the_blobs_and_each_proof_verifies_against_the_anchor_json_of_its_tenant()
    {
        var container = await azurite.NewContainerAsync();
        var store = new BlobPlatformAnchorStore(container);
        var tenants = new ListedTenants([TenantA, TenantB, TenantC]);
        await WriteAnchorAsync(container, TenantA, Day, 1);
        await WriteAnchorAsync(container, TenantB, Day, 2);
        (await Job(store, tenants, At(Day.AddDays(1), 0, 40)).RunAsync(Token)).ShouldBe(1);

        // B has no activity on the 15th and nobody on the 16th; the worker was down on the 16th, so the 17th writes both days.
        await WriteAnchorAsync(container, TenantA, Day.AddDays(1), 3);
        await WriteAnchorAsync(container, TenantC, Day.AddDays(1), 4);
        (await Job(store, tenants, At(Day.AddDays(3), 0, 40)).RunAsync(Token)).ShouldBe(2);

        var days = Enumerable.Range(0, 3).Select(static offset => Day.AddDays(offset)).ToList();
        List<StoredPlatformAnchor> withLeaves = [];
        List<StoredPlatformAnchor> published = [];
        foreach (var day in days)
        {
            var document = await ContentAsync(container, AnchorBlobPaths.PlatformDocument(day));
            withLeaves.Add(new StoredPlatformAnchor(document, Gunzip(await ContentAsync(container, AnchorBlobPaths.PlatformLeaves(day)))));
            published.Add(new StoredPlatformAnchor(document));
        }

        var verification = PlatformAnchorVerifier.Verify(withLeaves, days[^1]);
        verification.IsValid.ShouldBeTrue(verification.Break?.ToString());
        verification.Count.ShouldBe(3);
        PlatformAnchorVerifier.Verify(published, days[^1]).IsValid.ShouldBeTrue("anyone outside the platform, without the leaves files");

        // The proof of each tenant on each day it had an anchor: from the leaves file kept in WORM (31g-3 serves it), against its anchor.json as WORM holds it.
        foreach (var (tenant, day) in new[] { (TenantA, days[0]), (TenantB, days[0]), (TenantA, days[1]), (TenantC, days[1]) })
        {
            var proof = (await PlatformAnchorProofs.CreateAsync(store, tenant, day, Token)).ShouldNotBeNull();
            var anchor = await ContentAsync(container, AnchorBlobPaths.Anchor(tenant, day));
            var platform = await ContentAsync(container, AnchorBlobPaths.PlatformDocument(day));
            PlatformProofV1.VerifyAnchor(anchor, tenant.Value, proof, platform).Break.ShouldBeNull($"{tenant.Value} {day}");
        }

        (await PlatformAnchorProofs.CreateAsync(store, TenantC, days[0], Token)).ShouldBeNull("C had no anchor on the 14th");
        (await PlatformAnchorProofs.CreateAsync(store, TenantA, days[2], Token)).ShouldBeNull("a day without tenants");
        (await PlatformAnchorProofs.CreateAsync(store, TenantA, Day.AddDays(3), Token)).ShouldBeNull("a day not written");

        // A proof proves one anchor of one tenant in one document.
        var proofA = (await PlatformAnchorProofs.CreateAsync(store, TenantA, days[0], Token)).ShouldNotBeNull();
        var anchorA = await ContentAsync(container, AnchorBlobPaths.Anchor(TenantA, days[0]));
        var anchorB = await ContentAsync(container, AnchorBlobPaths.Anchor(TenantB, days[0]));
        PlatformProofV1.VerifyAnchor(anchorB, TenantB.Value, proofA, published[0].Bytes).Break.ShouldBe(PlatformProofBreak.WrongTenant);
        PlatformProofV1.VerifyAnchor(anchorB, TenantA.Value, proofA, published[0].Bytes).Break.ShouldBe(PlatformProofBreak.AnchorSha256Mismatch);
        PlatformProofV1.VerifyAnchor(anchorA, TenantA.Value, proofA, published[1].Bytes).Break.ShouldBe(PlatformProofBreak.PlatformSha256Mismatch);
    }

    [Fact]
    public async Task The_api_serves_the_exact_bytes_of_the_platform_json_in_worm_without_a_session()
    {
        var container = await azurite.NewContainerAsync();
        await WriteAnchorAsync(container, TenantA, Day, 1);
        (await Job(new BlobPlatformAnchorStore(container), new ListedTenants([TenantA]), At(Day.AddDays(1), 0, 40)).RunAsync(Token)).ShouldBe(1);
        var document = await ContentAsync(container, AnchorBlobPaths.PlatformDocument(Day));

        // The real API host in Development, with the reader the host builds from Anchors:ContainerUri pointed at this container.
        await using var factory = new WebApplicationFactory<Api::Program>().WithWebHostBuilder(host => host.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPlatformAnchorReader>();
            services.AddSingleton<IPlatformAnchorReader>(new BlobPlatformAnchorStore(container));
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(new FieldEncryptionTests.MutableClock(At(Day.AddDays(2), 12, 0)));
        }));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/anchors/platform/2027-01-14", Token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsByteArrayAsync(Token)).ShouldBe(document, "the bytes whose SHA-256 the next day chains");
        response.Content.Headers.ContentType.ShouldNotBeNull().ToString().ShouldBe("application/json");
        response.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("public, max-age=31536000, immutable");
        response.Headers.Contains("Set-Cookie").ShouldBeFalse();

        // The 15th is over but nothing wrote it here: 404, and no cache keeps it.
        using var missing = await client.GetAsync("/anchors/platform/2027-01-15", Token);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.Headers.CacheControl.ShouldNotBeNull().ToString().ShouldBe("no-store");
        ((string?)JsonNode.Parse(await missing.Content.ReadAsStringAsync(Token))!["code"]).ShouldBe("NotFound");
    }

    private static async Task<byte[]> WriteAnchorAsync(BlobContainerClient container, TenantId tenant, DateOnly day, int seed)
    {
        var store = new BlobAnchorStore(container, new FixedTenant(tenant));
        var anchor = AnchorOf(tenant, day, seed);
        (await store.WriteOnceAsync(store.AnchorPath(day), anchor, Token)).Created.ShouldBeTrue();
        return anchor;
    }

    private static async Task<Dictionary<string, string>> ETagsAsync(BlobContainerClient container)
    {
        Dictionary<string, string> etags = new(StringComparer.Ordinal);
        await foreach (var blob in container.GetBlobsAsync(new GetBlobsOptions(), Token))
        {
            etags[blob.Name] = blob.Properties.ETag.ToString()!;
        }

        return etags;
    }

    private sealed class FixedTenant(TenantId? tenant) : ITenantContext
    {
        public TenantId? TenantId => tenant;
    }

    /// <summary>The store of a run that read the container before another run wrote the day: it sees no document of the platform.</summary>
    private sealed class StaleDays(IPlatformAnchorStore inner) : IPlatformAnchorStore
    {
        public Task<PlatformAnchorDays> DaysAsync(CancellationToken cancellationToken) => Task.FromResult(new PlatformAnchorDays(null, null));

        public Task<AnchorBlob?> ReadDocumentAsync(DateOnly day, CancellationToken cancellationToken) => inner.ReadDocumentAsync(day, cancellationToken);

        public Task<AnchorBlob?> ReadLeavesAsync(DateOnly day, CancellationToken cancellationToken) => inner.ReadLeavesAsync(day, cancellationToken);

        public Task<AnchorBlob?> ReadTenantAnchorAsync(TenantId tenant, DateOnly day, CancellationToken cancellationToken) =>
            inner.ReadTenantAnchorAsync(tenant, day, cancellationToken);

        public Task<AnchorBlobWrite> WriteDocumentOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
            inner.WriteDocumentOnceAsync(day, content, cancellationToken);

        public Task<AnchorBlobWrite> WriteLeavesOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
            inner.WriteLeavesOnceAsync(day, content, cancellationToken);
    }
}
