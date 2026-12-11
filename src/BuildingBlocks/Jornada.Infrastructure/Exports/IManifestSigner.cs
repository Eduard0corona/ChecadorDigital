using Jornada.Verifier;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// Signs the manifest of an evidence package (05 §5.7, SEC-054, RF-AUT-003 CA2; ADR-IMP-011; BLK-F1-030 part 30b): the signature <c>manifest.jws</c> of
/// <c>jornada-signature/v1</c>, with the active key <c>export-signing-v{n}</c> of the configuration (<c>Exports:Signing:ActiveKey</c>). In Key Vault the
/// key signs the digest without leaving it; only Development signs with local keys. The worker signs (the job of the queue <c>exports</c>, part 30d); the
/// API only publishes the keys (<see cref="IManifestKeySet"/>).
/// </summary>
public interface IManifestSigner
{
    /// <summary>
    /// Signs the exact bytes of <c>manifest.json</c>: ES256 over <see cref="ManifestSignatureV1.SigningDigest"/> with the active key. The signature is
    /// verified with the public key that the JWK Set publishes for its <c>kid</c> before it is returned, so the caller writes
    /// <see cref="ManifestSignatureV1.Canonicalize"/> as <c>manifest.jws</c> and keeps <see cref="ManifestSignatureV1.Kid"/> as the <c>manifestKid</c> of
    /// the export (07 API-Exports).
    /// </summary>
    /// <param name="manifest">The bytes of <c>manifest.json</c>, exactly as they go in the package.</param>
    /// <param name="cancellationToken">Cancels the signature.</param>
    /// <returns>The signature by the active key.</returns>
    /// <exception cref="System.Security.Cryptography.CryptographicException">The key is not one of the profile, or the signature does not verify with the
    /// published key: nothing may be written with it.</exception>
    Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken);
}
