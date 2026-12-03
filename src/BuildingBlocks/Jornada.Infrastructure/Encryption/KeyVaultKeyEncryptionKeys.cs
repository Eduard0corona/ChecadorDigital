using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Azure.Core;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Jornada.SharedKernel;

namespace Jornada.Infrastructure.Encryption;

/// <summary>
/// The KEK of each tenant in Key Vault (ADR-004, 06 §6): the RSA 3072 key of <see cref="TenantKekNames"/>, with which the app wraps a data key (RSA-OAEP-256) and asks
/// the vault to unwrap it, with the managed identity of the host (role <c>Key Vault Crypto User</c>, BLK-F0-008). The private key never leaves the vault.
/// The key itself is created with the tenant (onboarding, BLK-F1-002 part 2f); a tenant without it fails here instead of creating one.
/// </summary>
internal sealed partial class KeyVaultKeyEncryptionKeys : IKeyEncryptionKeys
{
    private readonly Uri _vault;
    private readonly Func<Uri, CryptographyClient> _clients;

    /// <summary>Uses the vault with the credential of the host.</summary>
    /// <param name="vault">The URI of the vault (<c>https://kv-….vault.azure.net/</c>).</param>
    /// <param name="credential">The managed identity of the host.</param>
    public KeyVaultKeyEncryptionKeys(Uri vault, TokenCredential credential)
        : this(vault, Clients(credential))
    {
    }

    /// <summary>Uses the vault through the clients that <paramref name="clients"/> gives for the id of a key (the tests see which key each call names).</summary>
    /// <param name="vault">The URI of the vault.</param>
    /// <param name="clients">The client of the operations on one key, by its id.</param>
    internal KeyVaultKeyEncryptionKeys(Uri vault, Func<Uri, CryptographyClient> clients)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(clients);
        _vault = vault;
        _clients = clients;
    }

    /// <inheritdoc />
    public async Task<WrappedDataKey> WrapAsync(TenantId tenant, byte[] dataKey, CancellationToken cancellationToken)
    {
        // Without a version the vault wraps with the current one of the key, and names it in the result.
        var client = _clients(KeyId(tenant, version: null));
        var result = await client.WrapKeyAsync(KeyWrapAlgorithm.RsaOaep256, dataKey, cancellationToken).ConfigureAwait(false);
        var version = new KeyVaultKeyIdentifier(new Uri(result.KeyId)).Version;
        if (version is null || !VersionPattern().IsMatch(version))
        {
            throw new CryptographicException("Key Vault did not name the version of the KEK that wrapped the data key.");
        }

        return new WrappedDataKey(result.EncryptedKey, version);
    }

    /// <inheritdoc />
    public async Task<byte[]> UnwrapAsync(TenantId tenant, WrappedDataKey wrapped, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wrapped);

        // The version comes from the database: it only ever names a version, never another path of the vault.
        if (!VersionPattern().IsMatch(wrapped.KekVersion))
        {
            throw new CryptographicException("The version of the KEK of the data key is not a version of Key Vault.");
        }

        var client = _clients(KeyId(tenant, wrapped.KekVersion));
        var result = await client.UnwrapKeyAsync(KeyWrapAlgorithm.RsaOaep256, wrapped.Key, cancellationToken).ConfigureAwait(false);
        return result.Key;
    }

    private static Func<Uri, CryptographyClient> Clients(TokenCredential credential)
    {
        ArgumentNullException.ThrowIfNull(credential);
        return keyId => new CryptographyClient(keyId, credential);
    }

    private Uri KeyId(TenantId tenant, string? version) =>
        new(_vault, version is null ? $"keys/{TenantKekNames.Of(tenant)}" : $"keys/{TenantKekNames.Of(tenant)}/{version}");

    // Key Vault names a version with 32 hexadecimal digits; KekKeyVersion is vc(64).
    [GeneratedRegex("^[0-9A-Za-z]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
