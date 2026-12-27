using System.Buffers.Text;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jornada.Modules.TimeTracking.Domain.Devices;

/// <summary>Why a public JWK is not the key of a device (07 API-Devices <c>publicKeyJwk</c>; ADR-021 §1, proposed). The text never carries a value of the key.</summary>
internal enum DeviceKeyProblem
{
    /// <summary>The JWK is not a JSON object.</summary>
    NotAnObject,

    /// <summary>A member is named twice: two readers could see two different keys.</summary>
    DuplicateMember,

    /// <summary>A private member: <c>d</c>, the private scalar, never leaves the device (05 §6.1, SEC-012).</summary>
    PrivateKeyPresent,

    /// <summary><c>kty</c> is missing or is not <c>EC</c>.</summary>
    WrongKeyType,

    /// <summary><c>crv</c> is missing or is not <c>P-256</c>.</summary>
    WrongCurve,

    /// <summary><c>alg</c> is present and is not <c>ES256</c>.</summary>
    WrongAlgorithm,

    /// <summary><c>use</c> is present and is not <c>sig</c>.</summary>
    WrongUse,

    /// <summary><c>x</c> or <c>y</c> is missing, is not a string, or is not strict base64url without padding of exactly 32 bytes.</summary>
    BadCoordinate,

    /// <summary>The coordinates are not a point of P-256: a key no signature can verify, or a crafted one.</summary>
    NotOnCurve,
}

/// <summary>
/// The public key of a device: a P-256 point (05 §6.1; 06 ENT-EmployeeDevice <c>PublicKeyJwk</c> nvc(1000) EC P-256 and <c>PublicKeyThumbprint</c> b32,
/// RFC 7638). The device keeps the private key, non-exportable, and signs its envelopes with it (SEC-012); the server keeps this point and verifies with it.
/// </summary>
/// <remarks>
/// <para>
/// The checks follow ADR-021 §1 (proposed, resolution of the owner of 12-dic-2026): <c>x</c> and <c>y</c> of exactly 32 bytes in base64url, any <c>d</c>
/// rejected, <c>alg</c> (if present) <c>ES256</c>, <c>use</c> (if present) <c>sig</c>, metadata such as <c>kid</c> tolerated. The order is fixed, so the same
/// JWK always gives the same problem.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> the base64url is strict (only the 64 letters of RFC 4648 §5, no padding, no spaces, the canonical last letter): one key has one text,
/// as the envelope and its signature already do (07 §4.3). A member named twice is rejected, whatever the parser of the caller keeps. The point is checked
/// against the curve with integer arithmetic, so the check does not depend on the cryptography of the platform.
/// </para>
/// <para>
/// <c>SUPUESTO:</c> what is stored in <c>PublicKeyJwk</c> is <see cref="CanonicalJwk"/>, the four members of RFC 7638 and nothing else: a tolerated
/// <c>kid</c> is not kept, so two bindings of the same key store the same text and the same thumbprint.
/// </para>
/// </remarks>
internal sealed class DevicePublicKey
{
    /// <summary>The bytes of a coordinate of P-256.</summary>
    public const int CoordinateBytes = 32;

    /// <summary>The letters of a coordinate in base64url without padding: ⌈32 · 4 / 3⌉.</summary>
    public const int CoordinateLetters = 43;

    // P-256 (SEC 2 §2.4.2, FIPS 186-4 D.1.2.3): y² = x³ − 3x + b over the prime field p.
    private static readonly BigInteger P = Parse("ffffffff00000001000000000000000000000000ffffffffffffffffffffffff");
    private static readonly BigInteger B = Parse("5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b");

    private readonly byte[] x;
    private readonly byte[] y;

    private DevicePublicKey(byte[] x, byte[] y)
    {
        this.x = x;
        this.y = y;
        CanonicalJwk = $$"""{"crv":"P-256","kty":"EC","x":"{{Base64Url.EncodeToString(x)}}","y":"{{Base64Url.EncodeToString(y)}}"}""";
        Thumbprint = SHA256.HashData(Encoding.UTF8.GetBytes(CanonicalJwk));
    }

    /// <summary>The x coordinate, 32 bytes big-endian.</summary>
    public ReadOnlySpan<byte> X => x;

    /// <summary>The y coordinate, 32 bytes big-endian.</summary>
    public ReadOnlySpan<byte> Y => y;

    /// <summary>The JWK with the required members of RFC 7638 §3.2 in lexicographic order, without spaces: what is stored and what is hashed.</summary>
    public string CanonicalJwk { get; }

