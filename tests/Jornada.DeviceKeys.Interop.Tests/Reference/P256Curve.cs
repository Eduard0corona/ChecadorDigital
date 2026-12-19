using System.Globalization;
using System.Numerics;

namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>NIST P-256 (secp256r1, FIPS 186-4 D.1.2.3) domain parameters needed to validate keys and signatures.</summary>
public static class P256Curve
{
    /// <summary>Size in bytes of a field element and of a scalar.</summary>
    public const int ElementLength = 32;

    /// <summary>Field prime p.</summary>
    public static BigInteger Prime { get; } = ParseHex("0FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF");

    /// <summary>Curve coefficient b (a is -3).</summary>
    public static BigInteger B { get; } = ParseHex("05AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B");

    /// <summary>Order n of the base point (the group order).</summary>
    public static BigInteger Order { get; } = ParseHex("0FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551");

    /// <summary>Big-endian unsigned conversion of a byte string.</summary>
    public static BigInteger ToInteger(ReadOnlySpan<byte> bigEndian) =>
        new(bigEndian, isUnsigned: true, isBigEndian: true);

    /// <summary>True if (x, y) is a point of the curve: both coordinates are below p and y^2 = x^3 - 3x + b (mod p).</summary>
    public static bool IsOnCurve(BigInteger x, BigInteger y)
    {
        if (x.Sign < 0 || y.Sign < 0 || x >= Prime || y >= Prime)
        {
            return false;
        }

        var left = (y * y) % Prime;
        var right = (((x * x % Prime * x) - (3 * x) + B) % Prime + Prime) % Prime;
        return left == right;
    }

    private static BigInteger ParseHex(string hex) =>
        BigInteger.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
