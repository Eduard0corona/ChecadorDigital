using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Jornada.Verifier.Tests;

/// <summary>
/// ECDSA over P-256 with SHA-256 and the deterministic nonce of RFC 6979 (§3.2, HMAC-DRBG with HMAC-SHA256), so that the golden vectors of
/// <c>vectors/signature-v1</c> are the same bytes on every regeneration. <b>Only for tests:</b> the library only verifies, and in production the key
/// never leaves Key Vault, which signs (BLK-F1-030 part 30b). The private keys of the vectors are scalars derived from public labels
/// (<see cref="PrivateKey"/>), so anyone can recompute them: they sign nothing but test vectors, and the vector files only hold their public keys.
/// <see cref="SignatureSpecificationTests"/> proves this implementation with the known answers of RFC 6979 appendix A.2.5.
/// </summary>
/// <remarks>
/// The arithmetic is affine, with <see cref="BigInteger"/>, independent of the checks of <c>Jornada.Verifier</c> (whose constants it does not share)
/// and of the platform, which then verifies every signature of the vectors.
/// </remarks>
internal static class DeterministicEcdsa
{
    // SEC 2 §2.4.2 (FIPS 186-4 D.1.2.3): y² = x³ − 3x + b over GF(p), base point G of order n.
    internal static readonly BigInteger P = Hex("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
    internal static readonly BigInteger A = P - 3;
    internal static readonly BigInteger B = Hex("5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b");
    internal static readonly BigInteger N = Hex("ffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551");
    internal static readonly (BigInteger X, BigInteger Y) G = (
        Hex("6b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296"),
        Hex("4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5"));

    private const int Size = 32;

    /// <summary>The private scalar of a test key: SHA-256 of the label, reduced to [1, n−1]. A test key, never a key of any environment.</summary>
    internal static BigInteger PrivateKey(string label) => (Unsigned(SHA256.HashData(Encoding.UTF8.GetBytes(label))) % (N - 1)) + 1;

    /// <summary>The public key <c>dG</c> of a private scalar, as its two coordinates of 32 bytes.</summary>
    internal static (byte[] X, byte[] Y) PublicKey(BigInteger privateKey)
    {
        var point = Multiply(privateKey, G) ?? throw new ArgumentOutOfRangeException(nameof(privateKey));
        return (Bytes(point.X), Bytes(point.Y));
    }

    /// <summary>The nonce k of RFC 6979 §3.2 for a message (hashed here with SHA-256), before any retry for a zero r or s.</summary>
    internal static BigInteger Nonce(BigInteger privateKey, ReadOnlySpan<byte> message) => Nonces(privateKey, message.ToArray()).First();

    /// <summary>The ECDSA signature <c>r ‖ s</c> (64 bytes) of a message, hashed here with SHA-256, with the nonce of RFC 6979.</summary>
    internal static byte[] Sign(BigInteger privateKey, ReadOnlySpan<byte> message)
    {
        var e = Unsigned(SHA256.HashData(message));
        foreach (var k in Nonces(privateKey, message.ToArray()))
        {
            var r = Multiply(k, G)!.Value.X % N;
            var s = ModInverse(k, N) * (e + (privateKey * r)) % N;
            if (!r.IsZero && !s.IsZero)
            {
                return [.. Bytes(r), .. Bytes(s)];
            }
        }

        throw new InvalidOperationException("The generator of nonces never ends.");
    }

    /// <summary>The point of P-256 with the smallest x from <paramref name="from"/> on, with its even y: a key whose x is small enough to be written
    /// again as x + p in 32 bytes. Nobody knows its private key.</summary>
    internal static (byte[] X, byte[] Y) PointFrom(BigInteger from)
    {
        for (var x = from; ; x++)
        {
            var right = Mod((x * x * x) + (A * x) + B, P);
            var y = BigInteger.ModPow(right, (P + 1) / 4, P);
            if (y * y % P == right)
            {
                return (Bytes(x), Bytes(y.IsEven ? y : P - y));
            }
        }
    }

    /// <summary>The 32 big-endian bytes of a value below 2²⁵⁶.</summary>
    internal static byte[] Bytes(BigInteger value)
    {
        var bytes = value.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (bytes.Length > Size)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        return [.. new byte[Size - bytes.Length], .. bytes];
    }

    internal static BigInteger Unsigned(ReadOnlySpan<byte> bigEndian) => new(bigEndian, isUnsigned: true, isBigEndian: true);

    // RFC 6979 §3.2, steps a to h, with qlen = hlen = 256: bits2int is the plain integer of the 32 bytes, and bits2octets reduces it mod q once.
    private static IEnumerable<BigInteger> Nonces(BigInteger privateKey, byte[] message)
    {
        var h1 = SHA256.HashData(message);
        byte[] x = Bytes(privateKey);
        byte[] reduced = Bytes(Unsigned(h1) % N);
        var v = Enumerable.Repeat((byte)0x01, Size).ToArray();
        var k = new byte[Size];
        k = HMACSHA256.HashData(k, Concat(v, [0x00], x, reduced));
        v = HMACSHA256.HashData(k, v);
        k = HMACSHA256.HashData(k, Concat(v, [0x01], x, reduced));
        v = HMACSHA256.HashData(k, v);
        while (true)
        {
            v = HMACSHA256.HashData(k, v);
            var candidate = Unsigned(v);
            if (candidate >= 1 && candidate < N)
            {
                yield return candidate;
            }

            k = HMACSHA256.HashData(k, Concat(v, [0x00]));
            v = HMACSHA256.HashData(k, v);
        }
    }

    private static byte[] Concat(params byte[][] parts) => [.. parts.SelectMany(static part => part)];

    private static (BigInteger X, BigInteger Y)? Multiply(BigInteger scalar, (BigInteger X, BigInteger Y) point)
    {
        (BigInteger X, BigInteger Y)? result = null;
        for (var bit = (int)scalar.GetBitLength() - 1; bit >= 0; bit--)
        {
            result = Add(result, result);
            if (!(scalar >> bit).IsEven)
            {
                result = Add(result, point);
            }
        }

        return result;
    }

    private static (BigInteger X, BigInteger Y)? Add((BigInteger X, BigInteger Y)? left, (BigInteger X, BigInteger Y)? right)
    {
        if (left is not { } a)
        {
            return right;
        }

        if (right is not { } b)
        {
            return left;
        }

        BigInteger slope;
        if (a.X == b.X)
        {
            if (Mod(a.Y + b.Y, P).IsZero)
            {
                return null;
            }

            slope = Mod(((3 * a.X * a.X) + A) * ModInverse(2 * a.Y, P), P);
        }
        else
        {
            slope = Mod((b.Y - a.Y) * ModInverse(b.X - a.X, P), P);
        }

        var x = Mod((slope * slope) - a.X - b.X, P);
        return (x, Mod((slope * (a.X - x)) - a.Y, P));
    }

    private static BigInteger ModInverse(BigInteger value, BigInteger modulus) => BigInteger.ModPow(Mod(value, modulus), modulus - 2, modulus);

    private static BigInteger Mod(BigInteger value, BigInteger modulus)
    {
        var result = value % modulus;
        return result.Sign < 0 ? result + modulus : result;
    }

    private static BigInteger Hex(string digits) => BigInteger.Parse("0" + digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
