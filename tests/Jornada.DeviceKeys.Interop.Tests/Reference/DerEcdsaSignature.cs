using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>
/// Strict parser for an ECDSA signature in ASN.1 DER (X9.62 / RFC 3279): <c>SEQUENCE { INTEGER r, INTEGER s }</c>.
/// </summary>
/// <remarks>
/// This is the format Android Keystore (<c>SHA256withECDSA</c>) and CryptoKit (<c>derRepresentation</c>) produce natively.
/// The parser does not rely on the leniency of the platform crypto provider (OpenSSL, CNG and Apple differ and change over
/// time): it rejects on its own the 64-byte IEEE P1363 concatenation, bytes after the sequence, non-minimal lengths or
/// integers, negative integers and scalars outside [1, n-1]. Every rejected form would otherwise give an attacker several
/// byte strings that verify for one signature (malleability) or hide a producer that is not following the contract.
/// </remarks>
public static class DerEcdsaSignature
{
    private const byte SequenceTag = 0x30;
    private const byte IntegerTag = 0x02;
    private const int MaxLength = 72;
    private const int MinLength = 8;
    private const int MaxIntegerLength = P256Curve.ElementLength + 1;

    /// <summary>Parses <paramref name="der"/>; on failure <paramref name="error"/> explains the first violation.</summary>
    public static bool TryParse(
        ReadOnlySpan<byte> der,
        out BigInteger r,
        out BigInteger s,
        [NotNullWhen(false)] out string? error)
    {
        r = default;
        s = default;

        if (der.Length < MinLength)
        {
            error = "signature is too short to be a DER ECDSA signature";
            return false;
        }

        if (der.Length > MaxLength)
        {
            error = "signature is too long for P-256 (is it padded or does it carry trailing data?)";
            return false;
        }

        if (der[0] != SequenceTag)
        {
            error = "signature does not start with a DER SEQUENCE (0x30); a raw r||s (IEEE P1363) value is not accepted";
            return false;
        }

        // A P-256 sequence body is at most 70 bytes, so the minimal DER length is always the one-byte short form.
        if (der[1] >= 0x80)
        {
            error = "SEQUENCE length is not in the minimal short form (BER long or indefinite length is not DER)";
            return false;
        }

        if (der[1] != der.Length - 2)
        {
            error = "SEQUENCE length does not match the data (truncated signature or trailing bytes)";
            return false;
        }

        var body = der[2..];
        if (!TryReadInteger(ref body, "r", out r, out error) || !TryReadInteger(ref body, "s", out s, out error))
        {
            return false;
        }

        if (!body.IsEmpty)
        {
            error = "unexpected data after s inside the SEQUENCE";
            return false;
        }

        if (r.IsZero || r >= P256Curve.Order)
        {
            error = "r is outside [1, n-1]";
            return false;
        }

        if (s.IsZero || s >= P256Curve.Order)
        {
            error = "s is outside [1, n-1]";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryReadInteger(ref ReadOnlySpan<byte> data, string name, out BigInteger value, [NotNullWhen(false)] out string? error)
    {
        value = default;

        if (data.Length < 2)
        {
            error = $"{name}: truncated before the INTEGER header";
            return false;
        }

        if (data[0] != IntegerTag)
        {
            error = $"{name}: expected INTEGER tag 0x02";
            return false;
        }

        var length = (int)data[1];
        if (length >= 0x80)
        {
            error = $"{name}: INTEGER length is not in the minimal short form";
            return false;
        }

        if (length == 0)
        {
            error = $"{name}: empty INTEGER";
            return false;
        }

        if (length > MaxIntegerLength)
        {
            error = $"{name}: INTEGER is longer than a P-256 scalar";
            return false;
        }

        if (data.Length < 2 + length)
        {
            error = $"{name}: truncated INTEGER content";
            return false;
        }

        var content = data.Slice(2, length);
        if ((content[0] & 0x80) != 0)
        {
            error = $"{name}: negative INTEGER (missing 0x00 sign byte)";
            return false;
        }

        if (length > 1 && content[0] == 0x00 && (content[1] & 0x80) == 0)
        {
            error = $"{name}: non-minimal INTEGER (redundant leading 0x00)";
            return false;
        }

        value = P256Curve.ToInteger(content);
        data = data[(2 + length)..];
        error = null;
        return true;
    }
}
