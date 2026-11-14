using System.Numerics;
using Jornada.DeviceKeys.Interop.Tests.Reference;

namespace Jornada.DeviceKeys.Interop.Tests.Vectors;

/// <summary>
/// Test-only helpers that take a genuine DER signature apart and put it back together in deliberately wrong ways
/// (P1363, trailing bytes, BER lengths, non-minimal integers, out-of-range scalars, high s).
/// They exist so the negative vectors and the unit tests exercise exactly the malformed shapes the verifier must reject.
/// </summary>
public static class SignatureForge
{
    /// <summary>Splits a well-formed DER signature into its scalars.</summary>
    public static (BigInteger R, BigInteger S) Split(byte[] der)
    {
        if (!DerEcdsaSignature.TryParse(der, out var r, out var s, out var error))
        {
            throw new InvalidOperationException($"The signature to split is not well formed DER: {error}");
        }

        return (r, s);
    }

    /// <summary>Minimal DER <c>SEQUENCE { INTEGER r, INTEGER s }</c> (works for any non-negative scalars, even invalid ones).</summary>
    public static byte[] ToDer(BigInteger r, BigInteger s) =>
        Wrap(0x30, [.. DerInteger(r), .. DerInteger(s)]);

    /// <summary>The IEEE P1363 form: r and s as two fixed-size 32-byte big-endian values (64 bytes).</summary>
    public static byte[] ToP1363(BigInteger r, BigInteger s) =>
        [.. FixedSize(r), .. FixedSize(s)];

    /// <summary>The "other" signature of the same message: (r, n - s). Valid in ECDSA; changes the DER bytes.</summary>
    public static byte[] NegateS(byte[] der)
    {
        var (r, s) = Split(der);
        return ToDer(r, P256Curve.Order - s);
    }

    /// <summary>Appends bytes after the SEQUENCE without touching its declared length.</summary>
    public static byte[] AppendTrailing(byte[] der, params byte[] extra) => [.. der, .. extra];

    /// <summary>Re-encodes the SEQUENCE length in the BER long form <c>0x81 LL</c> (valid BER, not DER).</summary>
    public static byte[] WithBerLongFormLength(byte[] der) =>
        [der[0], 0x81, der[1], .. der.AsSpan(2).ToArray()];

    /// <summary>Re-encodes r with a redundant leading 0x00 (non-minimal INTEGER). Requires the first byte of r to be below 0x80.</summary>
    public static byte[] WithNonMinimalR(byte[] der)
    {
        var (r, s) = Split(der);
        var rBytes = r.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (rBytes[0] >= 0x80)
        {
            throw new InvalidOperationException("r already carries a sign byte; pick a signature whose r starts below 0x80.");
        }

        var paddedR = Wrap(0x02, [0x00, .. rBytes]);
        return Wrap(0x30, [.. paddedR, .. DerInteger(s)]);
    }

    /// <summary>Minimal DER INTEGER content bytes (with the 0x00 sign byte when the top bit is set) for a non-negative value.</summary>
    public static byte[] IntegerContent(BigInteger value)
    {
        var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        return bytes[0] >= 0x80 ? [0x00, .. bytes] : bytes;
    }

    /// <summary>An INTEGER with arbitrary content bytes and a short length: lets a test craft non-minimal, empty, negative or oversized values.</summary>
    public static byte[] RawInteger(params byte[] content) => Wrap(0x02, content);

    /// <summary>A SEQUENCE (tag 0x30) around already encoded parts.</summary>
    public static byte[] RawSequence(params byte[][] parts) => Wrap(0x30, [.. parts.SelectMany(static part => part)]);

    private static byte[] DerInteger(BigInteger value) => Wrap(0x02, IntegerContent(value));

    private static byte[] FixedSize(BigInteger value)
    {
        var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (bytes.Length > P256Curve.ElementLength)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "The scalar does not fit in 32 bytes.");
        }

        return [.. new byte[P256Curve.ElementLength - bytes.Length], .. bytes];
    }

    private static byte[] Wrap(byte tag, byte[] content)
    {
        if (content.Length >= 0x80)
        {
            throw new ArgumentOutOfRangeException(nameof(content), "Only the DER short length form is needed for P-256.");
        }

        return [tag, (byte)content.Length, .. content];
    }
}
