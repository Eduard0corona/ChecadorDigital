using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Anchors;

/// <summary>
/// The root of the platform in the container <c>anchors</c> of the WORM account (05 §5.6, ADR-IMP-013; BLK-F1-031 part 31g-2), with the same identity and
/// the same write-once semantics as <see cref="BlobAnchorStore"/>: the worker writes as Storage Blob Data Contributor and the API reads as Storage Blob Data
/// Reader. Every path it touches is built here from a day (and a tenant, for the read of an <c>anchor.json</c>), so no text from outside reaches the
/// service.
/// </summary>
/// <param name="container">The client of the container <c>anchors</c>.</param>
/// <param name="maxSize">The most bytes of a blob, written or read (the tests use a small one).</param>
internal sealed class BlobPlatformAnchorStore(BlobContainerClient container, int maxSize = AnchorBlob.MaxSize) : IPlatformAnchorStore
{
    /// <inheritdoc />
    public Task<AnchorBlob?> ReadDocumentAsync(DateOnly day, CancellationToken cancellationToken) =>
        AnchorBlobIo.ReadAsync(container, AnchorBlobPaths.PlatformDocument(day), maxSize, cancellationToken);

    /// <inheritdoc />
    public Task<AnchorBlob?> ReadLeavesAsync(DateOnly day, CancellationToken cancellationToken) =>
        AnchorBlobIo.ReadAsync(container, AnchorBlobPaths.PlatformLeaves(day), maxSize, cancellationToken);

    /// <inheritdoc />
    public Task<AnchorBlob?> ReadTenantAnchorAsync(TenantId tenant, DateOnly day, CancellationToken cancellationToken) =>
        AnchorBlobIo.ReadAsync(container, AnchorBlobPaths.Anchor(tenant, day), maxSize, cancellationToken);

    /// <inheritdoc />
    public Task<AnchorBlobWrite> WriteDocumentOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        AnchorBlobIo.WriteOnceAsync(container, AnchorBlobPaths.PlatformDocument(day), content, maxSize, cancellationToken);

    /// <inheritdoc />
    public Task<AnchorBlobWrite> WriteLeavesOnceAsync(DateOnly day, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        AnchorBlobIo.WriteOnceAsync(container, AnchorBlobPaths.PlatformLeaves(day), content, maxSize, cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// One listing of the folder of the platform: two blobs a day, so ten years are some 7,300 names, two pages of the service. A name that is not in the
    /// form of a path of the platform is skipped.
    /// </remarks>
    public async Task<PlatformAnchorDays> DaysAsync(CancellationToken cancellationToken)
    {
        DateOnly? first = null;
        DateOnly? lastDocument = null;
        var options = new GetBlobsOptions { Prefix = AnchorBlobPaths.BlobName(AnchorBlobPaths.PlatformPrefix) };
        await foreach (var item in container.GetBlobsAsync(options, cancellationToken).ConfigureAwait(false))
        {
            if (AnchorBlobPaths.TryPlatformDay($"{AnchorBlobPaths.Container}/{item.Name}", out var day, out var document))
            {
                first ??= day;
                if (document)
                {
                    lastDocument = day;
                }
            }
        }

        return new PlatformAnchorDays(first, lastDocument);
    }
}
