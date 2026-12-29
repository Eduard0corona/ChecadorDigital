using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.DeviceKeys.Interop.Tests.Reference;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>An ephemeral P-256 key for tests. The private half never leaves this object and is discarded on dispose.</summary>
internal sealed class TestKey : IDisposable
{
    private readonly ECDsa ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public TestKey()
    {
        var q = ecdsa.ExportParameters(includePrivateParameters: false).Q;
        X = q.X!;
        Y = q.Y!;
        PublicJwk = JwkOf(X, Y);
    }

    /// <summary>X coordinate, 32 bytes big-endian.</summary>
    public byte[] X { get; }

    /// <summary>Y coordinate, 32 bytes big-endian.</summary>
    public byte[] Y { get; }

    /// <summary>The public key as a JWK element, detached from any document.</summary>
    public JsonElement PublicJwk { get; }

    /// <summary>The public key parsed by the reference implementation.</summary>
    public EcP256PublicKey PublicKey
    {
        get
        {
            if (!EcP256PublicKey.TryParseJwk(PublicJwk, out var key, out var error))
            {
                throw new InvalidOperationException($"A freshly generated key must parse: {error}");
            }

            return key;
        }
    }

    /// <summary>ECDSA P-256 / SHA-256 signature in DER (X9.62 / RFC 3279), what Android Keystore and CryptoKit produce.</summary>
    public byte[] SignDer(ReadOnlySpan<byte> message) =>
        ecdsa.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    /// <summary>The same signature in IEEE P1363 (r||s, 64 bytes): the format that was NOT adopted.</summary>
    public byte[] SignP1363(ReadOnlySpan<byte> message) =>
        ecdsa.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    /// <summary>Signs until <paramref name="accept"/> likes the DER bytes (the BCL signs with a fresh random nonce every time).</summary>
    public byte[] SignDerUntil(ReadOnlySpan<byte> message, Func<byte[], bool> accept)
    {
        for (var attempt = 0; attempt < 100_000; attempt++)
        {
            var der = SignDer(message);
            if (accept(der))
            {
                return der;
            }
        }

        throw new InvalidOperationException("No signature with the requested shape was produced in 100000 attempts.");
    }

    public void Dispose() => ecdsa.Dispose();

    /// <summary>Builds a JWK element from raw coordinates (any lengths, so tests can build invalid ones).</summary>
    public static JsonElement JwkOf(byte[] x, byte[] y) =>
        ParseDetached(new JsonObject
        {
            ["kty"] = "EC",
            ["crv"] = "P-256",
            ["x"] = Base64UrlStrict.Encode(x),
            ["y"] = Base64UrlStrict.Encode(y),
        }.ToJsonString());

    /// <summary>Parses JSON into an element that does not depend on a disposed document.</summary>
    public static JsonElement ParseDetached(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
