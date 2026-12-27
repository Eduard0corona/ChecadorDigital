using Jornada.Application;
using Jornada.Infrastructure.Encryption;
using Jornada.Infrastructure.Selfies;
using Jornada.Modules.TimeTracking.Domain.Evidence;
using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Modules.TimeTracking.Evidence;

/// <summary>
/// The selfie of a punch at rest (05 §7.5, 06 ENT-PunchEvidence; BLK-F1-023 part 23b): encrypted with a CEK of its own sealed by the data key of the tenant
/// (<see cref="IObjectEncryptor"/>, ADR-004), stored once in the container <c>selfies</c> (<see cref="ISelfieBlobStore"/>), read back only when it decrypts
/// for its tenant, row and path and its SHA-256 is the one its row keeps, and deleted for its retention. Every operation first checks that the path is a
/// selfie path of the tenant of the scope in the exact form of 06 (<see cref="SelfieBlobPath.IsOf"/>), and refuses any other before it touches Storage
/// (05 §4.5 (6), TST-052). Nothing calls it before part 23c; it never logs the path, the photo or a key.
/// </summary>
/// <remarks>
/// Sealing and writing are two steps so that a write whose outcome is unknown is retried with the same bytes, which the store recognizes
/// (<see cref="SelfieBlobWriteOutcome.AlreadyStored"/>): a second sealing would give other bytes, and the first blob would stay without its CEK. The sealed
/// CEK and its <c>KeyVersion</c> live only in the row, never in the blob or its tags; 23c persists them, with the path and the hash, before the write.
/// </remarks>
internal sealed class SelfieEvidenceStore(ISelfieBlobStore blobs, IObjectEncryptor encryptor, ITenantContext tenantContext)
{
    /// <summary>The column that keeps the sealed CEK (06 <c>time.PunchEvidence.CekWrapped</c>, ENC): with the punch, it is the AAD of the CEK.</summary>
    public static readonly EncryptedColumn CekColumn = new(TimeTrackingModule.Schema, "PunchEvidence", "CekWrapped");

    /// <summary>
    /// Encrypts the photo to store (the JPEG after <c>SelfieMetadataStripper</c>, whose SHA-256 is <c>StoredSha256</c>) for the path of its evidence. Nothing
    /// reaches Storage.
    /// </summary>
    /// <param name="punchId">The punch of the evidence (06: the key of its row in the tenant).</param>
    /// <param name="path">Its <c>BlobPath</c> (<see cref="SelfieBlobPath.For"/>).</param>
    /// <param name="photo">The photo: from 1 byte to 2 MB (06 <c>CK_PunchEvidence_Size</c>).</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <exception cref="ArgumentException">The path is not a selfie path of the tenant of the scope, or the photo is empty or larger than 2 MB.</exception>
    public async Task<SealedSelfie> SealAsync(Guid punchId, string path, ReadOnlyMemory<byte> photo, CancellationToken cancellationToken)
    {
        Check(path);
        if (photo.IsEmpty || photo.Length > SelfieBlobs.MaxPlaintextBytes)
        {
            throw new ArgumentException($"A selfie has from 1 to {SelfieBlobs.MaxPlaintextBytes} bytes.", nameof(photo));
        }

        var encrypted = await encryptor.EncryptAsync(CekColumn, punchId, path, photo, cancellationToken).ConfigureAwait(false);
        return new SealedSelfie(path, encrypted.Ciphertext, encrypted.CekWrapped, encrypted.KeyVersion, photo.Length);
    }

