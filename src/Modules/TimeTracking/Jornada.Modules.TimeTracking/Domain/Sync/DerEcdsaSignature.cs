using System.Numerics;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>
/// An ECDSA P-256 signature in strict ASN.1 DER (X9.62, RFC 3279): <c>SEQUENCE { INTEGER r, INTEGER s }</c>, the form Android Keystore and the Secure Enclave
/// write (07 §4.3, ADR-021 §1, ported from the reference of BLK-F0-002). The check does not lean on the leniency of the provider of the platform (OpenSSL,
/// CNG and Apple differ): it refuses the 64 bytes of IEEE P1363, bytes after the sequence, lengths in the long form, empty, negative or non-minimal integers
/// and scalars outside [1, n−1]. A high <c>s</c> (above n/2) is a valid ECDSA signature and is accepted: ES256 does not ask for a low <c>s</c>, and the
/// devices do not normalize it.
/// </summary>
internal static class DerEcdsaSignature
{
    /// <summary>The shortest DER of two one-byte integers.</summary>
    public const int MinLength = 8;

    /// <summary>The longest DER of two 33-byte integers (a 32-byte scalar with its sign byte).</summary>
    public const int MaxLength = 72;

    private const byte SequenceTag = 0x30;
    private const byte IntegerTag = 0x02;
    private const int MaxIntegerLength = P256.ElementLength + 1;

    /// <summary>Whether <paramref name="der"/> is a strict DER P-256 signature with <c>r</c> and <c>s</c> in [1, n−1].</summary>
    public static bool IsStrict(ReadOnlySpan<byte> der)
    {
        // The body of a P-256 sequence is at most 70 bytes, so the only DER length is the short form of one byte, and it covers the rest exactly.
        if (der.Length is < MinLength or > MaxLength || der[0] != SequenceTag || der[1] >= 0x80 || der[1] != der.Length - 2)
        {
            return false;
        }

        var body = der[2..];
        return ReadInteger(ref body, out var r) && ReadInteger(ref body, out var s) && body.IsEmpty && InScalarRange(r) && InScalarRange(s);
    }

    private static bool InScalarRange(BigInteger value) => !value.IsZero && value < P256.Order;

    private static bool ReadInteger(ref ReadOnlySpan<byte> data, out BigInteger value)
    {
        value = default;
        if (data.Length < 2 || data[0] != IntegerTag)
        {
            return false;
        }

        var length = (int)data[1];
        if (length is 0 or >= 0x80 || length > MaxIntegerLength || data.Length < 2 + length)
        {
            return false;
        }

        var content = data.Slice(2, length);

        // Negative (top bit set without a 0x00 before it), or a 0x00 that is not needed for the sign.
        if ((content[0] & 0x80) != 0 || (length > 1 && content[0] == 0x00 && (content[1] & 0x80) == 0))
        {
            return false;
        }

        value = new BigInteger(content, isUnsigned: true, isBigEndian: true);
        data = data[(2 + length)..];
        return true;
    }
}
