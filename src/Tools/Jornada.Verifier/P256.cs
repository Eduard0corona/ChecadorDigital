using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;

namespace Jornada.Verifier;

/// <summary>
/// The checks of <c>jornada-signature/v1</c> on the curve P-256 (FIPS 186-4 D.1.2.3, SEC 2 §2.4.2) that a verifier makes itself, before it hands a key
/// and a signature to the platform: a public key is a point of the curve with both coordinates reduced, and each half of a signature is a scalar in
/// [1, n−1]. The ECDSA verification itself is the platform's (<see cref="ECDsa"/>).
/// </summary>
internal static class P256
{
    /// <summary>The bytes of a coordinate and of each half of a signature.</summary>
    internal const int Size = 32;

    // y² = x³ − 3x + b over GF(p); n is the order of the base point, and the cofactor is 1.
    private static readonly BigInteger Prime = Hex("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
    private static readonly BigInteger B = Hex("5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b");
    private static readonly BigInteger Order = Hex("ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551");

    /// <summary>
    /// Whether two coordinates of 32 bytes (big-endian) are a point of P-256: both below p and on the curve. An affine point on the curve is never the
    /// point at infinity, and with cofactor 1 every such point is in the group of order n, so this is the whole check of a public key. It does not
    /// rely on the platform validating the point when it imports it.
    /// </summary>
    internal static bool IsPoint(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y)
    {
        if (x.Length != Size || y.Length != Size)
        {
            return false;
        }

        var px = Unsigned(x);
        var py = Unsigned(y);
        if (px >= Prime || py >= Prime)
        {
            return false;
        }

        var right = (BigInteger.ModPow(px, 3, Prime) - (3 * px) + B) % Prime;
        if (right.Sign < 0)
        {
            right += Prime;
        }

        return BigInteger.ModPow(py, 2, Prime) == right;
    }

    /// <summary>
    /// Whether bytes are an ES256 signature in the form of JWS (RFC 7518 §3.4): 64 bytes, <c>r ‖ s</c> big-endian, each one in [1, n−1]. Both a low
    /// and a high <c>s</c> are admitted: Key Vault does not normalize it, and ECDSA verifies both.
    /// </summary>
    internal static bool IsSignature(ReadOnlySpan<byte> signature) =>
        signature.Length == 2 * Size && IsScalar(signature[..Size]) && IsScalar(signature[Size..]);

    /// <summary>
    /// ECDSA over P-256 with SHA-256 of <paramref name="data"/>, with the signature as <c>r ‖ s</c> (IEEE P1363). The caller has checked the key with
    /// <see cref="IsPoint"/> and the signature with <see cref="IsSignature"/>; a key the platform still refuses verifies nothing.
    /// </summary>
    internal static bool Verify(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        try
        {
            using var key = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = x.ToArray(), Y = y.ToArray() },
            });
            return key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool IsScalar(ReadOnlySpan<byte> value)
    {
        var scalar = Unsigned(value);
        return scalar.Sign > 0 && scalar < Order;
    }

    private static BigInteger Unsigned(ReadOnlySpan<byte> bigEndian) => new(bigEndian, isUnsigned: true, isBigEndian: true);

    private static BigInteger Hex(string digits) => BigInteger.Parse("0" + digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}

/// <summary>
/// The strict base64url of <c>jornada-signature/v1</c> (RFC 4648 §5 without padding, RFC 7515 §2): only <c>A–Z a–z 0–9 - _</c>, no <c>=</c>, no
/// whitespace, never a length of the form 4k+1, and the bits that the last character carries beyond the bytes are zero. So each bytes have exactly
/// one text, as the canonical form has (RFC 4648 §3.5): a decoder that accepts other bits would read two texts as the same bytes.
/// </summary>
internal static class StrictBase64Url
{
    /// <summary>The bytes of an ASCII text, or false when it is not strict base64url.</summary>
    internal static bool TryDecode(ReadOnlySpan<byte> text, out byte[] bytes)
    {
        bytes = [];
        if (text.Length % 4 == 1)
        {
            return false;
        }

        var output = new byte[text.Length * 3 / 4];
        var buffer = 0;
        var bits = 0;
        var written = 0;
        foreach (var character in text)
        {
            var value = Value(character);
            if (value < 0)
            {
                return false;
            }

            buffer = (buffer << 6) | value;
            bits += 6;
            if (bits >= 8)
            {
                bits -= 8;
                output[written++] = (byte)(buffer >> bits);
                buffer &= (1 << bits) - 1;
            }
        }

        // What is left (0, 2 or 4 bits) belongs to no byte and is zero in the only text of these bytes.
        if (buffer != 0)
        {
            return false;
        }

        bytes = output;
        return true;
    }

    /// <summary>The bytes of a text (a member of a JSON object), or false when it is not strict base64url.</summary>
    internal static bool TryDecode(string text, out byte[] bytes)
    {
        bytes = [];
        var ascii = new byte[text.Length];
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] > 0x7F)
            {
                return false;
            }

            ascii[index] = (byte)text[index];
        }

        return TryDecode(ascii, out bytes);
    }

    /// <summary>Whether a byte is a character of the base64url alphabet.</summary>
    internal static bool IsAlphabet(byte character) => Value(character) >= 0;

    private static int Value(byte character) => character switch
    {
        >= (byte)'A' and <= (byte)'Z' => character - 'A',
        >= (byte)'a' and <= (byte)'z' => character - 'a' + 26,
        >= (byte)'0' and <= (byte)'9' => character - '0' + 52,
        (byte)'-' => 62,
        (byte)'_' => 63,
        _ => -1,
    };
}
