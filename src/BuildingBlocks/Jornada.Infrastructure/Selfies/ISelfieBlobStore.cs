using NodaTime;

namespace Jornada.Infrastructure.Selfies;

/// <summary>
/// The encrypted selfies in the private container <c>selfies</c> of Blob Storage (05 §7.5, §13.5; 06 ENT-PunchEvidence; BLK-F1-023 part 23b). It keeps
/// opaque ciphertext of <see cref="Encryption.IObjectEncryptor"/>, never an image in the clear, at the path its row keeps
/// (<c>selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin</c>), with the index tag <c>retainUntil</c> and no metadata. Every operation is of the tenant of the
/// scope and refuses a path outside <c>selfies/{tenantId}/</c> of that tenant before it reaches the service (05 §4.5 (6), TST-052); the exact form of the
/// path is checked by its owner, TimeTracking, before it calls here. A failure of Storage is a <see cref="SelfieStorageException"/>: the caller retries, and
/// never takes it for a success. Nothing of the path or of the content is logged.
/// </summary>
public interface ISelfieBlobStore
{
    /// <summary>
    /// Writes <paramref name="ciphertext"/> at <paramref name="path"/> in one request, only if there is no blob there (<c>If-None-Match: *</c>), with its MD5 for
    /// the service to check and the tag <c>retainUntil</c>. When a blob is already there it is never overwritten: it is read and compared byte by byte with
    /// <paramref name="ciphertext"/>, so a write whose answer was lost and that the client of Storage, or the caller, sends again with the same bytes ends as
    /// <see cref="SelfieBlobWriteOutcome.AlreadyStored"/>, and other bytes as <see cref="SelfieBlobWriteOutcome.Conflict"/>. Only those two and
    /// <see cref="SelfieBlobWriteOutcome.Created"/> are answers; anything uncertain throws.
    /// </summary>
    /// <param name="path">The path of the blob, as the row keeps it.</param>
    /// <param name="ciphertext">An object of <see cref="Encryption.IObjectEncryptor"/>: from its first byte, the version of its format.</param>
    /// <param name="retainUntil">The <c>RetainUntilUtc</c> of the row, for the tag (rounded up to the millisecond).</param>
    /// <param name="cancellationToken">Cancels the write; a write cancelled after it was sent may still have been applied.</param>
    /// <exception cref="ArgumentException">The path is not under the folder of the tenant of the scope, or the bytes are not an encrypted selfie.</exception>
    /// <exception cref="SelfieStorageException">Storage failed or did not answer: the write may have been applied (<see cref="SelfieStorageException.MayHaveBeenApplied"/>).</exception>
    Task<SelfieBlobWrite> WriteOnceAsync(string path, ReadOnlyMemory<byte> ciphertext, Instant retainUntil, CancellationToken cancellationToken);

    /// <summary>The bytes of the blob at <paramref name="path"/>, or null when there is none. A blob larger than an encrypted selfie is refused unread.</summary>
    /// <param name="path">The path of the blob, as the row keeps it.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ArgumentException">The path is not under the folder of the tenant of the scope.</exception>
    /// <exception cref="InvalidDataException">The blob is larger than <see cref="SelfieBlobs.MaxCiphertextBytes"/>.</exception>
    /// <exception cref="SelfieStorageException">Storage failed or did not answer, or the container is not there.</exception>
    Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the blob at <paramref name="path"/> (the retention of the selfie, D27), with its snapshots. With <paramref name="ifMatch"/>, only the blob of
    /// that entity tag: another object at the path is left as it is (<see cref="SelfieBlobDeletion.NotTheSameObject"/>). A blob already gone is
    /// <see cref="SelfieBlobDeletion.NotFound"/>, so a retry finds nothing to do. The caller decides first that the photo may go (its retention, no hold: D28).
    /// </summary>
    /// <param name="path">The path of the blob, as the row keeps it.</param>
    /// <param name="ifMatch">The entity tag the blob was written with, when the caller kept it.</param>
    /// <param name="cancellationToken">Cancels the deletion.</param>
    /// <exception cref="ArgumentException">The path is not under the folder of the tenant of the scope.</exception>
    /// <exception cref="SelfieStorageException">Storage failed or did not answer, or the container is not there.</exception>
    Task<SelfieBlobDeletion> DeleteAsync(string path, string? ifMatch, CancellationToken cancellationToken);
}

/// <summary>What a write found (<see cref="ISelfieBlobStore.WriteOnceAsync"/>).</summary>
public enum SelfieBlobWriteOutcome
{
    /// <summary>The blob was written now.</summary>
    Created,

    /// <summary>The same bytes were already there: an earlier send of this write got through.</summary>
    AlreadyStored,

    /// <summary>Other bytes are there (another attempt): left as they are, never overwritten.</summary>
    Conflict,
}

/// <summary>The answer to a write.</summary>
/// <param name="Outcome">What it found.</param>
/// <param name="ETag">The entity tag of the blob that is at the path (the one written, or the one that was there).</param>
public sealed record SelfieBlobWrite(SelfieBlobWriteOutcome Outcome, string ETag);

/// <summary>What a deletion found (<see cref="ISelfieBlobStore.DeleteAsync"/>).</summary>
public enum SelfieBlobDeletion
{
    /// <summary>The blob was deleted now.</summary>
    Deleted,

    /// <summary>There was no blob at the path.</summary>
    NotFound,

    /// <summary>The blob at the path is not the one of the entity tag given: it was left.</summary>
    NotTheSameObject,
}

/// <summary>
/// Blob Storage failed, did not answer in time, or refused for a reason that is not the request's (a container missing, a role missing): the operation did
/// not end with an answer the caller can act on, and it may retry it (the API answers 503). The message carries no path.
/// </summary>
public sealed class SelfieStorageException : Exception
{
    /// <summary>Creates the exception.</summary>
    public SelfieStorageException()
        : this("Blob Storage did not complete the operation on the selfie.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message, without paths.</param>
    public SelfieStorageException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and its cause.</summary>
    /// <param name="message">The message, without paths.</param>
    /// <param name="innerException">The cause.</param>
    public SelfieStorageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception for a failure of Storage.</summary>
    /// <param name="mayHaveBeenApplied">Whether a write may have reached the blob anyway.</param>
    /// <param name="innerException">The failure.</param>
    public SelfieStorageException(bool mayHaveBeenApplied, Exception innerException)
        : base(
            mayHaveBeenApplied
                ? "Blob Storage did not answer the operation on the selfie: it may have been applied, and is retried with the same bytes."
                : "Blob Storage refused or failed the operation on the selfie.",
            innerException)
    {
        MayHaveBeenApplied = mayHaveBeenApplied;
    }

    /// <summary>Whether a write may have been applied: retrying it with the same bytes tells (<see cref="SelfieBlobWriteOutcome.AlreadyStored"/>).</summary>
    public bool MayHaveBeenApplied { get; }
}
