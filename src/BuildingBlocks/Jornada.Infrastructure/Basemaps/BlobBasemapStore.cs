using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Jornada.Infrastructure.Basemaps;

/// <summary>
/// The base maps in the container <c>basemaps</c> of the Storage account of the environment (05 §13.5, §18.2). Entra ID only (the account has no shared
/// keys): the worker reads as Storage Blob Data Reader, and operation uploads with its own identity.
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
        catch (RequestFailedException exception) when (exception.Status == 404 && exception.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return null;
        }
    }
}
