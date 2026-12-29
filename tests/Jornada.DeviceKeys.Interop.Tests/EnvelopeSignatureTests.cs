using System.Text.Json.Nodes;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Jornada.DeviceKeys.Interop.Tests.Vectors;
using Shouldly;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// The server-side flow of 07 section 4.3: rebuild JCS(envelope) from the JSON received, verify the ES256 signature over its
/// UTF-8 bytes, and derive <c>envelopeSha256</c>. These tests sign with an ephemeral key; the golden files cover real output.
/// </summary>
[Trait("Block", "BLK-F0-002")]
public class EnvelopeSignatureTests
{
    private const string Envelope =
        "{\"v\":1,\"clientPunchId\":\"0193f2a9-5c3e-7b1a-8d4f-2e6a9c0b7d15\",\"deviceSeq\":311,\"type\":\"ClockIn\","
        + "\"time\":{\"deviceWallClock\":\"2027-01-15T09:02:30.000-06:00\",\"monotonicNs\":\"812345678901234\",\"bootId\":\"57\",\"lastSync\":null},"
        + "\"evidence\":{\"location\":{\"lat\":\"19.432608\",\"lon\":\"-99.133209\",\"accuracyM\":12},\"qr\":null},"
        + "\"comment\":\"Llegué temprano 🚀\"}";

    private static string Sign(TestKey key, string envelopeJson) =>
        Base64UrlStrict.Encode(key.SignDer(RestrictedJcs.ToUtf8(RestrictedJcs.Canonicalize(envelopeJson))));

    [Fact]
    public void An_envelope_signed_over_its_JCS_verifies_and_exposes_the_hash_that_enters_the_ledger()
    {
        using var key = new TestKey();

        var result = EnvelopeSignatureVerifier.Verify(Envelope, Sign(key, Envelope), key.PublicJwk);

        result.Status.ShouldBe(VerificationStatus.Valid, result.Detail);
        result.Jcs.ShouldBe(RestrictedJcs.Canonicalize(Envelope));
        result.EnvelopeSha256.ShouldBe(RestrictedJcs.Sha256Hex(result.Jcs!));
    }

    [Fact]
    public void Re_sending_the_envelope_with_its_members_in_another_order_keeps_the_original_signature_valid()
    {
        // Decision (documented in EnvelopeSignatureVerifier): the server rebuilds JCS from the JSON it receives, so the order
        // of arrival is irrelevant. This is what lets a client in any language serialize the envelope however it likes.
        using var key = new TestKey();
        var signature = Sign(key, Envelope);
        var reversed = ReverseMembers(JsonNode.Parse(Envelope)!).ToJsonString();

        reversed.ShouldNotBe(Envelope, "the test is not vacuous: the member order changed");
        var original = EnvelopeSignatureVerifier.Verify(Envelope, signature, key.PublicJwk);
        var reordered = EnvelopeSignatureVerifier.Verify(reversed, signature, key.PublicJwk);

        reordered.Status.ShouldBe(VerificationStatus.Valid, reordered.Detail);
        reordered.EnvelopeSha256.ShouldBe(original.EnvelopeSha256);
    }

    [Fact]
    public void Insignificant_whitespace_and_escape_spelling_in_the_received_JSON_do_not_matter()
    {
        using var key = new TestKey();
        var signature = Sign(key, Envelope);
        var pretty = JsonNode.Parse(Envelope)!.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

        EnvelopeSignatureVerifier.Verify(pretty, signature, key.PublicJwk).Status.ShouldBe(VerificationStatus.Valid);
        EnvelopeSignatureVerifier.Verify(Envelope.Replace("Llegué", "Llegu\\u00e9", StringComparison.Ordinal), signature, key.PublicJwk).Status
            .ShouldBe(VerificationStatus.Valid);
    }

    [Theory]
    [InlineData("\"deviceSeq\":311", "\"deviceSeq\":312")]
    [InlineData("\"type\":\"ClockIn\"", "\"type\":\"ClockOut\"")]
    [InlineData("2027-01-15T09:02:30.000-06:00", "2027-01-15T09:02:31.000-06:00")]
    [InlineData("\"bootId\":\"57\"", "\"bootId\":\"58\"")]
    [InlineData("\"lastSync\":null", "\"lastSync\":{}")]
    [InlineData("\"accuracyM\":12", "\"accuracyM\":13")]
    [InlineData("\"v\":1", "\"v\":2")]
    public void Altering_any_signed_field_invalidates_the_signature(string original, string replacement)
    {
        using var key = new TestKey();
        var signature = Sign(key, Envelope);
        var tampered = Envelope.Replace(original, replacement, StringComparison.Ordinal);

        tampered.ShouldNotBe(Envelope);
        EnvelopeSignatureVerifier.Verify(tampered, signature, key.PublicJwk).Status.ShouldBe(VerificationStatus.InvalidSignature);
    }

    [Fact]
    public void Adding_or_removing_a_member_invalidates_the_signature()
    {
        using var key = new TestKey();
        var signature = Sign(key, Envelope);
        var added = JsonNode.Parse(Envelope)!.AsObject();
        added["extra"] = "x";
        var removed = JsonNode.Parse(Envelope)!.AsObject();
        removed.Remove("comment");

        EnvelopeSignatureVerifier.Verify(added.ToJsonString(), signature, key.PublicJwk).Status.ShouldBe(VerificationStatus.InvalidSignature);
        EnvelopeSignatureVerifier.Verify(removed.ToJsonString(), signature, key.PublicJwk).Status.ShouldBe(VerificationStatus.InvalidSignature);
    }

