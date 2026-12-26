using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// The envelope encryption of the blobs (ADR-004 point 4, 06 §6) over the data keys of <see cref="IKeyRing"/>: a random CEK per object, AES-256-GCM over the
/// object and the CEK sealed by <see cref="FieldEncryptor.Seal"/> as a value of its column. The tenant is the one of the scope.
/// </summary>
/// <remarks>
/// The format of the object, <c>0x01 ‖ nonce(12) ‖ ciphertext ‖ tag(16)</c> (29 bytes more than the plaintext): the version first, so a reader knows how to
/// read the rest before anything else, and inside the AAD too, so a changed version never decrypts; a random nonce of 96 bits (the size NIST SP 800-38D
/// recommends for GCM; the key is new for every object, so a nonce never repeats under one key); then the ciphertext and the tag, in the order of the values
/// of 06 §6 and of the output of an AEAD (RFC 5116 §2.1). No key header, unlike a value of 06 §6: the key of the object is its CEK, which the row names
/// through <c>CekWrapped</c>, whose own header names the data key.
/// <para>
/// <c>SUPUESTO:</c> the AAD of the object is <c>jornada-object/v1|tenantId|blobPath</c> (the version of the format, the tenant and the path the row keeps), and
/// the row is bound through the CEK, sealed as a value of 06 §6 with AAD <c>tenantId|esquema.tabla|columna|rowId</c> (for a selfie
/// <c>tenantId|time.PunchEvidence|CekWrapped|punchId</c>). A blob copied to another path or tenant does not decrypt; a CEK copied to another row, or to
/// another tenant, does not unseal; so the blob and the CEK of one punch, copied together to another, decrypt nothing.
/// </para>
/// </remarks>
internal sealed class ObjectEncryptor(IKeyRing keyRing, ITenantContext tenantContext) : IObjectEncryptor
{
    /// <summary>The first byte of every object: the version of the format.</summary>
    public const byte FormatVersion = 0x01;

    /// <summary>The nonce of AES-GCM: random for every object.</summary>
    public const int NonceSize = 12;

    /// <summary>The tag of AES-GCM.</summary>
    public const int TagSize = 16;

    /// <summary>The bytes an object takes besides its plaintext.</summary>
    public const int Overhead = 1 + NonceSize + TagSize;

    /// <summary>The size of a CEK: AES-256.</summary>
    public const int CekSize = 32;

    /// <summary>The size of a sealed CEK: a value of 06 §6 of 32 bytes.</summary>
    public const int CekWrappedSize = FieldEncryptor.HeaderSize + FieldEncryptor.NonceSize + CekSize + FieldEncryptor.TagSize;

    /// <summary>The longest path of a blob (06 <c>BlobPath vc(200)</c>).</summary>
    public const int MaxBlobPathLength = 200;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <inheritdoc />
    public async Task<EncryptedObject> EncryptAsync(
        EncryptedColumn cekColumn, Guid rowId, string blobPath, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cekColumn);
        CheckPath(blobPath);
        if (plaintext.IsEmpty)
        {
            throw new ArgumentException("An encrypted object has at least one byte.", nameof(plaintext));
        }

