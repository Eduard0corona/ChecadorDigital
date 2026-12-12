using Jornada.Verifier;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The public keys that verify <c>manifest.jws</c> (05 §5.7, SEC-054; ADR-IMP-011; BLK-F1-030 part 30b): the JWK Set of <c>jornada-signature/v1</c> with
/// every key of <c>Exports:Signing:PublishedKeys</c>, the active one and every key that ever signed a package. The API serves it at
/// <c>/.well-known/jwks.json</c> (07 API-PublicVerify).
/// </summary>
public interface IManifestKeySet
{
    /// <summary>The published keys, sorted by <c>kid</c>. Kept in memory for a short time, so a public endpoint does not reach Key Vault on each request.</summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The JWK Set.</returns>
    /// <exception cref="System.Security.Cryptography.CryptographicException">A published key is not an EC P-256 key with one version that never leaves
    /// Key Vault.</exception>
    Task<JwksV1> GetAsync(CancellationToken cancellationToken);
}

/// <summary>The check of a <c>manifest.jws</c> against the published keys, for whoever receives one (<c>POST /verify/manifests</c>, BLK-F1-031 part 31e).</summary>
public static class ManifestKeySetVerification
{
    /// <summary>
    /// Whether <paramref name="signature"/> (the bytes of <c>manifest.jws</c>) is a signature of <c>jornada-signature/v1</c> over exactly
    /// <paramref name="manifest"/> (the bytes of <c>manifest.json</c>) by a published key: every check of
    /// <see cref="ManifestSignatureV1.Verify(ReadOnlyMemory{byte}, ReadOnlyMemory{byte}, JwksV1)"/>, the code that <c>jornada-verify</c> runs. Never an
    /// exception for any bytes; which check failed is not told.
    /// </summary>
    /// <param name="keys">The published keys.</param>
    /// <param name="signature">The bytes of <c>manifest.jws</c>.</param>
    /// <param name="manifest">The bytes of <c>manifest.json</c>.</param>
    /// <param name="cancellationToken">Cancels the read of the keys.</param>
    public static async Task<bool> SignsAsync(this IManifestKeySet keys, ReadOnlyMemory<byte> signature, ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var published = await keys.GetAsync(cancellationToken).ConfigureAwait(false);
        return ManifestSignatureV1.Verify(signature, manifest, published).IsValid;
    }
}
