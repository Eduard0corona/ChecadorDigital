using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Modules.Integrity.Contracts.Ledger;
using Jornada.Modules.TimeTracking.Domain.Sync;
using Jornada.Verifier;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>The canonical JSON of the ledger with the library of the verifier, as the module of Integrity provides it in production.</summary>
internal sealed class JcsCanonicalJson : ICanonicalJson
{
    public static readonly JcsCanonicalJson Instance = new();

    public byte[] Sha256(JsonObject value) => SHA256.HashData(Jcs.Canonicalize(value));

    public byte[] Canonicalize(JsonObject value) => Jcs.Canonicalize(value);
}

/// <summary>Envelopes of version 1 written as text, and the reading of them, for the tests of part 13b of BLK-F1-013.</summary>
internal static class Envelopes
{
    /// <summary>An envelope with every member of 07 §7 present and valid, in the order of 07, with a comment that needs escapes and non-ASCII.</summary>
    public const string Full = """
        {
          "v": 1,
          "clientPunchId": "0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15",
          "employeeId": "0193f1c0-7a10-7c3e-8b21-5d4e9a6f1b02",
          "deviceId": "0193f1c0-7a11-7d4f-9c32-6e5fab7f2c13",
          "deviceSeq": 311,
          "type": "BreakStart",
          "breakType": "Meal",
          "segmentKind": "OrderedTravel",
          "time": {
            "deviceWallClock": "2027-01-15T10:30:00.000-06:00",
            "monotonicNs": "8200000000000",
            "bootId": "57",
            "lastSync": {
              "serverInstant": "2027-01-15T14:00:00.000Z",
              "monotonicNs": "1000000000000",
              "bootId": "57",
              "timeToken": "q0ZrAAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxw"
            }
          },
          "captureTz": "America/Mexico_City",
          "evidence": {
            "location": { "lat": "19.432608", "lon": "-99.133209", "accuracyM": 12, "fixAt": "2027-01-15T16:29:58.120Z", "mocked": false, "approximate": true },
            "qr": "JQR1.2XSV.88383192.FX9K",
            "selfieSha256": "ufI8F7a1SGcmR6Cgqv7_HLsiRzDU2EpcdrUn6xcLhxA",
            "kioskIdentification": { "method": "Pin", "employeeNumber": "E-1001", "pinCipher": "AAEC", "cardToken": null }
          },
          "comment": "Llegu\u00e9 \"temprano\" 🚀",
          "appVersion": "1.7.0-rc.1"
        }
        """;

    /// <summary>The members 07 §7 requires, and nothing else.</summary>
    public const string Minimal = """
        {"v":1,"clientPunchId":"0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15","type":"ClockIn","time":{"deviceWallClock":"2027-01-15T09:02:30.000-06:00"},"captureTz":"America/Mexico_City","evidence":{}}
        """;

    public static byte[] Utf8(string json) => Encoding.UTF8.GetBytes(json);

    /// <summary><see cref="Full"/> as a tree, to change one member and write it back.</summary>
    public static JsonObject FullTree() => JsonNode.Parse(Full)!.AsObject();

    /// <summary><see cref="Full"/> with <paramref name="change"/> applied to its tree.</summary>
    public static string FullWith(Action<JsonObject> change)
    {
        var tree = FullTree();
        change(tree);
        return tree.ToJsonString();
    }

    /// <summary><see cref="Full"/> with the member at <paramref name="path"/> (names separated by dots) replaced by the raw JSON <paramref name="rawValue"/>.</summary>
    public static string FullWithRaw(string path, string rawValue)
    {
        const string Marker = "\"__replace_me__\"";
        var names = path.Split('.');
        var json = FullWith(tree =>
        {
            var parent = tree;
            foreach (var name in names[..^1])
            {
                parent = parent[name]!.AsObject();
            }

            parent[names[^1]] = "__replace_me__";
        });
        json.ShouldContain(Marker);
        return json.Replace(Marker, rawValue, StringComparison.Ordinal);
    }

