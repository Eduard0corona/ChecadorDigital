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
    /// Starts writing the blob at <paramref name="path"/>. No blob is visible in the container until <see cref="IImportBlobUpload.CommitAsync"/>, but the
    /// blocks already sent stay in Storage, uncommitted, until they are discarded (<see cref="DeleteAsync"/>) or the service drops them (up to 7 days): an
    /// upload that sent anything (<see cref="IImportBlobUpload.SentAny"/>) is deleted when it is abandoned. The blob is never overwritten: committing to a
    /// path that already has one fails.
    /// </summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <exception cref="ArgumentException">The path is not of an import of the tenant of the scope.</exception>
    IImportBlobUpload Start(string path);

    /// <summary>
    /// The bytes of the committed blob at <paramref name="path"/> (06 ENT-ImportJob: the validation works on the version of <c>FileSha256</c>; BLK-F1-009
    /// part 9f-2b), or null when no blob is committed there. The whole file is read into memory: it is at most <paramref name="maxBytes"/> (07 §1.1:
    /// 20 MB), which the upload already enforced; a longer one throws <see cref="InvalidDataException"/> before more than that is read. A failure or a timeout
    /// of Storage throws as it comes, and the caller retries. Nothing of the path or the content is logged.
    /// </summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <param name="maxBytes">The longest file accepted.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <exception cref="ArgumentException">The path is not of an import of the tenant of the scope.</exception>
    /// <exception cref="InvalidDataException">The blob is longer than <paramref name="maxBytes"/>.</exception>
    Task<byte[]?> ReadAsync(string path, long maxBytes, CancellationToken cancellationToken);

    /// <summary>
    /// The one cleanup of the file of an import (review of PR #533, resolution of the owner 8067920878): on the exact path, with its writer already stopped,
    /// discards the uncommitted blocks (it commits an empty list, never one with the data, and never over a blob that is there), deletes the blob, and then
    /// verifies that neither the blob nor any block, committed or not, is left (Get Block List). Nothing there counts as deleted (06 ENT-ImportJob, cleanup
    /// step 2). It returns only once the absence was verified; a failure or an uncertain answer of Storage, or something still there, throws, and the caller
    /// keeps the reference. The caller decides first that the file is its to delete (an aborted upload without a job, no legal hold): this never asks.
    /// </summary>
    /// <param name="path">A path of <see cref="NewPath"/>.</param>
    /// <param name="cancellationToken">Cancels the cleanup.</param>
    /// <exception cref="ArgumentException">The path is not of an import of the tenant of the scope.</exception>
    /// <exception cref="InvalidOperationException">Something is still at the path after the cleanup.</exception>
    Task DeleteAsync(string path, CancellationToken cancellationToken);
}

/// <summary>A blob of an import being written: forward only, and visible in the container only once committed. The caller disposes it, committed or not.</summary>
public interface IImportBlobUpload : IAsyncDisposable
{
    /// <summary>Where the bytes of the file are written: write only, forward only.</summary>
    Stream Content { get; }

    /// <summary>
    /// Whether anything may have reached Storage: a block was sent (even if its answer was lost or it failed) or the commit was attempted. From then on the
    /// path counts as populated: an abandoned upload is cleaned (<see cref="IImportBlobStore.DeleteAsync"/>) before its deletion is recorded.
    /// </summary>
    bool SentAny { get; }

    /// <summary>
    /// Whether a call to Storage ended without a definitive answer (a timeout, a lost connection, an error of the service): it may still be applied after the
    /// writer stopped, so a cleanup verified at one instant does not prove the path stays empty, and the deletion is not recorded (9f-2c verifies it later).
    /// </summary>
    bool InDoubt { get; }

    /// <summary>Makes the blob, with every byte written to <see cref="Content"/>, visible in the container; nothing can be written after.</summary>
    /// <param name="cancellationToken">
    /// Cancels the commit before it is sent. Once sent, a call to Storage (this one, and each block of <see cref="Content"/>) waits for its answer or for the
    /// timeout of the client of Storage: the client leaving never cuts it half-way, which would leave its outcome unknown. A commit that throws may still
    /// have been applied (<see cref="InDoubt"/>).
    /// </param>
    Task CommitAsync(CancellationToken cancellationToken);
}
