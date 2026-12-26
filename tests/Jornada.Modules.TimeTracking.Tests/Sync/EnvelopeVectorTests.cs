using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jornada.Modules.TimeTracking.Domain.Sync;
using Jornada.Verifier;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>
/// The golden vectors of the envelope of version 1 (<c>tests/vectors/envelope-v1/synthetic.json</c>, copied unchanged from BLK-F0-002; 07 §4.3): the reader
/// and the canonicalizer of the ledger rebuild the same JCS and <c>envelopeSha256</c>, the verifier accepts the 100 signatures and refuses the 23 negatives
/// with the verdict the reference gave them, or with the refusal of the schema where 07 refuses the envelope first.
/// </summary>
public sealed class EnvelopeVectorTests
{
    private static readonly Lazy<JsonDocument> File = new(static () =>
        JsonDocument.Parse(System.IO.File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "vectors", "envelope-v1", "synthetic.json"))));

    // The verdict of each negative at the layer of the signature (the reference of BLK-F0-002, VectorExpectations).
    private static readonly Dictionary<string, EnvelopeSignatureVerdict> SignatureLayer = new(StringComparer.Ordinal)
    {
        ["envelope-byte-altered"] = EnvelopeSignatureVerdict.InvalidSignature,
        ["envelope-field-added"] = EnvelopeSignatureVerdict.InvalidSignature,
        ["envelope-field-removed"] = EnvelopeSignatureVerdict.InvalidSignature,
        ["envelope-timestamp-shifted"] = EnvelopeSignatureVerdict.InvalidSignature,
        ["signature-bit-flipped"] = EnvelopeSignatureVerdict.InvalidSignature,
        ["signature-other-key"] = EnvelopeSignatureVerdict.InvalidSignature,
        ["signature-swapped-from-other-envelope"] = EnvelopeSignatureVerdict.InvalidSignature,
        ["signature-p1363"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-der-trailing-bytes"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-empty"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-base64-padding"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-standard-base64-alphabet"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-whitespace"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-ber-long-form-length"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-der-non-minimal-integer"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-s-equals-order"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-r-zero"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["signature-truncated"] = EnvelopeSignatureVerdict.MalformedSignature,
        ["key-point-not-on-curve"] = EnvelopeSignatureVerdict.MalformedKey,
        ["key-wrong-curve"] = EnvelopeSignatureVerdict.MalformedKey,
    };

    // The negatives 07 §7 refuses before any signature: the profile (the reference called them MalformedEnvelope) and additionalProperties: false.
    private static readonly Dictionary<string, EnvelopeRefusal> RefusedByTheReader = new(StringComparer.Ordinal)
    {
        ["envelope-contains-float"] = new(EnvelopeErrorKind.FloatingPointNumber, "$.evidence.location.accuracyM"),
        ["envelope-integer-out-of-safe-range"] = new(EnvelopeErrorKind.IntegerOutOfSafeRange, "$.deviceSeq"),
        ["envelope-non-ascii-key"] = new(EnvelopeErrorKind.NonAsciiKey, "$"),
        ["envelope-field-added"] = new(EnvelopeErrorKind.UnknownMember, "$"),
    };

    // The positives the schema of 07 refuses: the reference of BLK-F0-002 checked the signature and the JCS, not 07 §7 (comment has maxLength 280).
    private static readonly Dictionary<string, EnvelopeRefusal> PositivesOutsideTheSchema = new(StringComparer.Ordinal)
    {
        ["v095-breakstart-offline-no-lastsync-special-comment"] = new(EnvelopeErrorKind.TooLong, "$.comment"),
    };

    private static JsonElement Root => File.Value.RootElement;

    [Fact]
    public void The_file_is_the_synthetic_one_of_BLK_F0_002_with_its_100_signatures_and_23_negatives()
    {
        Root.GetProperty("format").GetString().ShouldBe("jornada-envelope-signature-vectors/v1");
        Root.GetProperty("source").GetString().ShouldBe("synthetic");
        Root.GetProperty("signatureFormat").GetString().ShouldBe("DER");
        Root.GetProperty("vectors").GetArrayLength().ShouldBe(100);
        Root.GetProperty("negative").EnumerateArray().Select(static negative => negative.GetProperty("kind").GetString()!)
            .ShouldBe(SignatureLayer.Keys.Concat(RefusedByTheReader.Keys).Distinct(), ignoreOrder: true);
    }

    [Fact]
    public void Every_positive_vector_is_read_rebuilt_byte_for_byte_and_its_signature_verifies()
    {
        var (x, y) = TestJwk.Coordinates(Root.GetProperty("publicKeyJwk")).ShouldNotBeNull();
        var failures = new List<string>();

        var read = 0;
        foreach (var vector in Root.GetProperty("vectors").EnumerateArray())
        {
            var id = vector.GetProperty("id").GetString()!;
            var jcs = Encoding.UTF8.GetBytes(vector.GetProperty("jcs").GetString()!);
            if (!EnvelopeV1Reader.TryRead(vector.GetProperty("envelope"), JcsCanonicalJson.Instance, out var envelope, out var refusal))
            {
                if (!PositivesOutsideTheSchema.TryGetValue(id, out var expected) || refusal != expected)
                {
                    failures.Add($"{id}: refused {refusal}");
                }

                // Outside 07, still the JCS and the signature of the reference: the layer of the signature agrees with it.
                var rebuilt = Jcs.Canonicalize(JsonMarshal.GetRawUtf8Value(vector.GetProperty("envelope")).ToArray());
                if (!rebuilt.AsSpan().SequenceEqual(jcs) || EnvelopeSignature.Verify(rebuilt, vector.GetProperty("signature").GetString(), x, y) != EnvelopeSignatureVerdict.Valid)
                {
                    failures.Add($"{id}: the layer of the signature disagrees");
                }

                continue;
            }

            read++;
            if (PositivesOutsideTheSchema.ContainsKey(id))
            {
                failures.Add($"{id}: read although 07 refuses it");
            }

            if (!envelope.Canonical.EnvelopeJcs.Span.SequenceEqual(jcs))
            {
                failures.Add($"{id}: JCS differs");
            }

            if (Convert.ToHexStringLower(envelope.Canonical.EnvelopeSha256.Span) != vector.GetProperty("jcsSha256").GetString())
            {
                failures.Add($"{id}: envelopeSha256 differs");
            }

            var time = JsonNode.Parse(vector.GetProperty("jcs").GetString()!)!["time"]!.ToJsonString();
            if (!envelope.Canonical.ClaimedTimeJcs.Span.SequenceEqual(Jcs.Canonicalize(Encoding.UTF8.GetBytes(time))))
            {
                failures.Add($"{id}: claimed time differs");
            }

            var verdict = EnvelopeSignature.Verify(envelope.Canonical.EnvelopeJcs.Span, vector.GetProperty("signature").GetString(), x, y);
            if (verdict != EnvelopeSignatureVerdict.Valid)
            {
                failures.Add($"{id}: {verdict}");
            }
        }

        failures.ShouldBeEmpty();
        read.ShouldBe(99);
    }

    [Fact]
    public void The_raw_text_of_each_positive_vector_is_not_already_canonical_so_the_rebuild_is_not_vacuous()
    {
        var notCanonical = Root.GetProperty("vectors").EnumerateArray()
            .Count(static vector => !JsonMarshal.GetRawUtf8Value(vector.GetProperty("envelope")).SequenceEqual(Encoding.UTF8.GetBytes(vector.GetProperty("jcs").GetString()!)));

        notCanonical.ShouldBe(100);
    }

    [Fact]
    public void Every_negative_gets_the_verdict_of_the_reference_at_the_layer_of_the_signature()
    {
        // The layer of the signature alone: the canonicalizer of the ledger over the JSON received, the key of the vector and the verifier. The envelopes
        // outside the profile never get a JCS; the one with a member added still has one, and its signature does not cover it.
        var failures = new List<string>();
        foreach (var negative in Root.GetProperty("negative").EnumerateArray())
        {
            var kind = negative.GetProperty("kind").GetString()!;
            byte[] jcs;
            try
            {
                jcs = Jcs.Canonicalize(JsonMarshal.GetRawUtf8Value(negative.GetProperty("envelope")).ToArray());
            }
            catch (CanonicalJsonException)
            {
                if (!RefusedByTheReader.ContainsKey(kind) || SignatureLayer.ContainsKey(kind))
                {
                    failures.Add($"{kind}: outside the profile unexpectedly");
                }

                continue;
            }

            var verdict = Verdict(negative, jcs);
            if (!SignatureLayer.TryGetValue(kind, out var expected) || verdict != expected)
            {
                failures.Add($"{kind}: {verdict}");
            }
        }

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void Every_negative_through_the_reader_and_the_verifier_is_refused_and_never_valid()
    {
        // The pipeline of the server: the schema of 07 first, then the signature. "envelope-field-added" is refused by the schema (UnknownMember) before
        // its signature is looked at; both are a Rejected of 07 §4.4, with the reason MalformedEnvelope instead of SignatureInvalid.
        var failures = new List<string>();
        foreach (var negative in Root.GetProperty("negative").EnumerateArray())
        {
            var kind = negative.GetProperty("kind").GetString()!;
            if (!EnvelopeV1Reader.TryRead(negative.GetProperty("envelope"), JcsCanonicalJson.Instance, out var envelope, out var refusal))
            {
                if (!RefusedByTheReader.TryGetValue(kind, out var expectedRefusal) || refusal != expectedRefusal)
                {
                    failures.Add($"{kind}: refused {refusal}");
                }

                continue;
            }

            if (RefusedByTheReader.ContainsKey(kind))
            {
                failures.Add($"{kind}: read");
                continue;
            }

            var verdict = Verdict(negative, envelope.Canonical.EnvelopeJcs.ToArray());
            if (verdict != SignatureLayer[kind])
            {
                failures.Add($"{kind}: {verdict}");
            }
        }

        failures.ShouldBeEmpty();
    }

    [Fact]
    public void The_timeToken_of_the_vectors_fits_the_schema_and_is_43_characters_of_base64url()
    {
        // Synthetic seals (no key of the platform made them): what 07 allows them to be and what part 13b seals is checked, never that they verify.
        var tokens = Root.GetProperty("vectors").EnumerateArray()
            .Select(static vector => vector.GetProperty("envelope").GetProperty("time").GetProperty("lastSync"))
            .Where(static lastSync => lastSync.ValueKind == JsonValueKind.Object)
            .Select(static lastSync => lastSync.GetProperty("timeToken").GetString())
            .ToList();

        tokens.Count.ShouldBe(59);
        tokens.ShouldAllBe(static token => token != null && StrictBase64Url.Decode(token, SHA256.HashSizeInBytes) != null && token.Length == 43);
    }

    private static EnvelopeSignatureVerdict Verdict(JsonElement negative, byte[] jcs)
    {
        var jwk = negative.TryGetProperty("publicKeyJwk", out var own) ? own : Root.GetProperty("publicKeyJwk");

        // A JWK that is not of P-256 is refused where part 11a will store the key; the verifier only ever sees two coordinates.
        return TestJwk.Coordinates(jwk) is { } key
            ? EnvelopeSignature.Verify(jcs, negative.GetProperty("signature").GetString(), key.X, key.Y)
            : EnvelopeSignatureVerdict.MalformedKey;
    }
}