        var tenant = CurrentTenant();
        var key = await keyRing.CurrentAsync(tenant, cancellationToken).ConfigureAwait(false);
        var cek = RandomNumberGenerator.GetBytes(CekSize);
        try
        {
            var ciphertext = new byte[Overhead + plaintext.Length];
            ciphertext[0] = FormatVersion;
            var nonce = ciphertext.AsSpan(1, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using (var aes = new AesGcm(cek, TagSize))
            {
                aes.Encrypt(nonce, plaintext.Span, ciphertext.AsSpan(1 + NonceSize, plaintext.Length), ciphertext.AsSpan(ciphertext.Length - TagSize), Aad(tenant, blobPath));
            }

            var cekWrapped = FieldEncryptor.Seal(key, cek, FieldEncryptor.Aad(tenant, cekColumn, rowId));
            return new EncryptedObject(ciphertext, cekWrapped, key.Version);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cek);
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> DecryptAsync(
        EncryptedColumn cekColumn,
        Guid rowId,
        string blobPath,
        ReadOnlyMemory<byte> ciphertext,
        ReadOnlyMemory<byte> cekWrapped,
        int keyVersion,
        ReadOnlyMemory<byte> expectedSha256,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cekColumn);
        CheckPath(blobPath);
        if (expectedSha256.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("The SHA-256 of an object is 32 bytes.", nameof(expectedSha256));
        }

        var tenant = CurrentTenant();
        if (ciphertext.Length <= Overhead || ciphertext.Span[0] != FormatVersion || cekWrapped.Length != CekWrappedSize)
        {
            throw new ObjectDecryptionException(ObjectDecryptionFailure.Malformed);
        }

        short year, version;
        try
        {
            (year, version) = FieldEncryptor.KeyOf(cekWrapped.Span);
        }
        catch (CryptographicException exception)
        {
            throw new ObjectDecryptionException(ObjectDecryptionFailure.Malformed, exception);
        }

        // The row keeps the version beside the sealed CEK (06 KeyVersion; its year is only in the header): when they disagree, one of the two is not what was
        // written, and nothing is unsealed, nor is the key ring asked, on the word of either.
        if (version != keyVersion)
        {
            throw new ObjectDecryptionException(ObjectDecryptionFailure.KeyVersionMismatch);
        }

        DataKey key;
        try
        {
            key = await keyRing.FindAsync(tenant, year, version, cancellationToken).ConfigureAwait(false);
        }
        catch (CryptographicException exception)
        {
            // The key ring has no such key, or the one it has is not a key of AES-256: nothing unseals the CEK. Key Vault failing is not this, and is thrown as it comes.
            throw new ObjectDecryptionException(ObjectDecryptionFailure.UnknownKey, exception);
        }

        var cek = new byte[CekSize];
        var plaintext = new byte[ciphertext.Length - Overhead];
        var verified = false;
        try
        {
            FieldEncryptor.Open(key, cekWrapped.Span, cek, FieldEncryptor.Aad(tenant, cekColumn, rowId));
            using (var aes = new AesGcm(cek, TagSize))
            {
                var bytes = ciphertext.Span;
                aes.Decrypt(bytes.Slice(1, NonceSize), bytes[(1 + NonceSize)..^TagSize], bytes[^TagSize..], plaintext, Aad(tenant, blobPath));
            }

            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(plaintext), expectedSha256.Span))
            {
                throw new ObjectDecryptionException(ObjectDecryptionFailure.HashMismatch);
            }

            verified = true;
            return plaintext;
        }
        catch (CryptographicException exception) when (exception is not ObjectDecryptionException)
        {
            throw new ObjectDecryptionException(ObjectDecryptionFailure.NotAuthentic, exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cek);
            if (!verified)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    /// <summary>The AAD of an object: <c>jornada-object/v1|tenantId|blobPath</c>, with the tenant in its canonical form (lower case, with hyphens).</summary>
    internal static byte[] Aad(TenantId tenant, string blobPath) =>
        StrictUtf8.GetBytes(FormattableString.Invariant($"jornada-object/v{FormatVersion}|{tenant.Value:D}|{blobPath}"));

    private static void CheckPath(string blobPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobPath);
        if (blobPath.Length > MaxBlobPathLength)
        {
            throw new ArgumentException($"The path of a blob has at most {MaxBlobPathLength} characters.", nameof(blobPath));
        }
    }

    private TenantId CurrentTenant() =>
        tenantContext.TenantId
        ?? throw new InvalidOperationException("Encrypting or decrypting a blob needs a tenant scope: the data keys belong to one tenant (ADR-004).");
}
