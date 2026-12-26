using System.Security.Cryptography;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// Envelope encryption of the blobs (ADR-004 point 4, 06 §6: "Blobs: CEK aleatoria por objeto envuelta con la DEK"): every object is encrypted with
/// AES-256-GCM under a content-encryption key (CEK) of its own, random and never reused, and that CEK is sealed with the data key (DEK) of the tenant and year
/// of the key ring, in the format and with the AAD of the columns (06 §6), for its column <c>CekWrapped</c>. Works in the tenant of the current
/// scope: without one, every method throws. The bytes it returns are what is stored; nothing of the plaintext, of a key or of the image is ever logged or put
/// in an exception.
/// </summary>
public interface IObjectEncryptor
{
    /// <summary>
    /// Encrypts one object for the blob at <paramref name="blobPath"/> of one row: <c>0x01 ‖ nonce(12) ‖ ciphertext ‖ tag(16)</c> with AAD
    /// <c>jornada-object/v1|tenantId|blobPath</c>, and its CEK sealed as a value of <paramref name="cekColumn"/> of the row <paramref name="rowId"/>
    /// (<c>0x01 ‖ keyYear(2) ‖ keyVersion(2) ‖ nonce(12) ‖ CEK(32) ‖ tag(16)</c>, AAD <c>tenantId|esquema.tabla|columna|rowId</c>).
    /// </summary>
    /// <param name="cekColumn">The column that keeps the sealed CEK (<c>time.PunchEvidence.CekWrapped</c>).</param>
    /// <param name="rowId">The id of the row that keeps it (the <c>PunchId</c> of the evidence).</param>
    /// <param name="blobPath">The path of the blob, as its row keeps it (<c>selfies/{tenantId}/…</c>).</param>
    /// <param name="plaintext">The object in the clear: at least one byte.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The ciphertext of the blob, the sealed CEK and the version of the data key that sealed it.</returns>
    Task<EncryptedObject> EncryptAsync(EncryptedColumn cekColumn, Guid rowId, string blobPath, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken);

    /// <summary>
    /// Decrypts an object of <see cref="EncryptAsync"/> read from the same blob path, with the CEK of the same column of the same row of the same tenant, and
    /// checks, in constant time, that the SHA-256 of what it decrypted is <paramref name="expectedSha256"/>. Before it asks the key ring for anything, the
    /// <paramref name="keyVersion"/> of the row must be the version that the header of <paramref name="cekWrapped"/> names
    /// (<see cref="ObjectDecryptionFailure.KeyVersionMismatch"/>). Any other place, any change to the bytes, a row whose columns do not agree, or a plaintext
    /// with another hash throws an <see cref="ObjectDecryptionException"/> and returns nothing. A failure of Key Vault is thrown as it comes: the caller may
    /// retry it.
    /// </summary>
    /// <param name="cekColumn">The column the sealed CEK was read from.</param>
    /// <param name="rowId">The id of the row it was read from.</param>
    /// <param name="blobPath">The path the object was read from.</param>
    /// <param name="ciphertext">The bytes of the blob.</param>
    /// <param name="cekWrapped">The sealed CEK of the row (its column <c>CekWrapped</c>: the only place it is kept, never the blob, its tags or a log).</param>
    /// <param name="keyVersion">The <c>KeyVersion</c> of the same row.</param>
    /// <param name="expectedSha256">The SHA-256 of the plaintext that the row keeps (<c>StoredSha256</c>): 32 bytes.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>The object in the clear.</returns>
    Task<byte[]> DecryptAsync(
        EncryptedColumn cekColumn,
        Guid rowId,
        string blobPath,
        ReadOnlyMemory<byte> ciphertext,
        ReadOnlyMemory<byte> cekWrapped,
        int keyVersion,
        ReadOnlyMemory<byte> expectedSha256,
        CancellationToken cancellationToken);
}

/// <summary>An object encrypted by <see cref="IObjectEncryptor"/>.</summary>
/// <param name="Ciphertext">The bytes of the blob.</param>
/// <param name="CekWrapped">The sealed CEK, for the column <c>CekWrapped</c> (65 bytes: 06 <c>vb(512)</c>).</param>
/// <param name="KeyVersion">The version of the data key that sealed the CEK, for the column <c>KeyVersion</c> (its year is in the CEK, as in every value of 06 §6).</param>
public sealed record EncryptedObject(byte[] Ciphertext, byte[] CekWrapped, int KeyVersion);

/// <summary>Why an object did not decrypt (<see cref="ObjectDecryptionException"/>).</summary>
public enum ObjectDecryptionFailure
{
    /// <summary>The bytes of the blob or of the sealed CEK are not in their format, or name a data key that no value uses.</summary>
    Malformed,

    /// <summary>The <c>KeyVersion</c> of the row is not the version of the data key that its sealed CEK names: the row does not agree with itself.</summary>
    KeyVersionMismatch,

    /// <summary>The tenant has no data key of the year and version that the sealed CEK names.</summary>
    UnknownKey,

    /// <summary>The CEK or the object do not authenticate: changed bytes, another key, or another tenant, row or path.</summary>
    NotAuthentic,

    /// <summary>The object authenticated but its SHA-256 is not the one the row keeps.</summary>
    HashMismatch,
}

/// <summary>
/// An object that does not decrypt (fails closed: nothing of it is returned). The message says only which check failed: no plaintext, no key, no bytes of
/// the image and no path.
/// </summary>
public sealed class ObjectDecryptionException : CryptographicException
{
    /// <summary>Creates the exception for an object that does not authenticate.</summary>
    public ObjectDecryptionException()
        : this(ObjectDecryptionFailure.NotAuthentic)
    {
    }

    /// <summary>Creates the exception for an object that does not authenticate, with a message.</summary>
    /// <param name="message">The message, without plaintext, keys or paths.</param>
    public ObjectDecryptionException(string message)
        : base(message)
    {
        Failure = ObjectDecryptionFailure.NotAuthentic;
    }

    /// <summary>Creates the exception for an object that does not authenticate, with a message and its cause.</summary>
    /// <param name="message">The message, without plaintext, keys or paths.</param>
    /// <param name="innerException">The cause.</param>
    public ObjectDecryptionException(string message, Exception innerException)
        : base(message, innerException)
    {
        Failure = ObjectDecryptionFailure.NotAuthentic;
    }

    /// <summary>Creates the exception for the check that failed.</summary>
    /// <param name="failure">Which one.</param>
    /// <param name="innerException">The failure of the cipher or of the key ring, if any.</param>
    public ObjectDecryptionException(ObjectDecryptionFailure failure, Exception? innerException = null)
        : base(MessageOf(failure), innerException)
    {
        Failure = failure;
    }

    /// <summary>Which check failed.</summary>
    public ObjectDecryptionFailure Failure { get; }

    private static string MessageOf(ObjectDecryptionFailure failure) => failure switch
    {
        ObjectDecryptionFailure.Malformed => "The encrypted object or its sealed key is not in the format of the encryption of the blobs.",
        ObjectDecryptionFailure.KeyVersionMismatch => "The key version of the row is not the one its sealed key names.",
        ObjectDecryptionFailure.UnknownKey => "The tenant has no data key that unseals the key of the object.",
        ObjectDecryptionFailure.NotAuthentic => "The encrypted object or its sealed key does not authenticate for this tenant, row and path.",
        _ => "The decrypted object is not the one its row describes.",
    };
}
