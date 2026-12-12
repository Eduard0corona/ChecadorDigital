using System.Security.Cryptography;
using Jornada.Verifier;

namespace Jornada.Infrastructure.Exports;

/// <summary>
/// The keys of the signature of the manifests, where they live (Key Vault, <see cref="KeyVaultManifestKeys"/>; Development, <see cref="LocalManifestKeys"/>):
/// they sign with the active key and publish every key of the configuration. One object serves both ports, so what signs and what is published are the
/// same keys; a host registers only the ports it uses (the API publishes, the worker signs too).
/// </summary>
internal abstract class ManifestKeys : IManifestSigner, IManifestKeySet
{
    /// <summary>Takes the names of the keys.</summary>
    /// <param name="options">The keys, as <see cref="ManifestSigningOptions.Problem"/> accepts them (the host validates them at its start).</param>
    /// <exception cref="ArgumentException">The options cannot sign nor publish.</exception>
    protected ManifestKeys(ManifestSigningOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (ManifestSigningOptions.Problem(options) is { } problem)
        {
            throw new ArgumentException(problem, nameof(options));
        }

        ActiveKid = options.ActiveKey!;
        PublishedKids = [.. options.PublishedKeys.Order(StringComparer.Ordinal)];
    }

    /// <summary>The <c>kid</c> of the key that signs.</summary>
    public string ActiveKid { get; }

    /// <summary>The <c>kid</c> of every published key, in ordinal order; the active one among them.</summary>
    public IReadOnlyList<string> PublishedKids { get; }

    /// <inheritdoc />
    public abstract Task<JwksV1> GetAsync(CancellationToken cancellationToken);

    /// <inheritdoc />
    public abstract Task<ManifestSignatureV1> SignAsync(ReadOnlyMemory<byte> manifest, CancellationToken cancellationToken);

    /// <summary>
    /// The signature, once it verifies over the manifest with the key that the JWK Set publishes for its <c>kid</c>, exactly as a verifier will check it
    /// (<see cref="ManifestSignatureV1.Verify(ManifestSignatureV1, ReadOnlyMemory{byte}, JwksV1)"/>): a signature that does not verify is never written.
    /// </summary>
    /// <exception cref="CryptographicException">It does not verify. The message names the <c>kid</c> and the break, never the bytes.</exception>
    protected static ManifestSignatureV1 Verified(ManifestSignatureV1 signature, ReadOnlyMemory<byte> manifest, JwksV1 published)
    {
        var verdict = ManifestSignatureV1.Verify(signature, manifest, published);
        return verdict.IsValid
            ? signature
            : throw new CryptographicException(
                $"The signature by {signature.Kid} does not verify with its published key ({verdict.Break}): no manifest.jws is written with it.");
    }
}