    /// <summary><see cref="Full"/> without the member at <paramref name="path"/>.</summary>
    public static string FullWithout(string path)
    {
        var names = path.Split('.');
        return FullWith(tree =>
        {
            var parent = tree;
            foreach (var name in names[..^1])
            {
                parent = parent[name]!.AsObject();
            }

            parent.Remove(names[^1]).ShouldBeTrue();
        });
    }

    public static EnvelopeV1 Read(string json) => Read(Utf8(json));

    public static EnvelopeV1 Read(byte[] utf8)
    {
        EnvelopeV1Reader.TryRead(utf8, JcsCanonicalJson.Instance, out var envelope, out var refusal).ShouldBeTrue(refusal?.ToString());
        return envelope!;
    }

    public static EnvelopeRefusal Refuse(string json) => Refuse(Utf8(json));

    public static EnvelopeRefusal Refuse(byte[] utf8)
    {
        EnvelopeV1Reader.TryRead(utf8, JcsCanonicalJson.Instance, out var envelope, out var refusal).ShouldBeFalse();
        envelope.ShouldBeNull();
        return refusal!;
    }

    /// <summary>JCS of a JSON text with the library of the verifier.</summary>
    public static byte[] JcsOf(string json) => Jcs.Canonicalize(Utf8(json));
}

/// <summary>An ephemeral P-256 key of a device, test only: the private half lives in this object and is dropped on dispose.</summary>
internal sealed class TestDeviceKey : IDisposable
{
    private readonly ECDsa ecdsa;

    public TestDeviceKey()
        : this(ECDsa.Create(ECCurve.NamedCurves.nistP256))
    {
    }

    private TestDeviceKey(ECDsa ecdsa)
    {
        this.ecdsa = ecdsa;
        var q = ecdsa.ExportParameters(includePrivateParameters: false).Q;
        X = q.X!;
        Y = q.Y!;
    }

    public byte[] X { get; }

    public byte[] Y { get; }

    /// <summary>ECDSA P-256 / SHA-256 in DER, what Android Keystore and the Secure Enclave write.</summary>
    public byte[] SignDer(ReadOnlySpan<byte> message) => ecdsa.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    /// <summary>The same in IEEE P1363 (r‖s, 64 bytes), the form 07 §4.3 did not adopt.</summary>
    public byte[] SignP1363(ReadOnlySpan<byte> message) => ecdsa.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    /// <summary>Signs until <paramref name="accept"/> takes the DER (the BCL draws a fresh nonce each time).</summary>
    public byte[] SignDerUntil(ReadOnlySpan<byte> message, Func<byte[], bool> accept)
    {
        for (var attempt = 0; attempt < 10_000; attempt++)
        {
            var der = SignDer(message);
            if (accept(der))
            {
                return der;
            }
        }

        throw new InvalidOperationException("No signature of the requested shape in 10000 attempts.");
    }

    public void Dispose() => ecdsa.Dispose();
}

/// <summary>
/// A public JWK of P-256 decoded to its two coordinates: what part 11a of BLK-F1-011 will store for a device (its <c>DevicePublicKey</c> is not on this
/// branch). Test only, and as strict as the reference of BLK-F0-002: <c>kty</c> EC, <c>crv</c> P-256, no private <c>d</c>, coordinates in strict base64url.
/// </summary>
internal static class TestJwk
{
    public static (byte[] X, byte[] Y)? Coordinates(JsonElement jwk)
    {
        if (jwk.ValueKind != JsonValueKind.Object || jwk.TryGetProperty("d", out _)
            || !jwk.TryGetProperty("kty", out var kty) || kty.GetString() != "EC"
            || !jwk.TryGetProperty("crv", out var crv) || crv.GetString() != "P-256"
            || !jwk.TryGetProperty("x", out var x) || !jwk.TryGetProperty("y", out var y))
        {
            return null;
        }

        var xBytes = StrictBase64Url.Decode(x.GetString(), P256.ElementLength);
        var yBytes = StrictBase64Url.Decode(y.GetString(), P256.ElementLength);
        return xBytes is null || yBytes is null ? null : (xBytes, yBytes);
    }
}
