using System.Security.Cryptography;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// The verdict on the signature of an envelope (07 §4.3), in the order it is reached: the key, then the form of the signature, then the cryptography
/// (ADR-021 §1). An envelope outside the profile or the schema never gets here: <see cref="EnvelopeV1Reader"/> refuses it first, so a malformed envelope is
/// <c>MalformedEnvelope</c> even when its signature is malformed too.
/// </summary>
internal enum EnvelopeSignatureVerdict
{
    /// <summary>The signature verifies over <c>JCS(envelope)</c> with the key of the device.</summary>
    Valid,

    /// <summary>A well-formed signature that does not verify: another envelope, another key, a changed byte (07 §4.4 <c>SignatureInvalid</c>).</summary>
    InvalidSignature,

    /// <summary>The signature is not strict base64url of a strict DER P-256 signature (07 §4.4 <c>SignatureInvalid</c>).</summary>
    MalformedSignature,

    /// <summary>
    /// The registered key is not a point of P-256: two coordinates of 32 bytes, each below p, on the curve. A fault of what the server holds, not of the
    /// envelope: never a <c>SignatureInvalid</c> of the device nor a <c>RejectedSubmission</c>; the recommended answer is <c>RetryLater</c> for the item and
    /// an internal alert (13b, answer 16, pending the owner's formalization).
    /// </summary>
    MalformedKey,
}

/// <summary>
/// Verifies ES256 (ECDSA P-256 with SHA-256) over the UTF-8 of <c>JCS(envelope)</c> (<see cref="EnvelopeCanonicalForms.EnvelopeJcs"/>), the signature in
/// strict DER and strict base64url without padding (07 §4.3, ADR-021 §1, still <c>Proposed</c>). The cryptography is the one of the BCL
/// (<see cref="ECDsa"/> with <see cref="DSASignatureFormat.Rfc3279DerSequence"/>); the strict checks come before it, so the verdict does not depend on how
/// lenient the provider of the platform is. Pure: no key store, no clock, no log.
/// </summary>
internal static class EnvelopeSignature
{
    /// <summary>
    /// The verdict on <paramref name="signature"/> for <paramref name="envelopeJcs"/> and the public key of the device as its two coordinates, each 32 bytes
    /// big-endian (the <c>x</c> and <c>y</c> of the JWK the device registered, decoded).
    /// </summary>
    public static EnvelopeSignatureVerdict Verify(ReadOnlySpan<byte> envelopeJcs, string? signature, ReadOnlySpan<byte> publicKeyX, ReadOnlySpan<byte> publicKeyY)
    {
        if (!P256.IsPublicKey(publicKeyX, publicKeyY))
        {
            return EnvelopeSignatureVerdict.MalformedKey;
        }

        if (StrictBase64Url.Decode(signature, DerEcdsaSignature.MaxLength) is not { } der || !DerEcdsaSignature.IsStrict(der))
        {
            return EnvelopeSignatureVerdict.MalformedSignature;
        }

        // The key is on the curve and the signature is strict DER, so the provider has nothing left to refuse: a CryptographicException from here on is a
        // fault of the server (provider, platform), not of the device, and it propagates instead of turning into a final verdict on the envelope (13b,
        // recommended answer 16). Only a real mismatch is InvalidSignature.
        using var key = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = publicKeyX.ToArray(), Y = publicKeyY.ToArray() },
        });
        return key.VerifyData(envelopeJcs, der, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)
            ? EnvelopeSignatureVerdict.Valid
            : EnvelopeSignatureVerdict.InvalidSignature;
    }
}
