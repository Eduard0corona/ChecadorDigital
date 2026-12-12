using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Jornada.Application;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// AES-256-GCM over the data keys of <see cref="IKeyRing"/>, in the format and with the AAD of 06 §6, and the blind indexes of the same section. The tenant is
/// the one of the scope, the same one that row-level security sees.
/// </summary>
internal sealed class FieldEncryptor(IKeyRing keyRing, ITenantContext tenantContext) : IFieldEncryptor
{
    /// <summary>The first byte of every value: the version of the format.</summary>
    public const byte FormatVersion = 0x01;

    /// <summary>The version, the year and the version of the key.</summary>
    public const int HeaderSize = 1 + sizeof(ushort) + sizeof(ushort);

    /// <summary>The nonce of AES-GCM: random for every value.</summary>
    public const int NonceSize = 12;

    /// <summary>The tag of AES-GCM.</summary>
    public const int TagSize = 16;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <inheritdoc />
    public async Task<byte[]> EncryptAsync(EncryptedColumn column, Guid rowId, string value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(value);
        var tenant = CurrentTenant();
        var key = await keyRing.CurrentAsync(tenant, cancellationToken).ConfigureAwait(false);

        var plaintext = StrictUtf8.GetBytes(value);
        try
        {
            var result = new byte[HeaderSize + NonceSize + plaintext.Length + TagSize];
            result[0] = FormatVersion;
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(1, sizeof(ushort)), checked((ushort)key.Year));
            BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(1 + sizeof(ushort), sizeof(ushort)), checked((ushort)key.Version));
            var nonce = result.AsSpan(HeaderSize, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(key.Key, TagSize);
            aes.Encrypt(nonce, plaintext, result.AsSpan(HeaderSize + NonceSize, plaintext.Length), result.AsSpan(result.Length - TagSize), Aad(tenant, column, rowId));
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public async Task<string> DecryptAsync(EncryptedColumn column, Guid rowId, byte[] value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(value);
        var tenant = CurrentTenant();
        if (value.Length < HeaderSize + NonceSize + TagSize || value[0] != FormatVersion)
        {
            throw new CryptographicException($"The value is not one of IFieldEncryptor (format 0x{FormatVersion:x2}).");
        }

        var year = BinaryPrimitives.ReadUInt16BigEndian(value.AsSpan(1, sizeof(ushort)));
        var version = BinaryPrimitives.ReadUInt16BigEndian(value.AsSpan(1 + sizeof(ushort), sizeof(ushort)));

        // The index key never encrypts a value (06 §6): a value that names it was not written here.
        if (year == KeyRing.IndexKeyYear || year > short.MaxValue || version == 0 || version > short.MaxValue)
        {
            throw new CryptographicException($"The value names the data key {year}/{version}, which no value uses.");
        }

        var key = await keyRing.FindAsync(tenant, (short)year, (short)version, cancellationToken).ConfigureAwait(false);
        var ciphertext = value.AsSpan(HeaderSize + NonceSize, value.Length - HeaderSize - NonceSize - TagSize);
        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key.Key, TagSize);
            aes.Decrypt(value.AsSpan(HeaderSize, NonceSize), ciphertext, value.AsSpan(value.Length - TagSize), plaintext, Aad(tenant, column, rowId));
            return StrictUtf8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public async Task<byte[]> BlindIndexAsync(EncryptedColumn indexColumn, string normalizedValue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(indexColumn);
        ArgumentNullException.ThrowIfNull(normalizedValue);
        var tenant = CurrentTenant();
        var key = await keyRing.IndexKeyAsync(tenant, cancellationToken).ConfigureAwait(false);

        var indexKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key.Key, KeyRing.KeySize, salt: [], info: StrictUtf8.GetBytes("blind-index|" + indexColumn.AadName));
        var data = StrictUtf8.GetBytes(normalizedValue);
        try
        {
            return HMACSHA256.HashData(indexKey, data);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(indexKey);
            CryptographicOperations.ZeroMemory(data);
        }
    }

    /// <summary>06 §6: <c>tenantId|esquema.tabla|columna|rowId</c>, with the ids in their canonical form (lower case, with hyphens).</summary>
    internal static byte[] Aad(TenantId tenant, EncryptedColumn column, Guid rowId) =>
        StrictUtf8.GetBytes(FormattableString.Invariant($"{tenant.Value:D}|{column.AadName}|{rowId:D}"));

    private TenantId CurrentTenant() =>
        tenantContext.TenantId
        ?? throw new InvalidOperationException("Encrypting or decrypting a column needs a tenant scope: the data keys belong to one tenant (ADR-004).");
}
