using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.DeviceKeys.Interop.Tests.Reference;

namespace Jornada.DeviceKeys.Interop.Tests.Vectors;

/// <summary>
/// Builds <c>tests/vectors/envelope-v1/synthetic.json</c>: 100 valid and 23 negative vectors signed by an EPHEMERAL P-256 key
/// generated in .NET. The private key lives only in this method's stack frame; it is never exported, logged or stored.
/// </summary>
/// <remarks>
/// Envelopes follow 05 section 6.2 with 100% fictitious data (seeded generator, fictitious UUIDv7, no real people, places of
/// work or devices). Synthetic vectors do NOT count toward the go/no-go verdict of BLK-F0-002: they prove the .NET side
/// (canonicalizer and verifier) and give BLK-F1-003/F1-006 and the TypeScript side a shared contract. Only
/// <c>source = "device"</c> files, exported from real phones, prove the native side.
/// </remarks>
public static class SyntheticVectorBuilder
{
    /// <summary>Number of valid vectors in the synthetic file.</summary>
    public const int PositiveCount = 100;

    private const ulong Seed = 0x4A4F524E414441UL;
    private const string EmployeeId = "0193f1c0-7a10-7c3e-8b21-5d4e9a6f1b02";
    private const string DeviceId = "0193f1c0-7a11-7d4f-9c32-6e5fab7f2c13";

    private static readonly JsonSerializerOptions CompactJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string[] PunchTypes = ["ClockIn", "ClockOut", "BreakStart", "BreakEnd"];

    private static readonly string[] ModeLabels = ["online", "offline-anchored", "offline-no-lastsync"];

    private static readonly string[] AppVersions = ["1.6.0", "1.6.1", "1.7.0-rc.1"];

    private static readonly (string Zone, int OffsetHours, long LatMicro, long LonMicro)[] Zones =
    [
        ("America/Mexico_City", -6, 19_432_608, -99_133_209),
        ("America/Mexico_City", -6, 19_432_608, -99_133_209),
        ("America/Mexico_City", -6, 20_659_698, -103_349_609),
        ("America/Cancun", -5, 21_161_908, -86_851_528),
        ("America/Hermosillo", -7, 29_072_967, -110_955_919),
        ("America/Tijuana", -8, 32_514_947, -117_038_247),
    ];

    private static readonly string[] PlainComments =
    [
        "Llegué temprano por cambio de turno",
        "Salida a comer ☕ regreso en 30 min",
        "Visita a cliente en sucursal Norte 🚗",
        "Reunión con proveedor, volví a las 4",
        "Cobertura de turno de un compañero 👍",
        "Tráfico en el Periférico, ¡perdón!",
        "Inicio de jornada en planta Querétaro",
        "Descanso corto",
        "Año nuevo, ñoño: ÁÉÍÓÚ áéíóú ü",
    ];

    // Hand-picked strings that exercise every escape rule of the restricted JCS profile.
    private static readonly Dictionary<int, string> SpecialComments = new()
    {
        [8] = "Dijo \"listo\" y siguió por C:\\ruta\\archivo",
        [19] = "l\u00ednea uno\nl\u00ednea dos\tcon tab\r\nfin \u0001\u0008\u000c\u001f",
        [31] = "<b>negrita</b> & \"comillas\" > menor' \u007f",
        [44] = "separador\u2028de l\u00ednea\u2029y p\u00e1rrafo",
        [52] = "Hecho \U0001F600 \U0001F680 \U0001D11E \U0001F1F2\U0001F1FD fin",
        [63] = string.Empty,
        [71] = "a/b \u0080 \u07ff \u0800 \uffff \U0010FFFF",
        [86] = "NUL:\u0000 fin",
        [94] = new string('x', 400) + "Ñ",
    };

