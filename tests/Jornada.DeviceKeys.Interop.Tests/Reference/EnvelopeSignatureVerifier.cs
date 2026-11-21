using System.Text.Json;

namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>Result of verifying a punch envelope: the status plus the canonical text and hash that were verified.</summary>
/// <param name="Status">Verification outcome.</param>
/// <param name="Jcs">The reconstructed JCS(envelope), or null if the envelope is outside the restricted profile.</param>
/// <param name="EnvelopeSha256">Lowercase hex SHA-256 of the UTF-8 bytes of <paramref name="Jcs"/> (the ledger's <c>envelopeSha256</c>).</param>
/// <param name="Detail">
/// Reason for a failure. Never contains key material nor any value of the envelope (it carries personal data): for an
/// envelope outside the profile it is only the <see cref="JcsErrorKind"/> and the JSON path of the offending value.
/// </param>
public sealed record EnvelopeVerification(VerificationStatus Status, string? Jcs, string? EnvelopeSha256, string? Detail)
{
    /// <summary>True only for <see cref="VerificationStatus.Valid"/>.</summary>
    public bool IsValid => Status == VerificationStatus.Valid;
}

/// <summary>
/// Verifies <c>{envelope, signature}</c> as 07 section 4.3 prescribes: the server rebuilds JCS(envelope) from the JSON it
/// received, so the key order of the received JSON is irrelevant, then verifies the signature over its UTF-8 bytes.
/// </summary>
/// <remarks>
/// SUPUESTO: reference implementation local to the spike; BLK-F1-006 contributes the definitive
/// <c>EnvelopeSignatureVerifier</c> and must pass the same vectors. Decision recorded here: an envelope re-sent with its
/// members in a different order and the original signature is VALID, because the signed bytes are the canonical form and the
/// canonical form does not depend on the order of arrival.
/// </remarks>
public static class EnvelopeSignatureVerifier
{
    /// <summary>Verifies a parsed envelope.</summary>
    public static EnvelopeVerification Verify(JsonElement envelope, string? signatureBase64Url, JsonElement publicKeyJwk) =>
        VerifyCanonicalized(() => RestrictedJcs.Canonicalize(envelope), signatureBase64Url, publicKeyJwk);

    /// <summary>Verifies an envelope given as the JSON text received.</summary>
    public static EnvelopeVerification Verify(string envelopeJson, string? signatureBase64Url, JsonElement publicKeyJwk)
    {
        ArgumentNullException.ThrowIfNull(envelopeJson);
        return VerifyCanonicalized(() => RestrictedJcs.Canonicalize(envelopeJson), signatureBase64Url, publicKeyJwk);
    }

    private static EnvelopeVerification VerifyCanonicalized(Func<string> canonicalize, string? signatureBase64Url, JsonElement publicKeyJwk)
    {
        string jcs;
        try
        {
            jcs = canonicalize();
        }
        catch (JcsException ex)
        {
            // Kind and Path only: same policy as JcsException (see its remarks) and as the TypeScript side.
            return new EnvelopeVerification(VerificationStatus.MalformedEnvelope, null, null, $"{ex.Kind} at {ex.Path}");
        }

        var result = Es256Verifier.Verify(publicKeyJwk, RestrictedJcs.ToUtf8(jcs), signatureBase64Url);
        return new EnvelopeVerification(result.Status, jcs, RestrictedJcs.Sha256Hex(jcs), result.Detail);
    }
}
