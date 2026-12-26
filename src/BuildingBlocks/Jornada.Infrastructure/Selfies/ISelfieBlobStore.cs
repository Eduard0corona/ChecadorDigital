using NodaTime;

namespace Jornada.Infrastructure.Selfies;

/// <summary>
/// The encrypted selfies in the private container <c>selfies</c> of Blob Storage (05 §7.5, §13.5; 06 ENT-PunchEvidence; BLK-F1-023 part 23b). It keeps
/// opaque ciphertext of <see cref="Encryption.IObjectEncryptor"/>, never an image in the clear, at the path its row keeps
/// (<c>selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin</c>), with the index tag <c>retainUntil</c> and no metadata (the sealed CEK lives only in its row).
/// Every operation is of the tenant of the scope and refuses a path outside <c>selfies/{tenantId}/</c> of that tenant before it reaches the service (05 §4.5
/// (6), TST-052); the exact form of the path is checked by its owner, TimeTracking, before it calls here. A failure of Storage is a
/// <see cref="SelfieStorageException"/>: the caller retries or reconciles, and never takes it for a success. Nothing of the path or of the content is logged.
/// </summary>
/// <remarks>
/// The entity tag that a caller keeps for the deletion (23c: <c>BlobETag</c>) is the one of <see cref="SelfieBlobWriteOutcome.Created"/> or
/// <see cref="SelfieBlobWriteOutcome.AlreadyStored"/>, or the one of a read of the same object that then authenticated with the CEK, path and SHA-256 of its
/// row: the only answers where the bytes at the path are known to be the caller's. It is opaque, kept exactly as given (with its quotes).
/// </remarks>
public interface ISelfieBlobStore
{
    /// <summary>
    /// Writes <paramref name="ciphertext"/> at <paramref name="path"/> in one request, only if there is no blob there (<c>If-None-Match: *</c>), with its MD5 for
    /// the service to check and the tag <c>retainUntil</c>. When a blob is already there it is never overwritten: it is read and compared byte by byte with
    /// <paramref name="ciphertext"/>, so a write whose answer was lost and that the client of Storage, or the caller, sends again with the same bytes ends as
    /// <see cref="SelfieBlobWriteOutcome.AlreadyStored"/>, and other bytes as <see cref="SelfieBlobWriteOutcome.Conflict"/>. Only those two and
    /// <see cref="SelfieBlobWriteOutcome.Created"/> are answers; anything uncertain throws, and leaves the outcome unknown.
    /// </summary>
    /// <param name="path">The path of the blob, as the row keeps it.</param>
    /// <param name="ciphertext">An object of <see cref="Encryption.IObjectEncryptor"/>: from its first byte, the version of its format.</param>
    /// <param name="retainUntil">The <c>RetainUntilUtc</c> of the row, for the tag (rounded up to the millisecond).</param>
    /// <param name="cancellationToken">
    /// Cancels the write. The cancellation is thrown as it comes, and a write cancelled after it was sent may still have been applied: the outcome is unknown
    /// and the caller reconciles, as after a <see cref="SelfieStorageException"/>.
    /// </param>
    /// <exception cref="ArgumentException">The path is not under the folder of the tenant of the scope, or the bytes are not an encrypted selfie.</exception>
    /// <exception cref="SelfieStorageException">
    /// Storage failed, refused or did not answer: the write may have been applied (<see cref="SelfieStorageException.MayHaveBeenApplied"/> is always true here).
    /// </exception>
    Task<SelfieBlobWrite> WriteOnceAsync(string path, ReadOnlyMemory<byte> ciphertext, Instant retainUntil, CancellationToken cancellationToken);

    /// <summary>
    /// The bytes of the blob at <paramref name="path"/> with the entity tag of the same answer, or null when there is no blob (<c>BlobNotFound</c>). A blob
    /// larger than an encrypted selfie is refused without reading more of it than that, whatever length its answer declares.
    /// </summary>
    /// <param name="path">The path of the blob, as the row keeps it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ArgumentException">The path is not under the folder of the tenant of the scope.</exception>
    /// <exception cref="InvalidDataException">The blob is larger than <see cref="SelfieBlobs.MaxCiphertextBytes"/>.</exception>
    /// <exception cref="SelfieStorageException">Storage failed or did not answer, or the container is not there.</exception>
    Task<SelfieBlobContent?> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the blob at <paramref name="path"/> (the retention of the selfie, D27), with its snapshots, only if it is the object of
    /// <paramref name="ifMatch"/> (<c>If-Match</c>): there is no deletion without a verified entity tag. Another object at the path is left as it is
    /// (<see cref="SelfieBlobDeletion.NotTheSameObject"/>). Only Storage saying <c>BlobNotFound</c> is <see cref="SelfieBlobDeletion.NotFound"/>; a container
    /// that is not there, or any answer that is not certain, throws. The caller decides first, under its fence, that the photo may go (its retention, no hold:
    /// D28).
    /// </summary>
    /// <param name="path">The path of the blob, as the row keeps it.</param>
    /// <param name="ifMatch">
    /// The entity tag of the object to delete, exactly as <see cref="WriteOnceAsync"/> (<see cref="SelfieBlobWriteOutcome.Created"/> or
    /// <see cref="SelfieBlobWriteOutcome.AlreadyStored"/>) or an authenticated <see cref="ReadAsync"/> gave it: never empty, never <c>*</c>.
    /// </param>
    /// <param name="cancellationToken">
    /// Cancels the deletion. The cancellation is thrown as it comes, and a deletion cancelled after it was sent may still have been applied: the caller
    /// reconciles.
    /// </param>
    /// <exception cref="ArgumentException">The path is not under the folder of the tenant of the scope, or there is no entity tag.</exception>
    /// <exception cref="SelfieStorageException">
    /// Storage failed, refused or did not answer, or the container is not there: the deletion may have been applied
    /// (<see cref="SelfieStorageException.MayHaveBeenApplied"/> is always true here).
    /// </exception>
    Task<SelfieBlobDeletion> DeleteAsync(string path, string ifMatch, CancellationToken cancellationToken);
}