    /// <summary>Returns the complete content of <c>synthetic.json</c> (UTF-8, LF, final newline).</summary>
    /// <param name="createdAtUtc">Generation instant recorded in the file (the only non-deterministic value besides the signatures).</param>
    public static byte[] Build(DateTimeOffset createdAtUtc)
    {
        var random = new DeterministicRandom(Seed);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var jwk = ToJwk(key);
        var otherJwk = ToJwk(otherKey);

        var vectors = BuildPositives(random, key);
        var negatives = BuildNegatives(vectors, jwk, otherJwk);
        SelfCheck(vectors, negatives, jwk);
        return Serialize(createdAtUtc, jwk, vectors, negatives);
    }

    private static List<GeneratedVector> BuildPositives(DeterministicRandom random, ECDsa key)
    {
        var sequence = new EnvelopeSequence(random);
        var vectors = new List<GeneratedVector>(PositiveCount);
        for (var index = 0; index < PositiveCount; index++)
        {
            var (envelope, label) = sequence.Next(index);

            // Every tenth envelope is written to the file with all member names in REVERSE order. The signature still covers
            // JCS(envelope), so it must verify: the server rebuilds the canonical form from whatever order arrives.
            var reordered = index % 10 == 7;
            var written = reordered ? (JsonObject)Reverse(envelope)! : envelope;
            var jcs = RestrictedJcs.Canonicalize(written.ToJsonString(CompactJson));
            if (reordered && !string.Equals(jcs, RestrictedJcs.Canonicalize(envelope.ToJsonString(CompactJson)), StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Reordering the members changed the canonical form.");
            }

            var der = key.SignData(RestrictedJcs.ToUtf8(jcs), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            var id = string.Create(CultureInfo.InvariantCulture, $"v{index + 1:D3}-{label}{(reordered ? "-reordered-keys" : string.Empty)}");
            vectors.Add(new GeneratedVector(id, written, jcs, RestrictedJcs.Sha256Hex(jcs), der, Base64UrlStrict.Encode(der)));
        }

        return vectors;
    }

    private static List<GeneratedNegative> BuildNegatives(List<GeneratedVector> vectors, JsonObject jwk, JsonObject otherJwk)
    {
        var baseVector = vectors[3];
        var otherVector = vectors[8];
        var negatives = new List<GeneratedNegative>();

        void Add(string kind, JsonNode envelope, string signature, JsonNode? key = null) =>
            negatives.Add(new GeneratedNegative(
                string.Create(CultureInfo.InvariantCulture, $"n{negatives.Count + 1:D2}-{kind}"),
                kind,
                envelope,
                signature,
                key));

        // Envelope tampering: the signature is the genuine one of the original envelope.
        var altered = Clone(baseVector.Envelope);
        var employee = altered["employeeId"]!.GetValue<string>();
        altered["employeeId"] = employee[..^1] + (employee[^1] == '0' ? '1' : '0');
        Add("envelope-byte-altered", altered, baseVector.Signature);

        var added = Clone(baseVector.Envelope);
        added["extra"] = "x";
        Add("envelope-field-added", added, baseVector.Signature);

        var removed = Clone(baseVector.Envelope);
        removed.Remove("comment");
        Add("envelope-field-removed", removed, baseVector.Signature);

        var shifted = Clone(baseVector.Envelope);
        var wallClock = shifted["time"]!["deviceWallClock"]!.GetValue<string>();
        var shiftedDigit = (char)('0' + ((wallClock[18] - '0' + 1) % 10));
        shifted["time"]!["deviceWallClock"] = wallClock[..18] + shiftedDigit + wallClock[19..];
        Add("envelope-timestamp-shifted", shifted, baseVector.Signature);

        // Signature tampering and substitution.
        var flipped = (byte[])baseVector.Der.Clone();
        flipped[10] ^= 0x01;
        Add("signature-bit-flipped", Clone(baseVector.Envelope), Base64UrlStrict.Encode(flipped));
        Add("signature-other-key", Clone(baseVector.Envelope), baseVector.Signature, otherJwk.DeepClone());
        Add("signature-swapped-from-other-envelope", Clone(baseVector.Envelope), otherVector.Signature);

        // Malformed signature shapes.
        var (r, s) = SignatureForge.Split(baseVector.Der);
        Add("signature-p1363", Clone(baseVector.Envelope), Base64UrlStrict.Encode(SignatureForge.ToP1363(r, s)));
        Add("signature-der-trailing-bytes", Clone(baseVector.Envelope), Base64UrlStrict.Encode(SignatureForge.AppendTrailing(baseVector.Der, 0x00)));
        Add("signature-empty", Clone(baseVector.Envelope), string.Empty);

        var padded = vectors.First(v => v.Der.Length % 3 != 0);
        Add("signature-base64-padding", Clone(padded.Envelope), Convert.ToBase64String(padded.Der).Replace('+', '-').Replace('/', '_'));

        var urlSafeSymbols = vectors.First(v => v.Signature.Contains('-', StringComparison.Ordinal) || v.Signature.Contains('_', StringComparison.Ordinal));
        Add(
            "signature-standard-base64-alphabet",
            Clone(urlSafeSymbols.Envelope),
            urlSafeSymbols.Signature.Replace('-', '+').Replace('_', '/'));

        Add("signature-whitespace", Clone(baseVector.Envelope), baseVector.Signature + "\n");
        Add("signature-ber-long-form-length", Clone(baseVector.Envelope), Base64UrlStrict.Encode(SignatureForge.WithBerLongFormLength(baseVector.Der)));

        var shortR = vectors.First(v => SignatureForge.Split(v.Der).R.ToByteArray(isUnsigned: true, isBigEndian: true)[0] < 0x80);
        Add("signature-der-non-minimal-integer", Clone(shortR.Envelope), Base64UrlStrict.Encode(SignatureForge.WithNonMinimalR(shortR.Der)));

        Add("signature-s-equals-order", Clone(baseVector.Envelope), Base64UrlStrict.Encode(SignatureForge.ToDer(r, P256Curve.Order)));
        Add("signature-r-zero", Clone(baseVector.Envelope), Base64UrlStrict.Encode(SignatureForge.ToDer(BigInteger.Zero, s)));
        Add("signature-truncated", Clone(baseVector.Envelope), Base64UrlStrict.Encode(baseVector.Der.AsSpan(0, baseVector.Der.Length - 3)));

        // Envelopes outside the restricted JCS profile (the signature is the genuine one of the original envelope).
        var withFloat = Clone(baseVector.Envelope);
        withFloat["evidence"]!["location"] = new JsonObject
        {
            ["lat"] = "19.432608",
            ["lon"] = "-99.133209",
            ["accuracyM"] = JsonValue.Create(12.5),
            ["fixAt"] = "2027-01-15T15:01:55.000Z",
            ["mocked"] = false,
            ["approximate"] = false,
        };
        Add("envelope-contains-float", withFloat, baseVector.Signature);

        var tooBig = Clone(baseVector.Envelope);
        tooBig["deviceSeq"] = JsonValue.Create(9_007_199_254_740_993L);
        Add("envelope-integer-out-of-safe-range", tooBig, baseVector.Signature);

        var nonAscii = Clone(baseVector.Envelope);
        nonAscii["se\u00f1al"] = "x";
        Add("envelope-non-ascii-key", nonAscii, baseVector.Signature);

        // Invalid public keys (the file key is replaced by publicKeyJwk).
        var offCurve = (JsonObject)jwk.DeepClone();
        var y = Base64UrlStrict.TryDecode(offCurve["y"]!.GetValue<string>(), out var yBytes) ? yBytes : throw new InvalidOperationException("Bad JWK.");
        y[^1] ^= 0x01;
        offCurve["y"] = Base64UrlStrict.Encode(y);
        Add("key-point-not-on-curve", Clone(baseVector.Envelope), baseVector.Signature, offCurve);

        var wrongCurve = (JsonObject)jwk.DeepClone();
        wrongCurve["crv"] = "P-384";
        Add("key-wrong-curve", Clone(baseVector.Envelope), baseVector.Signature, wrongCurve);

        return negatives;
    }

    /// <summary>The generator proves its own output with the reference verifier before anything is written.</summary>
    private static void SelfCheck(List<GeneratedVector> vectors, List<GeneratedNegative> negatives, JsonObject jwk)
    {
        foreach (var vector in vectors)
        {
            var result = VerifyNode(vector.Envelope, vector.Signature, jwk);
            if (result.Status != VerificationStatus.Valid)
            {
                throw new InvalidOperationException($"Generated vector {vector.Id} does not verify: {result.Status} {result.Detail}");
            }
        }

        foreach (var negative in negatives)
        {
            var result = VerifyNode(negative.Envelope, negative.Signature, negative.PublicKeyJwk ?? jwk);
            if (!VectorExpectations.StatusByKind.TryGetValue(negative.Kind, out var expected))
            {
                throw new InvalidOperationException($"Negative kind '{negative.Kind}' has no expected status in VectorExpectations.");
            }

            if (result.Status != expected)
            {
                throw new InvalidOperationException(
                    $"Negative {negative.Id} ({negative.Kind}) expected {expected} but the reference verifier returned {result.Status}: {result.Detail}");
            }
        }
    }

    private static EnvelopeVerification VerifyNode(JsonNode envelope, string signature, JsonNode jwk)
    {
        using var envelopeDocument = JsonDocument.Parse(envelope.ToJsonString(CompactJson));
        using var jwkDocument = JsonDocument.Parse(jwk.ToJsonString(CompactJson));
        return EnvelopeSignatureVerifier.Verify(envelopeDocument.RootElement, signature, jwkDocument.RootElement);
    }

    private static byte[] Serialize(DateTimeOffset createdAtUtc, JsonObject jwk, List<GeneratedVector> vectors, List<GeneratedNegative> negatives)
    {
        using var stream = new MemoryStream();
        var options = new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, NewLine = "\n" };
        using (var writer = new Utf8JsonWriter(stream, options))
        {
            writer.WriteStartObject();
            writer.WriteString("format", VectorFile.ExpectedFormat);
            writer.WriteString("source", VectorFile.SyntheticSource);
            writer.WriteString("generator", "Jornada.DeviceKeys.Interop.Tests SyntheticVectorGenerator (BLK-F0-002): .NET ECDsa P-256, ephemeral key never stored");
            writer.WriteString("createdAt", createdAtUtc.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));

            writer.WriteStartObject("device");
            writer.WriteString("platform", "synthetic");
            writer.WriteString("model", "dotnet-ecdsa-ephemeral");
            writer.WriteString("osVersion", "n/a");
            writer.WriteString("keyStorageLevel", "Synthetic");
            writer.WriteString("appVersion", "n/a");
            writer.WriteEndObject();

            writer.WritePropertyName("publicKeyJwk");
            writer.WriteRawValue(jwk.ToJsonString(CompactJson));
            writer.WriteString("signatureFormat", "DER");

            writer.WriteStartArray("vectors");
            foreach (var vector in vectors)
            {
                writer.WriteStartObject();
                writer.WriteString("id", vector.Id);
                writer.WritePropertyName("envelope");
                writer.WriteRawValue(vector.Envelope.ToJsonString(CompactJson));
                writer.WriteString("jcs", vector.Jcs);
                writer.WriteString("jcsSha256", vector.JcsSha256);
                writer.WriteString("signature", vector.Signature);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            writer.WriteStartArray("negative");
            foreach (var negative in negatives)
            {
                writer.WriteStartObject();
                writer.WriteString("id", negative.Id);
                writer.WriteString("kind", negative.Kind);
                writer.WritePropertyName("envelope");
                writer.WriteRawValue(negative.Envelope.ToJsonString(CompactJson));
                writer.WriteString("signature", negative.Signature);
                if (negative.PublicKeyJwk is not null)
                {
                    writer.WritePropertyName("publicKeyJwk");
                    writer.WriteRawValue(negative.PublicKeyJwk.ToJsonString(CompactJson));
                }

                writer.WriteString("expect", "invalid");
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    private static JsonObject ToJwk(ECDsa key)
    {
        var q = key.ExportParameters(includePrivateParameters: false).Q;
        return new JsonObject
        {
            ["kty"] = "EC",
            ["crv"] = "P-256",
            ["x"] = Base64UrlStrict.Encode(q.X!),
            ["y"] = Base64UrlStrict.Encode(q.Y!),
        };
    }

    private static JsonObject Clone(JsonObject node) => (JsonObject)node.DeepClone();

    private static JsonNode? Reverse(JsonNode? node) =>
        node switch
        {
            null => null,
            JsonObject obj => new JsonObject(obj.Reverse().Select(p => new KeyValuePair<string, JsonNode?>(p.Key, Reverse(p.Value)))),
            JsonArray array => new JsonArray(array.Select(Reverse).ToArray()),
            _ => node.DeepClone(),
        };

    private sealed record GeneratedVector(string Id, JsonObject Envelope, string Jcs, string JcsSha256, byte[] Der, string Signature);

    private sealed record GeneratedNegative(string Id, string Kind, JsonNode Envelope, string Signature, JsonNode? PublicKeyJwk);

    /// <summary>Produces the fictitious envelopes in order: deviceSeq increases and time moves forward.</summary>
    private sealed class EnvelopeSequence(DeterministicRandom random)
    {
        private static readonly DateTimeOffset Start = new(2027, 1, 15, 14, 0, 0, TimeSpan.Zero);

        private DateTimeOffset cursor = Start;
        private int deviceSeq = 300;
        private int bootId = 57;

        public (JsonObject Envelope, string Label) Next(int index)
        {
            var type = PunchTypes[index % PunchTypes.Length];
            var mode = (index / PunchTypes.Length) % ModeLabels.Length;
            var (zone, offsetHours, latMicro, lonMicro) = random.Pick(Zones);

            cursor = cursor.AddMilliseconds(random.Next(40_000, 900_000));
            deviceSeq += random.Chance(8) ? random.Next(2, 5) : 1;

            // Every 13th vector uses a monotonic counter above 2^53 to show why it travels as a string.
            var monotonicOrigin = index % 13 == 9 ? 9_100_000_000_000_000L : 812_345_678_901_234L;
            var monotonicNs = monotonicOrigin + (long)(cursor - Start).TotalMilliseconds * 1_000_000L;

            var skewMinutes = index % 9 == 4 ? random.Next(-30, 31) : 0;
            var wallClock = cursor.ToOffset(TimeSpan.FromHours(offsetHours)).AddMinutes(skewMinutes);

            // lastSync is absent offline when the phone never synced, and also on some online punches (first use, no prior GET /time).
            var withoutLastSync = mode == 2 || (mode == 0 && index % 6 == 0);
            var rebootedAfterSync = mode == 1 && index % 7 == 3;
            JsonNode? lastSync = null;
            var timeBootId = bootId.ToString(CultureInfo.InvariantCulture);
            var timeMonotonicNs = monotonicNs;
            if (!withoutLastSync)
            {
                var syncAgoSeconds = mode == 0 ? random.Next(2, 120) : random.Next(600, 72_000);
                lastSync = new JsonObject
                {
                    ["serverInstant"] = FormatInstant(cursor.AddSeconds(-syncAgoSeconds)),
                    ["monotonicNs"] = (monotonicNs - (syncAgoSeconds * 1_000_000_000L)).ToString(CultureInfo.InvariantCulture),
                    ["bootId"] = bootId.ToString(CultureInfo.InvariantCulture),
                    ["timeToken"] = Base64UrlStrict.Encode(random.NextBytes(32)),
                };

                if (rebootedAfterSync)
                {
                    // The phone rebooted after the last sync: new bootId and a counter that restarted from a small value.
                    timeBootId = (bootId + 1).ToString(CultureInfo.InvariantCulture);
                    timeMonotonicNs = random.Next(60, 3_600) * 1_000_000_000L;
                }
            }

            var hasLocation = random.Chance(70);
            JsonNode? location = hasLocation
                ? new JsonObject
                {
                    ["lat"] = FormatDegrees(latMicro + random.Next(-50_000, 50_000)),
                    ["lon"] = FormatDegrees(lonMicro + random.Next(-50_000, 50_000)),
                    ["accuracyM"] = random.Next(3, 80),
                    ["fixAt"] = FormatInstant(cursor.AddSeconds(-random.Next(1, 20))),
                    ["mocked"] = random.Chance(5),
                    ["approximate"] = random.Chance(10),
                }
                : null;

            var qr = random.Chance(25)
                ? string.Create(CultureInfo.InvariantCulture, $"JQR1.{RandomCode(4)}.{random.Next(10_000_000, 99_999_999)}.{RandomCode(4)}")
                : null;
            var selfie = random.Chance(50) ? Base64UrlStrict.Encode(random.NextBytes(32)) : null;

            string? comment;
            var special = SpecialComments.TryGetValue(index, out var specialComment);
            if (special)
            {
                comment = specialComment;
            }
            else
            {
                comment = random.Chance(35) ? random.Pick(PlainComments) : null;
            }

            var envelope = new JsonObject
            {
                ["v"] = 1,
                ["clientPunchId"] = NextUuidV7(cursor),
                ["employeeId"] = EmployeeId,
                ["deviceId"] = DeviceId,
                ["deviceSeq"] = deviceSeq,
                ["type"] = type,
                ["time"] = new JsonObject
                {
                    ["deviceWallClock"] = wallClock.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
                    ["monotonicNs"] = timeMonotonicNs.ToString(CultureInfo.InvariantCulture),
                    ["bootId"] = timeBootId,
                    ["lastSync"] = lastSync,
                },
                ["captureTz"] = zone,
                ["evidence"] = new JsonObject
                {
                    ["location"] = location,
                    ["qr"] = qr,
                    ["selfieSha256"] = selfie,
                },
                ["comment"] = comment,
                ["appVersion"] = random.Pick(AppVersions),
            };

            var label = $"{type.ToLowerInvariant()}-{ModeLabels[mode]}"
                + (mode == 0 && withoutLastSync ? "-no-lastsync" : string.Empty)
                + (rebootedAfterSync ? "-rebooted" : string.Empty)
                + (special ? "-special-comment" : string.Empty);
            return (envelope, label);
        }

        private string NextUuidV7(DateTimeOffset at)
        {
            var bytes = new byte[16];
            var unixMs = at.ToUnixTimeMilliseconds();
            for (var i = 0; i < 6; i++)
            {
                bytes[i] = (byte)(unixMs >> (8 * (5 - i)));
            }

            random.NextBytes(10).CopyTo(bytes, 6);
            bytes[6] = (byte)((bytes[6] & 0x0F) | 0x70);
            bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

            var hex = Convert.ToHexStringLower(bytes);
            return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
        }

        private string RandomCode(int length)
        {
            const string alphabet = "ABCDEFGHJKMNPQRSTVWXYZ23456789";
            var chars = new char[length];
            for (var i = 0; i < length; i++)
            {
                chars[i] = alphabet[random.Next(0, alphabet.Length)];
            }

            return new string(chars);
        }

        private static string FormatInstant(DateTimeOffset instant) =>
            instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

        private static string FormatDegrees(long micro)
        {
            var absolute = Math.Abs(micro);
            return string.Create(CultureInfo.InvariantCulture, $"{(micro < 0 ? "-" : string.Empty)}{absolute / 1_000_000}.{absolute % 1_000_000:D6}");
        }
    }
}
