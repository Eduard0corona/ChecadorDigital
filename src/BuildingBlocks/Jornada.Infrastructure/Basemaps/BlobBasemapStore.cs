using System.Globalization;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Jornada.Infrastructure.Basemaps;

/// <summary>
/// The base maps in the container <c>basemaps</c> of the Storage account of the environment (05 §13.5, §18.2). Entra ID only (the account has no shared
/// keys): the worker and the API read as Storage Blob Data Reader, and operation uploads with its own identity.
/// </summary>
/// <param name="container">The client of the container.</param>
internal sealed class BlobBasemapStore(BlobContainerClient container) : IBasemapStore
{
    /// <inheritdoc />
    public async Task<BasemapFile?> OpenAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        try
        {
            var download = await container.GetBlobClient(name).DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return new BasemapFile(download.Value.Content, download.Value.Details.ContentLength);
        }
        catch (RequestFailedException exception) when (IsMissingBlob(exception))
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<BasemapSlice?> ReadAsync(string name, long offset, long length, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 1);
        try
        {
            var download = await container.GetBlobClient(name)
                .DownloadStreamingAsync(new BlobDownloadOptions { Range = new HttpRange(offset, length) }, cancellationToken)
                .ConfigureAwait(false);
            var details = download.Value.Details;
            return new BasemapSlice(download.Value.Content, offset, details.ContentLength, TotalOf(details.ContentRange), details.ETag.ToString("H"));
        }
        catch (RequestFailedException exception) when (IsMissingBlob(exception))
        {
            return null;
        }
        catch (RequestFailedException exception) when (exception.Status == 416)
        {
            // The range starts at the end of the blob or after it (InvalidRange): its size, for the Content-Range of the 416 (RFC 9110 §15.5.17).
            return await GetInfoAsync(name, cancellationToken).ConfigureAwait(false) is { } info
                ? new BasemapSlice(Stream.Null, offset, 0, info.Length, info.ETag)
                : null;
        }
    }

    /// <inheritdoc />
    public async Task<BasemapInfo?> GetInfoAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        try
        {
            var properties = await container.GetBlobClient(name).GetPropertiesAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return new BasemapInfo(properties.Value.ContentLength, properties.Value.ETag.ToString("H"));
        }
        catch (RequestFailedException exception) when (IsMissingBlob(exception))
        {
            return null;
        }
    }

    // A blob that operation has not published. A container that is not there is a configuration that is wrong, and stays an error.
    private static bool IsMissingBlob(RequestFailedException exception) => exception.Status == 404 && exception.ErrorCode == BlobErrorCode.BlobNotFound;

    // "bytes 0-16383/123456789": the size of the blob is after the slash (RFC 9110 §14.4); the service always answers a range with it.
    private static long TotalOf(string? contentRange) =>
        contentRange is not null
        && contentRange.LastIndexOf('/') is var slash and >= 0
        && long.TryParse(contentRange.AsSpan(slash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var total)
            ? total
            : throw new InvalidOperationException("The Blob service answered a range without the size of the blob.");
}
