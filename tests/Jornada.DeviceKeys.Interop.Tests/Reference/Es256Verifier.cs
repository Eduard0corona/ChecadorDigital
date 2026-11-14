using System.Security.Cryptography;
using System.Text.Json;

namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>Outcome of verifying a signature. Invalid input is a result, never an exception.</summary>
public enum VerificationStatus
{
    /// <summary>The signature is well formed and verifies for this key and message.</summary>
    Valid,

    /// <summary>The key and the signature are well formed but the signature does not verify.</summary>
    InvalidSignature,

    /// <summary>The signature text or its DER structure violates the contract (see <see cref="DerEcdsaSignature"/>).</summary>
    MalformedSignature,

    /// <summary>The public key is not a valid P-256 JWK.</summary>
    MalformedKey,

    /// <summary>The envelope is outside the restricted JCS profile; only <see cref="EnvelopeSignatureVerifier"/> returns it.</summary>
    MalformedEnvelope,
}

/// <summary>Typed verification result with a human-readable reason for the failure cases (never contains key material).</summary>
public readonly record struct VerificationResult(VerificationStatus Status, string? Detail = null)
{
    /// <summary>True only for <see cref="VerificationStatus.Valid"/>.</summary>
    public bool IsValid => Status == VerificationStatus.Valid;

    /// <summary>A successful verification.</summary>
    public static VerificationResult Valid { get; } = new(VerificationStatus.Valid);
}

/// <summary>
/// ES256 (ECDSA P-256 + SHA-256) verifier for device signatures (07 section 4.3): DER signature in base64url without padding.
/// </summary>
/// <remarks>
/// Evaluation order, so the result is deterministic: key (<see cref="VerificationStatus.MalformedKey"/>), then signature
/// format (<see cref="VerificationStatus.MalformedSignature"/>), then the cryptographic check
/// (<see cref="VerificationStatus.InvalidSignature"/>). The strict DER gate runs before the BCL, and the BCL then verifies the
/// same bytes with <see cref="DSASignatureFormat.Rfc3279DerSequence"/>.
/// <para>
/// SUPUESTO (for ADR-021): "high-s" signatures are ACCEPTED. For any valid (r, s) the pair (r, n - s) is also valid in ECDSA,
/// and neither Android Keystore nor Secure Enclave normalizes s, so rejecting high-s would reject roughly half of all genuine
/// signatures. It is harmless here because the ledger hash covers the envelope (<c>envelopeSha256</c>), not the signature,
/// so a flipped s cannot change any chained value; idempotence is decided by <c>(TenantId, ClientPunchId)</c> and the envelope
/// hash, not by the signature bytes.
/// </para>
/// </remarks>
public static class Es256Verifier
{
    /// <summary>Verifies <paramref name="signatureBase64Url"/> over <paramref name="message"/> with a JWK given as a JSON element.</summary>
    public static VerificationResult Verify(JsonElement publicKeyJwk, ReadOnlySpan<byte> message, string? signatureBase64Url)
    {
        if (!EcP256PublicKey.TryParseJwk(publicKeyJwk, out var key, out var keyError))
        {
            return new VerificationResult(VerificationStatus.MalformedKey, keyError);
        }

        return Verify(key, message, signatureBase64Url);
    }

    /// <summary>Verifies <paramref name="signatureBase64Url"/> over <paramref name="message"/> with a parsed key.</summary>
    public static VerificationResult Verify(EcP256PublicKey publicKey, ReadOnlySpan<byte> message, string? signatureBase64Url)
    {
        ArgumentNullException.ThrowIfNull(publicKey);

        if (string.IsNullOrEmpty(signatureBase64Url))
        {
            return new VerificationResult(VerificationStatus.MalformedSignature, "signature is empty");
        }

        if (!Base64UrlStrict.TryDecode(signatureBase64Url, out var der))
        {
            return new VerificationResult(
                VerificationStatus.MalformedSignature,
                "signature is not canonical base64url without padding (padding, whitespace, the standard alphabet or stray bits)");
        }

        if (!DerEcdsaSignature.TryParse(der, out _, out _, out var derError))
        {
            return new VerificationResult(VerificationStatus.MalformedSignature, derError);
        }

        try
        {
            using var ecdsa = publicKey.CreateEcdsa();
            return ecdsa.VerifyData(message, der, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)
                ? VerificationResult.Valid
                : new VerificationResult(VerificationStatus.InvalidSignature, "signature does not verify for this key and message");
        }
        catch (CryptographicException ex)
        {
            return new VerificationResult(VerificationStatus.MalformedSignature, $"rejected by the platform crypto provider: {ex.Message}");
        }
    }
}
