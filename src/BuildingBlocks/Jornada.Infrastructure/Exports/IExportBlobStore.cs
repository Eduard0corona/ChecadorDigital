namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The files of the exports in the container <c>exports</c> of Blob Storage (05 §11.4, §13.5; BLK-F1-029 parts 29g-2 and 29i-2). Every blob lives at
/// <c>{tenantId}/{exportJobId}/{uuid}</c>: the tenant and the export it belongs to and a random UUID, in lower case and with no personal data in the name or
/// in its metadata. Every operation is of the tenant of the scope, and refuses a path under another tenant before it reaches the service (05 §4.5 (6),
/// TST-052).
/// </summary>
public interface IExportBlobStore
{
    /// <summary>A new path for a file of the export <paramref name="exportJobId"/> of the tenant of the scope, under its prefix and never used before.</summary>
    /// <param name="exportJobId">The export.</param>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    string NewPath(Guid exportJobId);

    /// <summary>
    /// Starts writing the blob at <paramref name="path"/>. Nothing is in the container until <see cref="IExportBlobUpload.CommitAsync"/>: an upload disposed
    /// before (the generation failed or was cancelled) leaves no blob, half-written or empty. The blob is never overwritten: committing to a path that
    /// already has one fails.
    /// </summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <param name="contentType">Its media type (<c>text/csv; charset=utf-8</c>).</param>
    /// <exception cref="ArgumentException">The path is not of an export of the tenant of the scope.</exception>
    IExportBlobUpload Start(string path, string contentType);

    /// <summary>
    /// Opens the blob at <paramref name="path"/> to read it from its first byte, forward only (the download of a file, part 29i-2), or null when it is not in
    /// the container (the lifecycle policy of the container removed it). The caller disposes the stream.
    /// </summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <exception cref="ArgumentException">The path is not of an export of the tenant of the scope.</exception>
    Task<Stream?> OpenReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>Deletes the blob at <paramref name="path"/>, if it is there: a file a failed generation already committed (part 29g-3).</summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    /// <returns>Whether there was a blob.</returns>
    /// <exception cref="ArgumentException">The path is not of an export of the tenant of the scope.</exception>
    Task<bool> DeleteAsync(string path, CancellationToken cancellationToken);
}

/// <summary>
/// A blob of an export being written: forward only, and visible in the container only once committed. The caller disposes it, committed or not.
/// </summary>
public interface IExportBlobUpload : IAsyncDisposable
{
    /// <summary>Where the bytes of the file are written: write only, forward only. Disposing the upload disposes it.</summary>
    Stream Content { get; }

    /// <summary>Makes the blob, with every byte written to <see cref="Content"/>, visible in the container; nothing can be written after.</summary>
    /// <param name="cancellationToken">Cancels the commit; the blob is then not in the container.</param>
    /// <exception cref="InvalidOperationException">The upload was already committed.</exception>
    Task CommitAsync(CancellationToken cancellationToken);
}
