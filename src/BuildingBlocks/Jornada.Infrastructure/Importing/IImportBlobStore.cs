namespace Jornada.Infrastructure.Importing;

/// <summary>
/// The CSV files of the imports in the private container <c>imports</c> of Blob Storage (05 §13.5, 06 ENT-ImportJob "Archivo temporal"; D57, BLK-F1-009
/// part 9f-2a). Every blob lives at <c>{tenantId}/{uuid}</c>: the tenant and a random UUID, in lower case, with no personal data in the name or in its
/// metadata. Every operation is of the tenant of the scope, and refuses a path under another tenant before it reaches the service (05 §4.5 (6), TST-052).
/// No route of the API downloads them.
/// </summary>
public interface IImportBlobStore
{
    /// <summary>A new path for a file of the tenant of the scope, under its prefix and never used before.</summary>
    /// <exception cref="InvalidOperationException">The scope has no tenant.</exception>
    string NewPath();

    /// <summary>
    /// Starts writing the blob at <paramref name="path"/>. Nothing is in the container until <see cref="IImportBlobUpload.CommitAsync"/>: an upload disposed
    /// before (the request was refused, cancelled or failed) leaves no blob. The blob is never overwritten: committing to a path that already has one fails.
    /// </summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <exception cref="ArgumentException">The path is not of an import of the tenant of the scope.</exception>
    IImportBlobUpload Start(string path);

    /// <summary>
    /// Deletes the blob at <paramref name="path"/> when it is there; a blob that is already gone counts as deleted (06 ENT-ImportJob, cleanup step 2). Once
    /// it returns, the blob does not exist; a failure of Storage throws, and the caller keeps the reference.
    /// </summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    /// <exception cref="ArgumentException">The path is not of an import of the tenant of the scope.</exception>
    Task DeleteAsync(string path, CancellationToken cancellationToken);
}

/// <summary>A blob of an import being written: forward only, and visible in the container only once committed. The caller disposes it, committed or not.</summary>
public interface IImportBlobUpload : IAsyncDisposable
{
    /// <summary>Where the bytes of the file are written: write only, forward only.</summary>
    Stream Content { get; }

    /// <summary>Makes the blob, with every byte written to <see cref="Content"/>, visible in the container; nothing can be written after.</summary>
    /// <param name="cancellationToken">
    /// Cancels the commit. A commit that throws may still have been applied by Storage, so the caller deletes the blob (if it exists) to undo it.
    /// </param>
    Task CommitAsync(CancellationToken cancellationToken);
}
