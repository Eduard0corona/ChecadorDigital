using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.DeviceKeys.Interop.Tests.Reference;

namespace Jornada.DeviceKeys.Interop.Tests.Vectors;

/// <summary>
/// Test-only, in-memory tampering of a POSITIVE vector: one character of the envelope, or one bit of <c>r</c> in the
/// signature. It lets the "a tampered signature is rejected" criterion of BLK-F0-002 be proven with the signature that the
/// phone produced, not only with the negatives a file declares about itself. Nothing is written to disk.
/// </summary>
public static class VectorTamper
{
    /// <summary>
    /// The envelope as JSON text with ONE character changed: the first character of the first string value that starts with an
    /// ASCII letter or digit is replaced by a different ASCII letter. The result is still inside the restricted JCS profile, so a
    /// verifier must answer <see cref="VerificationStatus.InvalidSignature"/>, not "malformed".
    /// </summary>
    /// <exception cref="InvalidOperationException">The envelope has no string value that can be altered this way.</exception>
    public static string AlterOneCharacterOfTheEnvelope(JsonElement envelope)
    {
        var node = JsonNode.Parse(envelope.GetRawText()) ?? throw new InvalidOperationException("The envelope is JSON null.");

        if (!TryAlterFirstString(node))
        {
            throw new InvalidOperationException("The envelope has no string value starting with an ASCII letter or digit to alter.");
        }

        return node.ToJsonString();
    }

    /// <summary>
    /// The same signature with one bit of <c>r</c> flipped and re-encoded as a well-formed DER ECDSA signature in base64url, so the
    /// verifier must answer <see cref="VerificationStatus.InvalidSignature"/>, not "malformed".
    /// </summary>
    /// <exception cref="InvalidOperationException">The signature is not a well-formed DER signature.</exception>
    public static string FlipOneBitOfR(string signatureBase64Url)
    {
        if (!Base64UrlStrict.TryDecode(signatureBase64Url, out var der))
        {
            throw new InvalidOperationException("The signature is not canonical base64url without padding.");
        }

        var (r, s) = SignatureForge.Split(der);
        for (var bit = 0; bit < 8; bit++)
        {
            var flipped = r ^ (BigInteger.One << bit);
            if (flipped > BigInteger.Zero && flipped < P256Curve.Order)
            {
                return Base64UrlStrict.Encode(SignatureForge.ToDer(flipped, s));
            }
        }

        throw new InvalidOperationException("No single-bit change of r stays inside [1, n-1].");
    }

    private static bool TryAlterFirstString(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (name, value) in obj.ToArray())
                {
                    if (value is not null && TryAlter(value, replacement => obj[name] = replacement))
                    {
                        return true;
                    }
                }

                return false;
            case JsonArray array:
                for (var index = 0; index < array.Count; index++)
                {
                    var position = index;
                    if (array[position] is { } value && TryAlter(value, replacement => array[position] = replacement))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    private static bool TryAlter(JsonNode value, Action<JsonNode> replace)
    {
        if (value is JsonValue leaf && leaf.TryGetValue<string>(out var text))
        {
            if (text.Length > 0 && char.IsAsciiLetterOrDigit(text[0]))
            {
                replace(JsonValue.Create((text[0] == 'A' ? 'B' : 'A') + text[1..])!);
                return true;
            }

            return false;
        }

        return TryAlterFirstString(value);
    }
}
