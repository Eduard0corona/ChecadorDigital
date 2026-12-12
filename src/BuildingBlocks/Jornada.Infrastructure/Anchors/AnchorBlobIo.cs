using Azure;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Jornada.Infrastructure.Anchors;

/// <summary>
/// The two requests of the WORM container <c>anchors</c> (05 §5.6, ADR-003): a write that only happens when there is no blob at the path, and a bounded
/// read. The store of the anchors of a tenant (<see cref="BlobAnchorStore"/>) and the store of the root of the platform (<see cref="BlobPlatformAnchorStore"/>)
/// check their own paths before they call here.
/// </summary>
internal static class AnchorBlobIo
{
    /// <summary>
    /// Writes <paramref name="content"/> at <paramref name="path"/> only if there is no blob there (<c>If-None-Match: *</c>), with its MD5 for the service to
    /// check; when there is one, it is left as it was and returned (06 §10.3), never overwritten.
    /// </summary>
    /// <param name="container">The client of the container <c>anchors</c>.</param>
    /// <param name="path">A path already checked by the store, starting with the container.</param>
    /// <param name="content">The bytes of the blob.</param>
    /// <param name="maxSize">The most bytes of a blob.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The content is empty or larger than <paramref name="maxSize"/>.</exception>
    public static async Task<AnchorBlobWrite> WriteOnceAsync(
        BlobContainerClient container, string path, ReadOnlyMemory<byte> content, int maxSize, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(AnchorBlobPaths.BlobName(path));
        if (content.Length == 0 || content.Length > maxSize)
        {
            throw new ArgumentException($"A blob of an anchor has from 1 to {maxSize} bytes.", nameof(content));
        }

        var options = new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = AnchorBlobPaths.ContentType(path) },

            // The service checks the MD5 of what it received before it keeps the blob: a byte changed on the way is refused, never anchored.
            TransferValidation = new UploadTransferValidationOptions { ChecksumAlgorithm = StorageChecksumAlgorithm.MD5 },
        };
        try
        {
            var written = await blob.UploadAsync(BinaryData.FromBytes(content), options, cancellationToken).ConfigureAwait(false);
            return new AnchorBlobWrite(new AnchorBlob(content.ToArray(), written.Value.ETag.ToString(), written.Value.VersionId), Created: true);
        }
        catch (RequestFailedException exception) when (exception.Status == 409
            && (exception.ErrorCode == BlobErrorCode.BlobAlreadyExists || exception.ErrorCode == BlobErrorCode.BlobImmutableDueToPolicy))
        {
            // The blob of a previous run of the same day: never overwritten, returned for the caller to compare (06 §10.3).
            var existing = await ReadAsync(container, path, maxSize, cancellationToken).ConfigureAwait(false);
            return new AnchorBlobWrite(
                existing ?? throw new InvalidOperationException("The service said the blob of the anchor exists, but it is not in the container.", exception),
                Created: false);
        }
    }

    /// <summary>The blob at <paramref name="path"/>, with its ETag and its version, or null when there is none.</summary>
    /// <param name="container">The client of the container <c>anchors</c>.</param>
    /// <param name="path">A path already checked by the store, starting with the container.</param>
    /// <param name="maxSize">The most bytes of a blob.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="InvalidDataException">The blob is larger than <paramref name="maxSize"/>.</exception>
    public static async Task<AnchorBlob?> ReadAsync(BlobContainerClient container, string path, int maxSize, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(AnchorBlobPaths.BlobName(path));
        try
        {
            var download = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            using var result = download.Value;
            if (result.Details.ContentLength > maxSize)
            {
                throw new InvalidDataException($"The blob of the anchor weighs {result.Details.ContentLength} bytes, more than {maxSize}.");
            }

            using var content = new MemoryStream((int)result.Details.ContentLength);
            await result.Content.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
            return new AnchorBlob(content.ToArray(), result.Details.ETag.ToString(), result.Details.VersionId);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return null;
        }
    }
}
