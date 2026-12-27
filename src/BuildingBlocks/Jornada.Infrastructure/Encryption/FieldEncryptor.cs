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
            return Seal(key, plaintext, Aad(tenant, column, rowId));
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
        var (year, version) = KeyOf(value);
        var key = await keyRing.FindAsync(tenant, year, version, cancellationToken).ConfigureAwait(false);
        var plaintext = new byte[value.Length - HeaderSize - NonceSize - TagSize];
        try
        {
            Open(key, value, plaintext, Aad(tenant, column, rowId));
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

    /// <summary>
    /// Encrypts <paramref name="plaintext"/> under <paramref name="key"/> in the format of 06 §6: <c>0x01 ‖ keyYear(2) ‖ keyVersion(2) ‖ nonce(12) ‖ ciphertext ‖
    /// tag(16)</c>, with a random nonce. The values of the columns and the CEK of each blob (<see cref="ObjectEncryptor"/>) are sealed alike.
    /// </summary>
    internal static byte[] Seal(DataKey key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad)
    {
        var result = new byte[HeaderSize + NonceSize + plaintext.Length + TagSize];
        result[0] = FormatVersion;
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(1, sizeof(ushort)), checked((ushort)key.Year));
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(1 + sizeof(ushort), sizeof(ushort)), checked((ushort)key.Version));
        var nonce = result.AsSpan(HeaderSize, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key.Key, TagSize);
        aes.Encrypt(nonce, plaintext, result.AsSpan(HeaderSize + NonceSize, plaintext.Length), result.AsSpan(result.Length - TagSize), aad);
        return result;
    }

    /// <summary>The year and version of the data key that a value of <see cref="Seal"/> names; a <see cref="CryptographicException"/> for any other bytes.</summary>
    internal static (short Year, short Version) KeyOf(ReadOnlySpan<byte> value)
    {
        if (value.Length < HeaderSize + NonceSize + TagSize || value[0] != FormatVersion)
        {
            throw new CryptographicException($"The value is not one of IFieldEncryptor (format 0x{FormatVersion:x2}).");
        }

        var year = BinaryPrimitives.ReadUInt16BigEndian(value.Slice(1, sizeof(ushort)));
        var version = BinaryPrimitives.ReadUInt16BigEndian(value.Slice(1 + sizeof(ushort), sizeof(ushort)));

        // The index key never encrypts a value (06 §6): a value that names it was not written here.
        if (year == KeyRing.IndexKeyYear || year > short.MaxValue || version == 0 || version > short.MaxValue)
        {
            throw new CryptographicException($"The value names the data key {year}/{version}, which no value uses.");
        }

        return ((short)year, (short)version);
    }

    /// <summary>
    /// Decrypts a value of <see cref="Seal"/> (already read by <see cref="KeyOf"/>) into <paramref name="plaintext"/>, which is as long as the value minus its
    /// header, nonce and tag; an <see cref="AuthenticationTagMismatchException"/> when the bytes, the key or the AAD are not those it was sealed with.
    /// </summary>
    internal static void Open(DataKey key, ReadOnlySpan<byte> value, Span<byte> plaintext, ReadOnlySpan<byte> aad)
    {
        using var aes = new AesGcm(key.Key, TagSize);
        aes.Decrypt(value.Slice(HeaderSize, NonceSize), value[(HeaderSize + NonceSize)..^TagSize], value[^TagSize..], plaintext, aad);
    }

    /// <summary>06 §6: <c>tenantId|esquema.tabla|columna|rowId</c>, with the ids in their canonical form (lower case, with hyphens).</summary>
    internal static byte[] Aad(TenantId tenant, EncryptedColumn column, Guid rowId) =>
        StrictUtf8.GetBytes(FormattableString.Invariant($"{tenant.Value:D}|{column.AadName}|{rowId:D}"));

    private TenantId CurrentTenant() =>
        tenantContext.TenantId
        ?? throw new InvalidOperationException("Encrypting or decrypting a column needs a tenant scope: the data keys belong to one tenant (ADR-004).");
}
