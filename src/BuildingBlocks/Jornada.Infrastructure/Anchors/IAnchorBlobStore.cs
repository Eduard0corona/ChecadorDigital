namespace Jornada.Infrastructure.Anchors;

/// <summary>
/// The daily anchors in the container <c>anchors</c> of the WORM account <c>stjornadaanchor&lt;env&gt;</c> (05 §5.6, ADR-003, SEC-007; BLK-F1-015 part 15c): the
/// document <c>anchor.json</c> of each tenant and UTC day, and the file of leaves of each employer with entries that day. A blob is written once and never
/// overwritten nor deleted: the container has a time-based immutability policy, and the store writes only when there is no blob at the path
/// (<c>If-None-Match: *</c>). Every operation is of the tenant of the scope, and refuses a path under another tenant, or not in the form of
/// <see cref="AnchorPath"/> or <see cref="LeavesPath"/>, before it reaches the service (05 §4.5 (6)).
/// </summary>
public interface IAnchorBlobStore
{
    /// <summary>The path of the document <c>anchor.json</c> of the tenant of the scope for the UTC day <paramref name="day"/> (<c>integ.DailyAnchor.BlobPath</c>).</summary>
    /// <param name="day">The UTC day of the anchor.</param>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    string AnchorPath(DateOnly day);

    /// <summary>
    /// The path of the file of leaves of <paramref name="employerId"/> of the tenant of the scope for the UTC day <paramref name="day"/>
    /// (<c>integ.DailyMerkleRoot.LeavesBlobPath</c>).
    /// </summary>
    /// <param name="day">The UTC day of the anchor.</param>
    /// <param name="employerId">The employer.</param>
    /// <exception cref="ArgumentException">The employer is the empty UUID.</exception>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    string LeavesPath(DateOnly day, Guid employerId);

    /// <summary>
    /// Writes <paramref name="content"/> at <paramref name="path"/> only if there is no blob there. When there is one (a retry of the same day after the worker
    /// died between the blob and its rows, 06 §10.3), it is left as it was and returned, so the caller compares its SHA-256 with what it computed: equal, it
    /// completes the rows with it; different, it is a discrepancy that is never overwritten.
    /// </summary>
    /// <param name="path">A path of <see cref="AnchorPath"/> or <see cref="LeavesPath"/>.</param>
    /// <param name="content">The bytes of the blob: the canonical <c>anchor.json</c>, or the gzip of the file of leaves.</param>
    /// <param name="cancellationToken">Cancels the request. A write cancelled after the service received it may have left the blob: the retry finds it.</param>
    /// <returns>The blob at the path, and whether this call wrote it.</returns>
    /// <exception cref="ArgumentException">The path is not of an anchor of the tenant of the scope, or the content is empty or larger than <see cref="AnchorBlob.MaxSize"/>.</exception>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    Task<AnchorBlobWrite> WriteOnceAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>The blob at <paramref name="path"/>, with its ETag and its version, or null when there is none (the anchor of that day was never written).</summary>
    /// <param name="path">A path of <see cref="AnchorPath"/> or <see cref="LeavesPath"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The path is not of an anchor of the tenant of the scope.</exception>
    /// <exception cref="InvalidDataException">The blob is larger than <see cref="AnchorBlob.MaxSize"/>.</exception>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    Task<AnchorBlob?> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// The UTC day of the first <c>anchor.json</c> of the tenant of the scope in the container, or null when it has none. The blobs are listed in the order of
    /// their names, which is the order of their days (<c>{yyyy}/{MM}/{dd}</c>), and the listing stops at the first document.
    /// </summary>
    /// <remarks>
    /// Where the chain of a tenant starts when none of its anchors is indexed yet: a run that died between the blobs and the rows of the first day (06 §10.3)
    /// left that document in WORM, and the next run, maybe on another day, goes on from it instead of starting a second chain at the genesis.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    Task<DateOnly?> FirstAnchorDayAsync(CancellationToken cancellationToken);
}

/// <summary>A blob of an anchor, as the service keeps it.</summary>
/// <param name="Content">Its bytes.</param>
/// <param name="ETag">Its ETag, as the service sent it (<c>integ.DailyAnchor.BlobETag</c>).</param>
/// <param name="VersionId">Its version, or null when the account keeps no versions (<c>integ.DailyAnchor.BlobVersionId</c>).</param>
public sealed record AnchorBlob(ReadOnlyMemory<byte> Content, string ETag, string? VersionId)
{
    /// <summary>
    /// The most bytes of a blob of an anchor, written or read: 64 MiB, far above the file of leaves of the largest employer (about 90 bytes of gzip per worker),
    /// so a blob that is not ours never fills the memory of the worker.
    /// </summary>
    public const int MaxSize = 64 * 1024 * 1024;
}

/// <summary>The outcome of <see cref="IAnchorBlobStore.WriteOnceAsync"/>.</summary>
/// <param name="Blob">The blob at the path: the one just written, or the one that was already there.</param>
/// <param name="Created">Whether this call wrote it.</param>
public sealed record AnchorBlobWrite(AnchorBlob Blob, bool Created);
