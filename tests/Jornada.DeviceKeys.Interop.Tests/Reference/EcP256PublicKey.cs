using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;

namespace Jornada.DeviceKeys.Interop.Tests.Reference;

/// <summary>A validated NIST P-256 public key built from a JWK (RFC 7517 / RFC 7518 section 6.2.1).</summary>
/// <remarks>
/// Accepted: <c>{"kty":"EC","crv":"P-256","x":...,"y":...}</c> with each coordinate as fixed-size (32 bytes) base64url
/// without padding and a point that lies on the curve. Optional <c>alg</c> must be <c>ES256</c> and <c>use</c> must be
/// <c>sig</c>. A JWK that carries <c>d</c> (private scalar) is rejected: private key material must never be registered.
/// </remarks>
public sealed class EcP256PublicKey
{
    private readonly byte[] x;
    private readonly byte[] y;

    private EcP256PublicKey(byte[] x, byte[] y)
    {
        this.x = x;
        this.y = y;
    }

    /// <summary>Big-endian X coordinate (32 bytes).</summary>
    public ReadOnlySpan<byte> X => x;

    /// <summary>Big-endian Y coordinate (32 bytes).</summary>
    public ReadOnlySpan<byte> Y => y;

    /// <summary>Parses a JWK given as JSON text.</summary>
    public static bool TryParseJwk(string jwkJson, [NotNullWhen(true)] out EcP256PublicKey? key, [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(jwkJson);

        try
        {
            using var document = JsonDocument.Parse(jwkJson);
            return TryParseJwk(document.RootElement, out key, out error);
        }
        catch (JsonException)
        {
            key = null;
            error = "JWK is not valid JSON";
            return false;
        }
    }

    /// <summary>Parses a JWK given as a JSON element.</summary>
    public static bool TryParseJwk(JsonElement jwk, [NotNullWhen(true)] out EcP256PublicKey? key, [NotNullWhen(false)] out string? error)
    {
        key = null;

        if (jwk.ValueKind != JsonValueKind.Object)
        {
            error = "JWK must be a JSON object";
            return false;
        }

        var members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in jwk.EnumerateObject())
        {
            if (!members.TryAdd(property.Name, property.Value))
            {
                error = "JWK has a duplicate member";
                return false;
            }
        }

        if (members.ContainsKey("d"))
        {
            error = "JWK contains private key material ('d'); only public keys are accepted";
            return false;
        }

        if (!TryGetString(members, "kty", out var kty) || kty != "EC")
        {
            error = "JWK 'kty' must be \"EC\"";
            return false;
        }

        if (!TryGetString(members, "crv", out var crv) || crv != "P-256")
        {
            error = "JWK 'crv' must be \"P-256\"";
            return false;
        }

        if (members.ContainsKey("alg") && (!TryGetString(members, "alg", out var alg) || alg != "ES256"))
        {
            error = "JWK 'alg', when present, must be \"ES256\"";
            return false;
        }

        if (members.ContainsKey("use") && (!TryGetString(members, "use", out var use) || use != "sig"))
        {
            error = "JWK 'use', when present, must be \"sig\"";
            return false;
        }

        if (!TryGetCoordinate(members, "x", out var xBytes, out error) || !TryGetCoordinate(members, "y", out var yBytes, out error))
        {
            return false;
        }

        if (!P256Curve.IsOnCurve(P256Curve.ToInteger(xBytes), P256Curve.ToInteger(yBytes)))
        {
            error = "the point (x, y) is not on the P-256 curve";
            return false;
        }

        key = new EcP256PublicKey(xBytes, yBytes);
        error = null;
        return true;
    }

    /// <summary>Creates a BCL verification key. The caller owns and must dispose the result.</summary>
    internal ECDsa CreateEcdsa()
    {
        var parameters = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = (byte[])x.Clone(), Y = (byte[])y.Clone() },
        };
        return ECDsa.Create(parameters);
    }

    private static bool TryGetString(Dictionary<string, JsonElement> members, string name, [NotNullWhen(true)] out string? value)
    {
        value = null;
        if (!members.TryGetValue(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString();
        return value is not null;
    }

    private static bool TryGetCoordinate(
        Dictionary<string, JsonElement> members,
        string name,
        [NotNullWhen(true)] out byte[]? bytes,
        [NotNullWhen(false)] out string? error)
    {
        bytes = null;

        if (!TryGetString(members, name, out var text))
        {
            error = $"JWK '{name}' is missing or is not a string";
            return false;
        }

        if (!Base64UrlStrict.TryDecode(text, out var decoded))
        {
            error = $"JWK '{name}' is not base64url without padding";
            return false;
        }

        if (decoded.Length != P256Curve.ElementLength)
        {
            error = $"JWK '{name}' must be exactly {P256Curve.ElementLength} bytes (fixed-size coordinate)";
            return false;
        }

        bytes = decoded;
        error = null;
        return true;
    }
}
