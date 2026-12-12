using System.Security.Cryptography;
using Azure.Core;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Jornada.Verifier;
using NodaTime;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The keys of the signature of the manifests in Key Vault (05 §5.7, SEC-054; ADR-IMP-011): each <c>kid</c> is the EC P-256 key of the vault with that
/// name (<c>export-signing-v{n}</c>, created by Bicep), reached with the managed identity of the host (role <c>Key Vault Crypto User</c>: <c>keys/read</c>
/// and <c>keys/sign/action</c>). The vault signs the digest with ES256 and the private key never leaves it; the public keys are read from the vault and
/// kept in memory for <see cref="CacheLifetime"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each published key must be EC P-256, not exportable and with exactly one version: a second version of a name would be another public key under the
/// same <c>kid</c>, and every package signed before would stop verifying (SUPUESTO, ADR-IMP-011 question 2). A key out of that form fails the read of
/// all of them, so nothing is published nor signed until it is fixed. The signature is asked of that same version, never of the current one of the name,
/// and it is verified with the published key before it is returned.
/// </para>
/// <para>
/// Nothing here writes a log: the messages of the exceptions name the <c>kid</c> only, never key material nor a signature.
/// </para>
/// </remarks>
internal sealed class KeyVaultManifestKeys : ManifestKeys, IDisposable
{
    /// <summary>
    /// How long the public keys read from the vault are kept: the JWK Set is public and anonymous, so the vault is read at most once in this time on each
    /// instance, whatever the traffic. SUPUESTO: 5 minutes, the <c>max-age</c> of <c>/.well-known/jwks.json</c> too.
    /// </summary>
    public static readonly Duration CacheLifetime = Duration.FromMinutes(5);

    private const int CoordinateSize = 32;

    private readonly KeyClient _vault;
    private readonly Func<Uri, CryptographyClient> _clients;
    private readonly IClock _clock;
    private readonly SemaphoreSlim _reading = new(1, 1);
    private Published? _published;

    /// <summary>Uses the vault with the credential of the host.</summary>
    /// <param name="vault">The URI of the vault (<c>https://kv-….vault.azure.net/</c>).</param>
    /// <param name="credential">The managed identity of the host.</param>
    /// <param name="options">The names of the keys.</param>
    /// <param name="clock">The clock of the cache.</param>
    public KeyVaultManifestKeys(Uri vault, TokenCredential credential, ManifestSigningOptions options, IClock clock)
        : this(new KeyClient(vault, credential), keyId => new CryptographyClient(keyId, credential), options, clock)
    {
    }

    /// <summary>Uses the vault through the given clients (the tests see which key and which version each call names).</summary>
    /// <param name="vault">The client of the keys of the vault: their public part and their versions.</param>
    /// <param name="clients">The client of the operations on one version of a key, by its id.</param>
    /// <param name="options">The names of the keys.</param>
    /// <param name="clock">The clock of the cache.</param>
    internal KeyVaultManifestKeys(KeyClient vault, Func<Uri, CryptographyClient> clients, ManifestSigningOptions options, IClock clock)
        : base(options)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(clock);
        _vault = vault;
        _clients = clients;
        _clock = clock;
    }

    /// <inheritdoc />
    public override async Task<JwksV1> GetAsync(CancellationToken cancellationToken) =>
        (await PublishedAsync(cancellationToken).ConfigureAwait(false)).Jwks;

    /// <inheritdoc />
    public override async Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken)
    {
        var published = await PublishedAsync(cancellationToken).ConfigureAwait(false);
        var digest = ManifestSignatureV1.SigningDigest(ActiveKid, manifest.Span);
        var result = await _clients(published.ActiveKeyId).SignAsync(SignatureAlgorithm.ES256, digest, cancellationToken).ConfigureAwait(false);
        return Verified(new ManifestSignatureV1(ActiveKid, result.Signature), manifest, published.Jwks);
    }

    /// <inheritdoc />
    public void Dispose() => _reading.Dispose();

    /// <summary>The published keys, from the cache while they are fresh; one read of the vault at a time.</summary>
    private async Task<Published> PublishedAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _published) is { } fresh && fresh.ExpiresAt > _clock.GetCurrentInstant())
        {
            return fresh;
        }

        await _reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = _clock.GetCurrentInstant();
            if (_published is { } read && read.ExpiresAt > now)
            {
                return read;
            }

            var published = await ReadAsync(now + CacheLifetime, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _published, published);
            return published;
        }
        finally
        {
            _reading.Release();
        }
    }

    private async Task<Published> ReadAsync(Instant expiresAt, CancellationToken cancellationToken)
    {
        var keys = new List<JwkV1>(PublishedKids.Count);
        Uri? active = null;
        foreach (var kid in PublishedKids)
        {
            KeyVaultKey key = await _vault.GetKeyAsync(kid, version: null, cancellationToken).ConfigureAwait(false);
            await RequireOneVersionAsync(kid, key.Properties.Version, cancellationToken).ConfigureAwait(false);
            if (key.Properties.Exportable == true)
            {
                throw new CryptographicException($"The key {kid} of Key Vault is exportable: a key that signs manifests never leaves the vault.");
            }

            keys.Add(PublicKey(kid, key.Key));
            if (kid == ActiveKid)
            {
                active = key.Id;
            }
        }

        return new Published(JwksV1.Create(keys), active!, expiresAt);
    }

    /// <summary>The key has exactly one version, the one that was read: its <c>kid</c> names one public key.</summary>
    private async Task RequireOneVersionAsync(string kid, string version, CancellationToken cancellationToken)
    {
        var versions = new List<string>(capacity: 1);
        await foreach (var properties in _vault.GetPropertiesOfKeyVersionsAsync(kid, cancellationToken).ConfigureAwait(false))
        {
            versions.Add(properties.Version);
            if (versions.Count > 1)
            {
                break;
            }
        }

        if (versions is not [var only] || !string.Equals(only, version, StringComparison.Ordinal))
        {
            throw new CryptographicException(
                $"The key {kid} of Key Vault does not have exactly one version: a new signing key is a new name ({ManifestSignatureV1.KidPrefix}{{n+1}}), "
                + "never a new version of a published one, or the packages it signed would stop verifying.");
        }
    }

    /// <summary>The public part of a key of the vault as a key of <c>jornada-signature/v1</c>, or an exception when it is not EC P-256.</summary>
    private static JwkV1 PublicKey(string kid, JsonWebKey? key)
    {
        if (key is null || (key.KeyType != KeyType.Ec && key.KeyType != KeyType.EcHsm) || key.CurveName != KeyCurveName.P256)
        {
            throw new CryptographicException($"The key {kid} of Key Vault is not an EC P-256 key: it cannot sign {ManifestSignatureV1.Algorithm}.");
        }

        var candidate = new JwkV1(kid, Coordinate(key.X), Coordinate(key.Y));
        return candidate.IsKey() ? candidate : throw new CryptographicException($"The public key {kid} of Key Vault is not a point of P-256.");
    }

    /// <summary>A coordinate as its 32 bytes, big-endian: RFC 7518 §6.2.1.2 asks for the full length, and a shorter one is the same number.</summary>
    private static byte[] Coordinate(byte[]? value)
    {
        if (value is null || value.Length >= CoordinateSize)
        {
            return value ?? [];
        }

        var padded = new byte[CoordinateSize];
        value.CopyTo(padded, CoordinateSize - value.Length);
        return padded;
    }

    /// <summary>The published keys, the id of the version of the active key and when they stop being fresh.</summary>
    private sealed record Published(JwksV1 Jwks, Uri ActiveKeyId, Instant ExpiresAt);
}