    /// <summary>
    /// Writes a sealed selfie once, with the tag <c>retainUntil</c> of its row (<see cref="SelfieRetention.RetainUntil"/>). Retried after a
    /// <see cref="SelfieStorageException"/> or a cancellation with the same <paramref name="selfie"/>, it tells whether the first write got through; the
    /// entity tag to keep is the one of <see cref="SelfieBlobWriteOutcome.Created"/> or <see cref="SelfieBlobWriteOutcome.AlreadyStored"/>, and a
    /// <see cref="SelfieBlobWriteOutcome.Conflict"/> has none.
    /// </summary>
    /// <param name="selfie">What <see cref="SealAsync"/> gave.</param>
    /// <param name="retainUntil">The <c>RetainUntilUtc</c> of the evidence.</param>
    /// <param name="cancellationToken">Cancels the write; a cancelled write may still have been applied, and is reconciled.</param>
    public Task<SelfieBlobWrite> WriteAsync(SealedSelfie selfie, Instant retainUntil, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selfie);
        Check(selfie.Path);
        return blobs.WriteOnceAsync(selfie.Path, selfie.Ciphertext, retainUntil, cancellationToken);
    }

    /// <summary>
    /// The photo of an evidence in the clear, with the entity tag of the blob it came from, or null when its blob is not there; an
    /// <see cref="ObjectDecryptionException"/> when its row does not agree with itself (<paramref name="keyVersion"/> against <paramref name="cekWrapped"/>) or
    /// the blob does not decrypt for this tenant, punch and path or its SHA-256 is not <paramref name="storedSha256"/> (another attempt's object, changed
    /// bytes, a blob moved). The entity tag is given only with a photo that authenticated, so it is one a caller may keep for the deletion.
    /// </summary>
    /// <param name="punchId">The punch of the evidence.</param>
    /// <param name="path">Its <c>BlobPath</c>.</param>
    /// <param name="cekWrapped">Its <c>CekWrapped</c>.</param>
    /// <param name="keyVersion">Its <c>KeyVersion</c>.</param>
    /// <param name="storedSha256">Its <c>StoredSha256</c>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="ArgumentException">The path is not a selfie path of the tenant of the scope.</exception>
    public async Task<OpenedSelfie?> ReadAsync(
        Guid punchId, string path, ReadOnlyMemory<byte> cekWrapped, int keyVersion, ReadOnlyMemory<byte> storedSha256, CancellationToken cancellationToken)
    {
        Check(path);
        if (await blobs.ReadAsync(path, cancellationToken).ConfigureAwait(false) is not { } blob)
        {
            return null;
        }

        var photo = await encryptor.DecryptAsync(CekColumn, punchId, path, blob.Ciphertext, cekWrapped, keyVersion, storedSha256, cancellationToken).ConfigureAwait(false);
        return new OpenedSelfie(photo, blob.ETag);
    }

    /// <summary>
    /// Deletes the blob of an evidence (its retention, D27), only the object of <paramref name="eTag"/>; a blob that Storage says is not there is
    /// <see cref="SelfieBlobDeletion.NotFound"/>. The caller decides first, under its fence, that the photo may go.
    /// </summary>
    /// <param name="path">Its <c>BlobPath</c>.</param>
    /// <param name="eTag">The verified entity tag of its object (<see cref="ISelfieBlobStore.DeleteAsync"/>): required.</param>
    /// <param name="cancellationToken">Cancels the deletion; a cancelled deletion may still have been applied, and is reconciled.</param>
    /// <exception cref="ArgumentException">The path is not a selfie path of the tenant of the scope, or there is no entity tag.</exception>
    public Task<SelfieBlobDeletion> DeleteAsync(string path, string eTag, CancellationToken cancellationToken)
    {
        Check(path);
        return blobs.DeleteAsync(path, eTag, cancellationToken);
    }

    private void Check(string path)
    {
        var tenant = tenantContext.TenantId ?? throw new InvalidOperationException("The selfies are stored and read in the scope of their tenant.");
        if (!SelfieBlobPath.IsOf(path, tenant))
        {
            // The path is not put in the message: it carries the tenant.
            throw new ArgumentException("The path is not a selfie path of the tenant of the scope.", nameof(path));
        }
    }
}

/// <summary>A selfie encrypted for its evidence, ready to be written and to fill its row.</summary>
/// <param name="Path">Its <c>BlobPath</c>.</param>
/// <param name="Ciphertext">The bytes of its blob.</param>
/// <param name="CekWrapped">Its <c>CekWrapped</c> (65 bytes, 06 <c>vb(512)</c>).</param>
/// <param name="KeyVersion">Its <c>KeyVersion</c>.</param>
/// <param name="SizeBytes">Its <c>SizeBytes</c>: the photo in the clear.</param>
internal sealed record SealedSelfie(string Path, byte[] Ciphertext, byte[] CekWrapped, int KeyVersion, int SizeBytes);

/// <summary>The photo of an evidence that decrypted and matched its row.</summary>
/// <param name="Photo">The photo in the clear.</param>
/// <param name="ETag">The entity tag of the blob it was read from, in the same answer.</param>
internal sealed record OpenedSelfie(byte[] Photo, string ETag);
