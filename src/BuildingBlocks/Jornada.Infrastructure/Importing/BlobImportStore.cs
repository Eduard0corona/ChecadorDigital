using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Jornada.Application;
using Jornada.Infrastructure.Exports;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Importing;

/// <summary>
/// The CSV files of the imports in the private container <c>imports</c> of the Storage account of the environment (05 §13.5; D57, BLK-F1-009 part 9f-2a).
/// Entra ID only (the account has no shared keys): the API writes and deletes as Storage Blob Data Contributor. One per scope, of its tenant: a path under
/// another tenant, or not in the form of <see cref="ImportBlobPaths"/>, is refused before any request (05 §4.5 (6), TST-052).
/// </summary>
/// <param name="container">The client of the container.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="blockSize">The size of each block of an upload (the tests use small ones).</param>
internal sealed class BlobImportStore(BlobContainerClient container, ITenantContext tenantContext, int blockSize = BlockBlobExportUpload.DefaultBlockSize)
    : IImportBlobStore
{
    /// <summary>The media type of the blobs: the bytes as they came, whatever their encoding (the validation detects it, 9f-1).</summary>
    public const string ContentType = "text/csv";

    /// <inheritdoc />
    public string NewPath() => ImportBlobPaths.New(Tenant);

    /// <inheritdoc />
    public IImportBlobUpload Start(string path) => new Upload(new BlockBlobExportUpload(container.GetBlockBlobClient(Checked(path)), ContentType, blockSize));

    /// <inheritdoc />
    public async Task DeleteAsync(string path, CancellationToken cancellationToken)
    {
        // DeleteIfExists: a blob that is already gone counts as deleted; any other answer of Storage throws, and the reference stays.
        await container.GetBlobClient(Checked(path))
            .DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    private TenantId Tenant =>
        tenantContext.TenantId ?? throw new InvalidOperationException("The files of an import are written in the scope of its tenant.");

    // The path is not logged nor put in the message: it carries the tenant (no personal data, but no reason to spread it either).
    private string Checked(string path) =>
        ImportBlobPaths.IsOf(path, Tenant) ? path : throw new ArgumentException("The path is not of a file of an import of the tenant of the scope.", nameof(path));

    /// <summary>The blocks of an export written in the same way: staged as they fill, visible only once committed, never over another blob.</summary>
    private sealed class Upload(BlockBlobExportUpload inner) : IImportBlobUpload
    {
        public Stream Content => inner.Content;

        public Task CommitAsync(CancellationToken cancellationToken) => inner.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
