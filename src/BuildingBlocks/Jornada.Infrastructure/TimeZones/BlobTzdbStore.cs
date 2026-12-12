using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Jornada.Infrastructure.TimeZones;

/// <summary>
/// The store of the tzdb in the container <c>tzdb</c> of the Storage account of the environment (05 §12, §18.2): one blob <c>tzdb{version}.nzd</c> per version,
/// written once with <c>If-None-Match: *</c>, so two instances of the worker that publish the same version at once leave one blob. Entra ID only (the account has
/// no shared keys): the worker writes as Storage Blob Data Contributor and the other apps read as Reader.
/// </summary>
/// <param name="container">The client of the container.</param>
internal sealed class BlobTzdbStore(BlobContainerClient container) : ITzdbStore
{
    /// <inheritdoc />
    public async Task<StoredTzdb?> GetNewestAsync(CancellationToken cancellationToken)
    {
        string? newest = null;
        await foreach (var item in container.GetBlobsAsync(new GetBlobsOptions { Prefix = "tzdb" }, cancellationToken).ConfigureAwait(false))
        {
            // Any other blob of the container is not a version and is skipped.
            if (TzdbVersions.FromFileName(item.Name) is { } version && (newest is null || TzdbVersions.Compare(version, newest) > 0))
            {
                newest = version;
            }
        }

        if (newest is null)
        {
            return null;
        }

        var blob = container.GetBlobClient(TzdbVersions.FileName(newest));
        var download = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        using var content = download.Value;
        if (content.Details.ContentLength > TzdbFiles.MaxSize)
        {
            throw new InvalidDataException($"The blob of the tzdb {newest} weighs {content.Details.ContentLength} bytes, more than {TzdbFiles.MaxSize}.");
        }

        return new StoredTzdb(newest, await TzdbFiles.ReadAsync(content.Content, TzdbFiles.MaxSize, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public async Task<bool> ContainsAsync(string version, CancellationToken cancellationToken)
    {
        var exists = await container.GetBlobClient(TzdbVersions.FileName(version)).ExistsAsync(cancellationToken).ConfigureAwait(false);
        return exists.Value;
    }

    /// <inheritdoc />
    public async Task SaveAsync(string version, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(TzdbVersions.FileName(version));
        var options = new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/octet-stream" },
        };
        try
        {
            await blob.UploadAsync(BinaryData.FromBytes(content), options, cancellationToken).ConfigureAwait(false);
        }
        catch (RequestFailedException exception) when (exception.Status == 409 && exception.ErrorCode == BlobErrorCode.BlobAlreadyExists)
        {
            // Another instance published the same version first: the files of a version are the same, so its blob stays.
        }
    }
}
