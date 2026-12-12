using System.Security.Cryptography;
using Jornada.Verifier;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The keys of the signature of Development and of the tests, without Key Vault: one EC P-256 key for each published <c>kid</c>, created with the object
/// and only in the memory of this process (never written, never configurable), so a package signed here verifies only with the JWK Set of the same
/// process. Never outside Development (<see cref="Microsoft.Extensions.DependencyInjection.ManifestSigningServiceCollectionExtensions"/>).
/// </summary>
internal sealed class LocalManifestKeys : ManifestKeys, IDisposable
{
    private readonly Dictionary<string, ECDsa> _keys;
    private readonly JwksV1 _published;

    /// <summary>Creates a key for each published <c>kid</c>.</summary>
    /// <param name="options">The names of the keys.</param>
    public LocalManifestKeys(ManifestSigningOptions options)
        : base(options)
    {
        _keys = PublishedKids.ToDictionary(static kid => kid, static _ => ECDsa.Create(ECCurve.NamedCurves.nistP256), StringComparer.Ordinal);
        _published = JwksV1.Create(_keys.Select(static entry =>
        {
            var point = entry.Value.ExportParameters(includePrivateParameters: false).Q;
            return new JwkV1(entry.Key, point.X!, point.Y!);
        }));
    }

    /// <inheritdoc />
    public override Task<JwksV1> GetAsync(CancellationToken cancellationToken) => Task.FromResult(_published);

    /// <inheritdoc />
    public override Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // ES256 as Key Vault does it: the digest of the signing input, and r || s.
        var digest = ManifestSignatureV1.SigningDigest(ActiveKid, manifest.Span);
        var signature = _keys[ActiveKid].SignHash(digest, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Task.FromResult(Verified(new ManifestSignatureV1(ActiveKid, signature), manifest, _published));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var key in _keys.Values)
        {
            key.Dispose();
        }
    }
}
