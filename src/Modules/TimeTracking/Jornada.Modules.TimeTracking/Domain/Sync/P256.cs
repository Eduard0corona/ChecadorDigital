using System.Globalization;
using System.Numerics;

namespace Jornada.Modules.TimeTracking.Domain.Sync;

/// <summary>NIST P-256 (secp256r1, FIPS 186-4 D.1.2.3): what checking a key and a signature needs.</summary>
internal static class P256
{
    /// <summary>The size in bytes of a coordinate and of a scalar.</summary>
    public const int ElementLength = 32;

    /// <summary>The prime p of the field.</summary>
    public static BigInteger Prime { get; } = Hex("0FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF");

    /// <summary>The coefficient b (a is −3).</summary>
    public static BigInteger B { get; } = Hex("05AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B");

    /// <summary>The order n of the base point.</summary>
    public static BigInteger Order { get; } = Hex("0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551");

    /// <summary>Whether (x, y) is a public key: 32 bytes each, both below p and y² = x³ − 3x + b (mod p).</summary>
    public static bool IsPublicKey(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y)
    {
        if (x.Length != ElementLength || y.Length != ElementLength)
        {
            return false;
        }

        var px = new BigInteger(x, isUnsigned: true, isBigEndian: true);
        var py = new BigInteger(y, isUnsigned: true, isBigEndian: true);
        if (px >= Prime || py >= Prime)
        {
            return false;
        }

        var left = py * py % Prime;
        var right = ((((px * px % Prime) * px) - (3 * px) + B) % Prime + Prime) % Prime;
        return left == right;
    }

    private static BigInteger Hex(string digits) => BigInteger.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