    [Fact]
    public void An_envelope_with_a_duplicate_member_is_malformed_because_parsers_disagree_on_which_one_wins()
    {
        // First-wins and last-wins parsers read different envelopes from the same bytes: a classic signature-bypass shape.
        using var key = new TestKey();

        var result = EnvelopeSignatureVerifier.Verify("{\"a\":1,\"a\":2}", "MAYCAQEC", key.PublicJwk);

        result.Status.ShouldBe(VerificationStatus.MalformedEnvelope);
        result.Detail.ShouldNotBeNull().ShouldContain("DuplicateKey");
    }

    [Fact]
    public void An_envelope_with_a_floating_point_number_is_malformed_not_silently_rounded()
    {
        using var key = new TestKey();

        var result = EnvelopeSignatureVerifier.Verify("{\"evidence\":{\"location\":{\"accuracyM\":12.5}}}", "MAYCAQEC", key.PublicJwk);

        result.Status.ShouldBe(VerificationStatus.MalformedEnvelope);
        result.Jcs.ShouldBeNull();
    }

    [Fact]
    public void An_envelope_outside_the_profile_is_malformed_even_when_the_signature_is_also_malformed()
    {
        using var key = new TestKey();

        EnvelopeSignatureVerifier.Verify("{\"n\":1e2}", string.Empty, key.PublicJwk).Status.ShouldBe(VerificationStatus.MalformedEnvelope);
    }

    [Fact]
    public void The_Detail_of_a_malformed_envelope_has_only_the_kind_and_the_path_and_never_a_value_of_the_envelope()
    {
        // Detail is meant for diagnostics and for RejectedSubmission, so it must be as clean as JcsException (see
        // JcsConformanceTests): an envelope carries personal data, and the TypeScript canonicalizer promises the same.
        using var key = new TestKey();
        var failures = new List<string>();

        foreach (var hostile in HostileEnvelope.All)
        {
            var result = EnvelopeSignatureVerifier.Verify(hostile.Json, "MAYCAQEC", key.PublicJwk);

            if (result.Status != VerificationStatus.MalformedEnvelope)
            {
                failures.Add($"{hostile.Name}: expected MalformedEnvelope but got {result.Status}");
                continue;
            }

            var expected = $"{hostile.Kind} at {hostile.Path}";
            if (!string.Equals(result.Detail, expected, StringComparison.Ordinal))
            {
                failures.Add($"{hostile.Name}: expected Detail '{expected}' but got '{result.Detail}'");
            }

            result.Jcs.ShouldBeNull(hostile.Name);
            result.EnvelopeSha256.ShouldBeNull(hostile.Name);
            foreach (var secret in hostile.Secrets)
            {
                if (result.Detail!.Contains(secret, StringComparison.Ordinal))
                {
                    failures.Add($"{hostile.Name}: Detail repeats a fragment of the envelope");
                }
            }
        }

        failures.ShouldBeEmpty(string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void The_Detail_of_a_malformed_public_key_does_not_repeat_the_text_of_the_key()
    {
        // The JWK is public, but its Detail travels in the same EnvelopeVerification: member names and parser messages stay out.
        var duplicate = TestKey.ParseDetached("{\"kty\":\"EC\",\"Juan Perez\":1,\"Juan Perez\":2}");

        var result = EnvelopeSignatureVerifier.Verify(Envelope, "MAYCAQEC", duplicate);

        result.Status.ShouldBe(VerificationStatus.MalformedKey);
        result.Detail.ShouldNotBeNull().ShouldContain("duplicate");
        result.Detail.ShouldNotContain("Juan", Case.Sensitive);
        EcP256PublicKey.TryParseJwk("{\"kty\":\"EC\",\"Pe\\u00f1a\":Zq", out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull().ShouldNotContain("Zq", Case.Sensitive);
        error.ShouldNotContain("Pe", Case.Sensitive);
    }

    [Fact]
    public void The_signature_is_over_the_canonical_bytes_so_signing_the_raw_text_does_not_verify()
    {
        // A client that signs its own serialization (not JCS) must fail: otherwise two clients could disagree on the hash.
        using var key = new TestKey();
        var rawSignature = Base64UrlStrict.Encode(key.SignDer(System.Text.Encoding.UTF8.GetBytes(Envelope)));

        EnvelopeSignatureVerifier.Verify(Envelope, rawSignature, key.PublicJwk).Status.ShouldBe(VerificationStatus.InvalidSignature);
    }

    [Fact]
    public void The_signature_covers_the_UTF8_bytes_of_the_literal_characters_not_their_escaped_form()
    {
        using var key = new TestKey();
        var jcs = RestrictedJcs.Canonicalize(Envelope);
        var escapedForm = System.Text.Json.JsonSerializer.Serialize(jcs); // default encoder escapes non-ASCII: a different byte string
        var wrongSignature = Base64UrlStrict.Encode(key.SignDer(System.Text.Encoding.UTF8.GetBytes(escapedForm)));

        jcs.ShouldContain("é");
        EnvelopeSignatureVerifier.Verify(Envelope, wrongSignature, key.PublicJwk).Status.ShouldBe(VerificationStatus.InvalidSignature);
    }

    private static JsonNode ReverseMembers(JsonNode node) =>
        node switch
        {
            JsonObject obj => new JsonObject(obj.Reverse().Select(p => new KeyValuePair<string, JsonNode?>(p.Key, p.Value is null ? null : ReverseMembers(p.Value)))),
            JsonArray array => new JsonArray(array.Select(item => item is null ? null : ReverseMembers(item)).ToArray()),
            _ => node.DeepClone(),
        };
}
