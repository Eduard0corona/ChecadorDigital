using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The files of the exports in the container <c>exports</c> of the Storage account of the environment (05 §11.4, §13.5). Entra ID only (the account has no
/// shared keys): the worker writes as Storage Blob Data Contributor and the API reads as Storage Blob Data Reader (part 29i-2). One per scope, of its
/// tenant: a path under another tenant, or not in the form of <see cref="ExportBlobPaths"/>, is refused before any request (05 §4.5 (6), TST-052).
/// </summary>
/// <param name="container">The client of the container.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="blockSize">The size of each block of an upload (the tests use small ones).</param>
internal sealed class BlobExportStore(BlobContainerClient container, ITenantContext tenantContext, int blockSize = BlockBlobExportUpload.DefaultBlockSize)
    : IExportBlobStore
{
    /// <inheritdoc />
    public string NewPath(Guid exportJobId)
    {
        if (exportJobId == Guid.Empty)
        {
            throw new ArgumentException("An export has an id.", nameof(exportJobId));
        }

        return ExportBlobPaths.New(Tenant, exportJobId);
    }

    /// <inheritdoc />
    public IExportBlobUpload Start(string path, string contentType) =>
        new BlockBlobExportUpload(container.GetBlockBlobClient(Checked(path)), contentType, blockSize);

    /// <inheritdoc />
    public async Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(Checked(path));
        try
        {
            var download = await blob.DownloadStreamingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return download.Value.Content;
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.BlobNotFound)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<bool> DeleteAsync(string path, CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(Checked(path));
        var deleted = await blob.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken).ConfigureAwait(false);
        return deleted.Value;
    }

    private TenantId Tenant =>
        tenantContext.TenantId ?? throw new InvalidOperationException("The files of an export are written in the scope of its tenant.");

    // The path is not logged nor put in the message: it carries the tenant and the export (no personal data, but no reason to spread them either).
    private string Checked(string path) =>
        ExportBlobPaths.IsOf(path, Tenant) ? path : throw new ArgumentException("The path is not of a file of an export of the tenant of the scope.", nameof(path));
}
