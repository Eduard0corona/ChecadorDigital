using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Anchors;

/// <summary>
/// The daily anchors in the container <c>anchors</c> of the WORM account of the environment (05 §5.6, ADR-003). Entra ID only (the account has no shared keys):
/// the worker writes as Storage Blob Data Contributor and the API reads as Storage Blob Data Reader; no one else has a role in the container. One per scope, of
/// its tenant: a path under another tenant, or not in the form of <see cref="AnchorBlobPaths"/>, is refused before any request (05 §4.5 (6)).
/// </summary>
/// <param name="container">The client of the container <c>anchors</c>.</param>
/// <param name="tenantContext">The tenant of the scope.</param>
/// <param name="maxSize">The most bytes of a blob, written or read (the tests use a small one).</param>
internal sealed class BlobAnchorStore(BlobContainerClient container, ITenantContext tenantContext, int maxSize = AnchorBlob.MaxSize) : IAnchorBlobStore
{
    /// <inheritdoc />
    public string AnchorPath(DateOnly day) => AnchorBlobPaths.Anchor(Tenant, day);

    /// <inheritdoc />
    public string LeavesPath(DateOnly day, Guid employerId) => AnchorBlobPaths.Leaves(Tenant, day, employerId);

    /// <inheritdoc />
    public async Task<AnchorBlobWrite> WriteOnceAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        await AnchorBlobIo.WriteOnceAsync(container, Checked(path), content, maxSize, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<AnchorBlob?> ReadAsync(string path, CancellationToken cancellationToken) =>
        await AnchorBlobIo.ReadAsync(container, Checked(path), maxSize, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<DateOnly?> FirstAnchorDayAsync(CancellationToken cancellationToken)
    {
        var tenant = Tenant;
        var options = new GetBlobsOptions { Prefix = AnchorBlobPaths.BlobName(AnchorBlobPaths.TenantPrefix(tenant)) };
        await foreach (var item in container.GetBlobsAsync(options, cancellationToken).ConfigureAwait(false))
        {
            if (AnchorBlobPaths.TryAnchorDay($"{AnchorBlobPaths.Container}/{item.Name}", tenant, out var day))
            {
                return day;
            }
        }

        return null;
    }

    private TenantId Tenant =>
        tenantContext.TenantId ?? throw new InvalidOperationException("The anchors are written and read in the scope of their tenant.");

    // The path is not logged nor put in the message: it carries the tenant (no personal data, but no reason to spread it either).
    private string Checked(string path) =>
        AnchorBlobPaths.IsOf(path, Tenant) ? path : throw new ArgumentException("The path is not of an anchor of the tenant of the scope.", nameof(path));
}