/// <summary>What a write found (<see cref="ISelfieBlobStore.WriteOnceAsync"/>).</summary>
public enum SelfieBlobWriteOutcome
{
    /// <summary>The blob was written now.</summary>
    Created,

    /// <summary>The same bytes were already there: an earlier send of this write got through.</summary>
    AlreadyStored,

    /// <summary>Other bytes are there (another attempt, or not a selfie): left as they are, never overwritten, and nothing of them is given back.</summary>
    Conflict,
}

/// <summary>The answer to a write.</summary>
/// <param name="Outcome">What it found.</param>
/// <param name="ETag">
/// The entity tag of the object of this write: given only for <see cref="SelfieBlobWriteOutcome.Created"/> and
/// <see cref="SelfieBlobWriteOutcome.AlreadyStored"/>, whose bytes are the caller's. Never for <see cref="SelfieBlobWriteOutcome.Conflict"/>: the entity tag
/// of an object that is not the caller's must not be able to delete it.
/// </param>
public sealed record SelfieBlobWrite(SelfieBlobWriteOutcome Outcome, string? ETag)
{
    /// <summary>The entity tag of the object of this write; null exactly for <see cref="SelfieBlobWriteOutcome.Conflict"/>.</summary>
    public string? ETag { get; } = Outcome == SelfieBlobWriteOutcome.Conflict
        ? ETag is null ? null : throw new ArgumentException("A conflict never carries the entity tag of the object that is there.", nameof(ETag))
        : string.IsNullOrEmpty(ETag) ? throw new ArgumentException("A stored selfie carries its entity tag.", nameof(ETag)) : ETag;
}

/// <summary>The blob at a path, read whole (<see cref="ISelfieBlobStore.ReadAsync"/>).</summary>
/// <param name="Ciphertext">Its bytes.</param>
/// <param name="ETag">The entity tag of the same answer: the one to keep once <paramref name="Ciphertext"/> authenticates for its row.</param>
public sealed record SelfieBlobContent(byte[] Ciphertext, string ETag);

/// <summary>What a deletion found (<see cref="ISelfieBlobStore.DeleteAsync"/>).</summary>
public enum SelfieBlobDeletion
{
    /// <summary>The blob of the entity tag was deleted now.</summary>
    Deleted,

    /// <summary>Storage said there is no blob at the path (<c>BlobNotFound</c>).</summary>
    NotFound,

    /// <summary>The blob at the path is not the one of the entity tag given: it was left.</summary>
    NotTheSameObject,
}

/// <summary>
/// Blob Storage failed, did not answer in time, or refused (a container missing, a role missing): the operation did not end with an answer the caller can act
/// on, and it retries or reconciles it (the API answers 503). The message carries no path.
/// </summary>
/// <remarks>
/// <c>SUPUESTO:</c> a failure of a write or of a deletion always may have been applied (<see cref="MayHaveBeenApplied"/>): the client of Storage retries on
/// its own, so even a refusal with its answer (a 4xx) after those retries says nothing of an earlier send whose answer was lost, and the same holds for the
/// caller cancelling. Only a read, which changes nothing, says false.
/// </remarks>
public sealed class SelfieStorageException : Exception
{
    /// <summary>Creates the exception: the operation may have been applied.</summary>
    public SelfieStorageException()
        : this("Blob Storage did not complete the operation on the selfie.")
    {
    }

    /// <summary>Creates the exception with a message: the operation may have been applied.</summary>
    /// <param name="message">The message, without paths.</param>
    public SelfieStorageException(string message)
        : base(message)
    {
        MayHaveBeenApplied = true;
    }

    /// <summary>Creates the exception with a message and its cause: the operation may have been applied.</summary>
    /// <param name="message">The message, without paths.</param>
    /// <param name="innerException">The cause.</param>
    public SelfieStorageException(string message, Exception innerException)
        : base(message, innerException)
    {
        MayHaveBeenApplied = true;
    }

    /// <summary>Creates the exception for a failure of Storage.</summary>
    /// <param name="mayHaveBeenApplied">False only for a read; true for a write or a deletion.</param>
    /// <param name="innerException">The failure.</param>
    public SelfieStorageException(bool mayHaveBeenApplied, Exception innerException)
        : base(
            mayHaveBeenApplied
                ? "Blob Storage did not complete the operation on the selfie: it may have been applied, and is reconciled before anything else."
                : "Blob Storage did not complete the read of the selfie.",
            innerException)
    {
        MayHaveBeenApplied = mayHaveBeenApplied;
    }

    /// <summary>
    /// Whether the operation may have changed the container: true for every failure of a write or of a deletion, false only for a read. When true, the caller
    /// keeps its intention and reconciles (the same bytes again, or the same entity tag under the same fence) before it answers or forgets anything.
    /// </summary>
    public bool MayHaveBeenApplied { get; }
}
