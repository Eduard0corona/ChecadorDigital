using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// The KEKs of Development and of the tests, without Key Vault: the KEK of each tenant is derived with HKDF-SHA256 from a root key that lives only in this
/// process (random, unless the developer configures <c>Encryption:LocalRootKey</c> with user secrets), and wraps with AES-256-GCM. Never outside Development
/// (<see cref="Microsoft.Extensions.DependencyInjection.EncryptionServiceCollectionExtensions"/>). The version of the KEK is a fingerprint of the root key, so a
/// data key wrapped under another root fails with a clear error instead of an authentication failure.
/// </summary>
internal sealed class LocalKeyEncryptionKeys : IKeyEncryptionKeys
{
    /// <summary>The size of the root key.</summary>
    public const int RootKeySize = 32;

    /// <summary>The prefix of the version of every local KEK.</summary>
    public const string VersionPrefix = "local-";

    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _root;

    /// <summary>Uses the given root key, or a random one that dies with the process.</summary>
    /// <param name="rootKey">32 bytes, or null.</param>
    public LocalKeyEncryptionKeys(byte[]? rootKey = null)
    {
        if (rootKey is not null && rootKey.Length != RootKeySize)
        {
            throw new ArgumentException($"The local root key is {RootKeySize} bytes long.", nameof(rootKey));
        }

        _root = rootKey is null ? RandomNumberGenerator.GetBytes(RootKeySize) : [.. rootKey];
        Version = VersionPrefix + Convert.ToHexStringLower(HMACSHA256.HashData(_root, "jornada-local-kek-version"u8).AsSpan(0, 8));
    }

    /// <summary>The version that every key wrapped here carries.</summary>
    public string Version { get; }

    /// <inheritdoc />
    public Task<WrappedDataKey> WrapAsync(TenantId tenant, byte[] dataKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataKey);
        var kek = Kek(tenant);
        try
        {
            var wrapped = new byte[NonceSize + dataKey.Length + TagSize];
            RandomNumberGenerator.Fill(wrapped.AsSpan(0, NonceSize));
            using var aes = new AesGcm(kek, TagSize);
            aes.Encrypt(wrapped.AsSpan(0, NonceSize), dataKey, wrapped.AsSpan(NonceSize, dataKey.Length), wrapped.AsSpan(wrapped.Length - TagSize), Aad(tenant));
            return Task.FromResult(new WrappedDataKey(wrapped, Version));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    /// <inheritdoc />
    public Task<byte[]> UnwrapAsync(TenantId tenant, WrappedDataKey wrapped, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wrapped);
        if (!string.Equals(wrapped.KekVersion, Version, StringComparison.Ordinal))
        {
            throw new CryptographicException(
                $"The data key was wrapped by the KEK {wrapped.KekVersion}, not by the local KEK of this process ({Version}): it was created by another process "
                + "with another root key. Configure the same Encryption:LocalRootKey, or start from an empty database.");
        }

        if (wrapped.Key.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The wrapped data key is too short.");
        }

        var kek = Kek(tenant);
        try
        {
            var key = new byte[wrapped.Key.Length - NonceSize - TagSize];
            using var aes = new AesGcm(kek, TagSize);
            aes.Decrypt(wrapped.Key.AsSpan(0, NonceSize), wrapped.Key.AsSpan(NonceSize, key.Length), wrapped.Key.AsSpan(wrapped.Key.Length - TagSize), key, Aad(tenant));
            return Task.FromResult(key);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    private static byte[] Aad(TenantId tenant) => Encoding.UTF8.GetBytes(tenant.Value.ToString("D", CultureInfo.InvariantCulture));

    private byte[] Kek(TenantId tenant) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, _root, RootKeySize, salt: [], info: Encoding.UTF8.GetBytes("jornada-local-kek|" + tenant.Value.ToString("D", CultureInfo.InvariantCulture)));
}
