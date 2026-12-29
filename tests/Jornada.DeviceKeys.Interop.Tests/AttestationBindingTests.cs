using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Jornada.DeviceKeys.Interop.Tests.Vectors;
using Shouldly;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// Binding of the platform attestation to the signed envelope (07 section 4.3, SEC-015, ADR-021 section 4).
/// <para>
/// The envelope already carries <c>envelopeSha256</c>: the SHA-256 of the UTF-8 bytes of JCS(envelope), 32 bytes, 64 lowercase
/// hexadecimal characters. Both <c>clientDataHash</c> (App Attest, one assertion per punch) and <c>requestHash</c> (Play Integrity
/// standard request, one per punch) are derived from THAT SAME digest and written the same way: base64url without padding of
/// the 32 bytes, that is 43 ASCII characters (inside the 500-byte limit of <c>requestHash</c>). There is a single textual
/// encoding and hexadecimal is not used for it anywhere. The server rebuilds JCS(envelope), recomputes the digest, encodes it
/// and compares it with what the attestation verdict carries, so a verdict cannot be replayed for another envelope.
/// </para>
/// <para>
/// The initial App Attest attestation (<c>attestKey</c>) is bound to a server challenge, not to an envelope: it is outside this rule.
/// </para>
/// </summary>
[Trait("Block", "BLK-F0-002")]
public class AttestationBindingTests
{
    /// <summary>Largest <c>requestHash</c> Play Integrity accepts for a standard request, in bytes.</summary>
    private const int PlayIntegrityRequestHashLimit = 500;

    private const int DigestLength = 32;

    private const int EncodedLength = 43;

    /// <summary>One row per vector file, so a failure names the file.</summary>
    public static TheoryData<string> VectorFileNames() => GoldenVectorTests.VectorFileNames();

    [Theory]
    [MemberData(nameof(VectorFileNames))]
    public void Every_positive_vector_has_a_43_character_base64url_binding_that_decodes_to_its_jcsSha256(string fileName)
    {
        var file = VectorFile.Load(Path.Combine(VectorFile.Directory, fileName));
        var failures = new List<string>();

        foreach (var vector in file.Vectors)
        {
            // Recomputed here with the BCL: neither the hash in the file nor a project helper is trusted.
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(vector.Jcs));
            var binding = Base64Url.EncodeToString(digest);

            if (binding.Length != EncodedLength)
            {
                failures.Add($"{vector.Id}: the binding has {binding.Length} characters, expected {EncodedLength}");
            }

            if (!binding.All(static c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                failures.Add($"{vector.Id}: the binding is not plain base64url ('=', '+', '/' or a non-ASCII character found)");
            }

            if (Encoding.ASCII.GetByteCount(binding) > PlayIntegrityRequestHashLimit)
            {
                failures.Add($"{vector.Id}: the binding exceeds the {PlayIntegrityRequestHashLimit}-byte limit of requestHash");
            }

            if (!Base64UrlStrict.TryDecode(binding, out var decoded))
            {
                failures.Add($"{vector.Id}: the strict base64url decoder rejects the binding");
            }
            else if (decoded.Length != DigestLength
                     || !string.Equals(Convert.ToHexStringLower(decoded), vector.JcsSha256, StringComparison.Ordinal))
            {
                failures.Add($"{vector.Id}: the binding does not decode back to the 32 bytes of jcsSha256");
            }
        }

        failures.ShouldBeEmpty($"{fileName}: the attestation binding is not derived as ADR-021 section 4 says:{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [Fact]
    public void The_binding_of_different_envelopes_is_different_so_a_verdict_cannot_be_replayed_for_another_punch()
    {
        var file = VectorFile.Load(Path.Combine(VectorFile.Directory, "synthetic.json"));

        var bindings = file.Vectors.Select(vector => Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(vector.Jcs)))).ToList();

        bindings.Distinct(StringComparer.Ordinal).Count().ShouldBe(file.Vectors.Count);
    }

    [Fact]
    public void A_known_answer_independent_of_the_vectors_SHA256_of_abc_is_43_characters_of_base64url()
    {
        // SHA-256("abc") is the FIPS 180-2 example; the base64url text was produced with Python's base64.urlsafe_b64encode
        // (padding removed), a different implementation from the one under test.
        const string abcSha256Hex = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        const string abcBinding = "ungWv48Bz-pBQUDeXa4iI7ADYaOWF3qctBD_YfIAFa0";

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("abc"));

        Convert.ToHexStringLower(digest).ShouldBe(abcSha256Hex);
        Base64Url.EncodeToString(digest).ShouldBe(abcBinding);
        abcBinding.Length.ShouldBe(EncodedLength);
        Base64UrlStrict.TryDecode(abcBinding, out var decoded).ShouldBeTrue();
        Convert.ToHexStringLower(decoded!).ShouldBe(abcSha256Hex);
    }

    [Fact]
    public void A_known_answer_for_the_envelope_of_the_spec_chains_jcsSha256_to_its_binding()
    {
        // Same envelope as JcsConformanceTests (05 section 6.2): its JCS hash, and that hash in the single textual encoding.
        // The base64url literal was produced with Python from the hexadecimal digest.
        const string specJcsSha256 = "94631f0c16bb516fde19799dad6f54bfde63ffef28395c13641c23fe01f08866";
        const string specBinding = "lGMfDBa7UW_eGXmdrW9Uv95j_-8oOVwTZBwj_gHwiGY";

        Base64UrlStrict.TryDecode(specBinding, out var decoded).ShouldBeTrue();

        Convert.ToHexStringLower(decoded!).ShouldBe(specJcsSha256);
        Base64Url.EncodeToString(Convert.FromHexString(specJcsSha256)).ShouldBe(specBinding);
    }

    [Theory]
    [InlineData("ungWv48Bz-pBQUDeXa4iI7ADYaOWF3qctBD_YfIAFa0=")]
    [InlineData("ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0")]
    [InlineData("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")]
    public void The_strict_decoder_rejects_the_spellings_the_binding_must_not_use(string notTheBindingEncoding)
    {
        // Padding, the standard alphabet and hexadecimal are all different texts of the same digest: only one is the contract.
        // (The 64-character hexadecimal string is also valid base64url text, but it decodes to 48 bytes, never to the digest.)
        var accepted = Base64UrlStrict.TryDecode(notTheBindingEncoding, out var decoded);

        (accepted && decoded!.Length == DigestLength).ShouldBeFalse();
    }
}
