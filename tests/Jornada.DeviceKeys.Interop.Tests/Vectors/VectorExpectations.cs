using Jornada.DeviceKeys.Interop.Tests.Reference;

namespace Jornada.DeviceKeys.Interop.Tests.Vectors;

/// <summary>
/// The precise status each KNOWN negative <c>kind</c> must produce. The vector schema only says <c>expect: "invalid"</c>
/// (any status but Valid); for the kinds the synthetic generator emits the reference verifier must also classify the
/// failure correctly, so a signature problem is never reported as a key problem or the other way round.
/// A kind that is not listed (for example one invented by the device harness) only has to be "not Valid".
/// </summary>
public static class VectorExpectations
{
    /// <summary>Negative kinds emitted by the synthetic generator and their required status.</summary>
    public static IReadOnlyDictionary<string, VerificationStatus> StatusByKind { get; } =
        new Dictionary<string, VerificationStatus>(StringComparer.Ordinal)
        {
            // The envelope or the signature is well formed but the pair does not verify.
            ["envelope-byte-altered"] = VerificationStatus.InvalidSignature,
            ["envelope-field-added"] = VerificationStatus.InvalidSignature,
            ["envelope-field-removed"] = VerificationStatus.InvalidSignature,
            ["envelope-timestamp-shifted"] = VerificationStatus.InvalidSignature,
            ["signature-bit-flipped"] = VerificationStatus.InvalidSignature,
            ["signature-other-key"] = VerificationStatus.InvalidSignature,
            ["signature-swapped-from-other-envelope"] = VerificationStatus.InvalidSignature,

            // The signature text or DER structure breaks the contract.
            ["signature-p1363"] = VerificationStatus.MalformedSignature,
            ["signature-der-trailing-bytes"] = VerificationStatus.MalformedSignature,
            ["signature-empty"] = VerificationStatus.MalformedSignature,
            ["signature-base64-padding"] = VerificationStatus.MalformedSignature,
            ["signature-standard-base64-alphabet"] = VerificationStatus.MalformedSignature,
            ["signature-whitespace"] = VerificationStatus.MalformedSignature,
            ["signature-ber-long-form-length"] = VerificationStatus.MalformedSignature,
            ["signature-der-non-minimal-integer"] = VerificationStatus.MalformedSignature,
            ["signature-s-equals-order"] = VerificationStatus.MalformedSignature,
            ["signature-r-zero"] = VerificationStatus.MalformedSignature,
            ["signature-truncated"] = VerificationStatus.MalformedSignature,

            // The envelope is outside the restricted JCS profile.
            ["envelope-contains-float"] = VerificationStatus.MalformedEnvelope,
            ["envelope-integer-out-of-safe-range"] = VerificationStatus.MalformedEnvelope,
            ["envelope-non-ascii-key"] = VerificationStatus.MalformedEnvelope,

            // The public key is not a valid P-256 JWK.
            ["key-point-not-on-curve"] = VerificationStatus.MalformedKey,
            ["key-wrong-curve"] = VerificationStatus.MalformedKey,
        };
}
