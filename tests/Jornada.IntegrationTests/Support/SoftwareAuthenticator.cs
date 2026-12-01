using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;

namespace Jornada.IntegrationTests.Support;

/// <summary>
/// A WebAuthn authenticator in software for the tests of the passkeys (W3C WebAuthn Level 3): an ES256 key per credential, attestation <c>none</c>,
/// user presence and user verification, and the JSON that a browser serializes from <c>navigator.credentials.create()</c> and <c>.get()</c>. It answers
/// the options of the server the way a platform authenticator would, so the server checks the real ceremony (challenge, origin, RP ID, signature, flags).
/// </summary>
internal sealed class SoftwareAuthenticator : IDisposable
{
    private const byte UserPresent = 0x01;
    private const byte UserVerified = 0x04;
    private const byte AttestedCredentialData = 0x40;

    private static readonly string[] Transports = ["internal"];

    private readonly Dictionary<string, (ECDsa Key, byte[] UserHandle, uint SignCount)> _credentials = [];

    /// <summary>The origin the browser reports in the client data.</summary>
    public string Origin { get; set; } = "https://localhost";

    /// <summary>Whether the authenticator verifies the user (biometrics or PIN); without it only presence is reported.</summary>
    public bool VerifiesUser { get; set; } = true;

    /// <summary>The credentials created, by their base64url id.</summary>
    public IReadOnlyCollection<string> CredentialIds => _credentials.Keys;

    /// <summary>Answers <c>navigator.credentials.create(options)</c> with a new ES256 credential; returns the RegistrationResponseJSON.</summary>
    public string Create(string creationOptionsJson)
    {
        var options = JsonNode.Parse(creationOptionsJson)!.AsObject();
        var rpId = (string?)options["rp"]?["id"] ?? new Uri(Origin).Host;
        var userHandle = WebEncoders.Base64UrlDecode((string)options["user"]!["id"]!);
        var credentialId = RandomNumberGenerator.GetBytes(32);
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(includePrivateParameters: false);

        var coseKey = Cbor.Map(
            (Cbor.Int(1), Cbor.Int(2)),
            (Cbor.Int(3), Cbor.Int(-7)),
            (Cbor.Int(-1), Cbor.Int(1)),
            (Cbor.Int(-2), Cbor.Bytes(parameters.Q.X!)),
            (Cbor.Int(-3), Cbor.Bytes(parameters.Q.Y!)));
        var attested = new List<byte>();
        attested.AddRange(new byte[16]);
        attested.Add((byte)(credentialId.Length >> 8));
        attested.Add((byte)credentialId.Length);
        attested.AddRange(credentialId);
        attested.AddRange(coseKey);
        var authenticatorData = AuthenticatorData(rpId, (byte)(Flags() | AttestedCredentialData), signCount: 0, attested.ToArray());
        var attestationObject = Cbor.Map(
            (Cbor.Text("fmt"), Cbor.Text("none")),
            (Cbor.Text("attStmt"), Cbor.Map()),
            (Cbor.Text("authData"), Cbor.Bytes(authenticatorData)));
        var clientData = ClientData("webauthn.create", (string)options["challenge"]!);

        var id = WebEncoders.Base64UrlEncode(credentialId);
        _credentials[id] = (key, userHandle, 0);
        return JsonSerializer.Serialize(new
        {
            id,
            rawId = id,
            type = "public-key",
            authenticatorAttachment = "platform",
            response = new
            {
                clientDataJSON = WebEncoders.Base64UrlEncode(clientData),
                attestationObject = WebEncoders.Base64UrlEncode(attestationObject),
                transports = Transports,
            },
            clientExtensionResults = new { },
        });
    }

    /// <summary>
    /// Answers <c>navigator.credentials.get(options)</c> with <paramref name="credentialId"/> (by default the only one, or the first of the allowed ones);
    /// returns the AuthenticationResponseJSON.
    /// </summary>
    public string Get(string requestOptionsJson, string? credentialId = null)
    {
        var options = JsonNode.Parse(requestOptionsJson)!.AsObject();
        var rpId = (string?)options["rpId"] ?? new Uri(Origin).Host;
        var allowed = options["allowCredentials"]?.AsArray().Select(static credential => (string)credential!["id"]!).ToList() ?? [];
        var id = credentialId ?? allowed.FirstOrDefault(_credentials.ContainsKey) ?? _credentials.Keys.First();
        var (key, userHandle, signCount) = _credentials[id];
        _credentials[id] = (key, userHandle, signCount + 1);

        var authenticatorData = AuthenticatorData(rpId, Flags(), signCount + 1, []);
        var clientData = ClientData("webauthn.get", (string)options["challenge"]!);
        var signature = key.SignData([.. authenticatorData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return JsonSerializer.Serialize(new
        {
            id,
            rawId = id,
            type = "public-key",
            authenticatorAttachment = "platform",
            response = new
            {
                clientDataJSON = WebEncoders.Base64UrlEncode(clientData),
                authenticatorData = WebEncoders.Base64UrlEncode(authenticatorData),
                signature = WebEncoders.Base64UrlEncode(signature),
                userHandle = WebEncoders.Base64UrlEncode(userHandle),
            },
            clientExtensionResults = new { },
        });
    }

    public void Dispose()
    {
        foreach (var (key, _, _) in _credentials.Values)
        {
            key.Dispose();
        }
    }

    private byte Flags() => (byte)(UserPresent | (VerifiesUser ? UserVerified : 0));

    private static byte[] AuthenticatorData(string rpId, byte flags, uint signCount, byte[] attestedCredentialData)
    {
        var data = new List<byte>(SHA256.HashData(Encoding.UTF8.GetBytes(rpId))) { flags };
        data.AddRange([(byte)(signCount >> 24), (byte)(signCount >> 16), (byte)(signCount >> 8), (byte)signCount]);
        data.AddRange(attestedCredentialData);
        return [.. data];
    }

    private byte[] ClientData(string type, string challenge) =>
        JsonSerializer.SerializeToUtf8Bytes(new { type, challenge, origin = Origin, crossOrigin = false });

    /// <summary>The few CBOR items (RFC 8949) an attestation object needs: integers, byte and text strings, maps.</summary>
    private static class Cbor
    {
        public static byte[] Int(long value) => value >= 0 ? Head(0, (ulong)value) : Head(1, (ulong)(-1 - value));

        public static byte[] Bytes(byte[] value) => [.. Head(2, (ulong)value.Length), .. value];

        public static byte[] Text(string value)
        {
            var utf8 = Encoding.UTF8.GetBytes(value);
            return [.. Head(3, (ulong)utf8.Length), .. utf8];
        }

        public static byte[] Map(params (byte[] Key, byte[] Value)[] entries) =>
            [.. Head(5, (ulong)entries.Length), .. entries.SelectMany(static entry => entry.Key.Concat(entry.Value))];

        private static byte[] Head(int major, ulong length) => length switch
        {
            < 24 => [(byte)((major << 5) | (int)length)],
            <= byte.MaxValue => [(byte)((major << 5) | 24), (byte)length],
            <= ushort.MaxValue => [(byte)((major << 5) | 25), (byte)(length >> 8), (byte)length],
            _ => [(byte)((major << 5) | 26), (byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length],
        };
    }
}