    /// <summary>The RFC 7638 thumbprint: SHA-256 of the UTF-8 of <see cref="CanonicalJwk"/>, 32 bytes (06 <c>PublicKeyThumbprint</c> b32).</summary>
    public ReadOnlyMemory<byte> Thumbprint { get; }

    /// <summary>Reads the public JWK of a device, or says the first thing wrong with it.</summary>
    /// <param name="jwk">The <c>publicKeyJwk</c> of <c>POST /devices</c>.</param>
    /// <param name="key">The key, when there is no problem.</param>
    /// <returns>Null when the key is good; otherwise the first problem, in the order of <see cref="DeviceKeyProblem"/>.</returns>
    public static DeviceKeyProblem? TryRead(JsonElement jwk, out DevicePublicKey? key)
    {
        key = null;
        if (jwk.ValueKind != JsonValueKind.Object)
        {
            return DeviceKeyProblem.NotAnObject;
        }

        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var member in jwk.EnumerateObject())
        {
            if (!members.TryAdd(member.Name, member.Value))
            {
                return DeviceKeyProblem.DuplicateMember;
            }
        }

        if (members.ContainsKey("d"))
        {
            return DeviceKeyProblem.PrivateKeyPresent;
        }

        if (!Is(members, "kty", "EC"))
        {
            return DeviceKeyProblem.WrongKeyType;
        }

        if (!Is(members, "crv", "P-256"))
        {
            return DeviceKeyProblem.WrongCurve;
        }

        if (members.ContainsKey("alg") && !Is(members, "alg", "ES256"))
        {
            return DeviceKeyProblem.WrongAlgorithm;
        }

        if (members.ContainsKey("use") && !Is(members, "use", "sig"))
        {
            return DeviceKeyProblem.WrongUse;
        }

        if (Coordinate(members, "x") is not { } xBytes || Coordinate(members, "y") is not { } yBytes)
        {
            return DeviceKeyProblem.BadCoordinate;
        }

        if (!IsOnCurve(xBytes, yBytes))
        {
            return DeviceKeyProblem.NotOnCurve;
        }

        key = new DevicePublicKey(xBytes, yBytes);
        return null;
    }

    /// <summary>Whether (x, y) is a point of P-256: both below p and y² ≡ x³ − 3x + b (mod p). The point at infinity has no affine form, so it never is.</summary>
    /// <param name="xBytes">The x coordinate, big-endian.</param>
    /// <param name="yBytes">The y coordinate, big-endian.</param>
    public static bool IsOnCurve(ReadOnlySpan<byte> xBytes, ReadOnlySpan<byte> yBytes)
    {
        var px = new BigInteger(xBytes, isUnsigned: true, isBigEndian: true);
        var py = new BigInteger(yBytes, isUnsigned: true, isBigEndian: true);
        if (px >= P || py >= P)
        {
            return false;
        }

        var left = BigInteger.ModPow(py, 2, P);
        var right = (((BigInteger.ModPow(px, 3, P) - (3 * px) + B) % P) + P) % P;
        return left == right;
    }

    private static bool Is(Dictionary<string, JsonElement> members, string name, string expected) =>
        members.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), expected, StringComparison.Ordinal);

    private static byte[]? Coordinate(Dictionary<string, JsonElement> members, string name)
    {
        if (!members.TryGetValue(name, out var value) || value.ValueKind != JsonValueKind.String || value.GetString() is not { } text)
        {
            return null;
        }

        // 43 letters carry 258 bits: the two low bits of the last letter are not part of the key and must be zero, or a second text would name the same
        // key (the BCL throws on them instead of answering false, so they are checked first).
        if (text.Length != CoordinateLetters || !text.All(static letter => LetterValue(letter) >= 0) || (LetterValue(text[^1]) & 0b11) != 0)
        {
            return null;
        }

        var bytes = new byte[CoordinateBytes];
        return Base64Url.TryDecodeFromChars(text, bytes, out var written) && written == CoordinateBytes ? bytes : null;
    }

    // The value of a letter of base64url (RFC 4648 §5), or −1 for any other character.
    private static int LetterValue(char letter) => letter switch
    {
        >= 'A' and <= 'Z' => letter - 'A',
        >= 'a' and <= 'z' => letter - 'a' + 26,
        >= '0' and <= '9' => letter - '0' + 52,
        '-' => 62,
        '_' => 63,
        _ => -1,
    };

    private static BigInteger Parse(string hex) => BigInteger.Parse("0" + hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
