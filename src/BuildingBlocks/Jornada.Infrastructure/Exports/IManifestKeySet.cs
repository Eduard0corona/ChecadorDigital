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
