using System.Numerics;
using System.Text;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Jornada.DeviceKeys.Interop.Tests.Vectors;
using Shouldly;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>
/// ES256 verification and the strict signature format of 07 section 4.3: ECDSA P-256 + SHA-256 over the message bytes,
/// signature in DER (X9.62 / RFC 3279) encoded as base64url WITHOUT padding. P1363 was not adopted.
/// </summary>
[Trait("Block", "BLK-F0-002")]
public class Es256VerifierTests
{
    private static readonly byte[] Message = Encoding.UTF8.GetBytes("{\"deviceSeq\":311,\"type\":\"ClockIn\",\"v\":1}");

    // ---- Format confirmation: DER, the format Android Keystore and CryptoKit produce natively --------------------------

    [Fact]
    public void A_DER_signature_in_unpadded_base64url_verifies()
    {
        using var key = new TestKey();
        var signature = Base64UrlStrict.Encode(key.SignDer(Message));

        var result = Es256Verifier.Verify(key.PublicJwk, Message, signature);

        result.Status.ShouldBe(VerificationStatus.Valid, result.Detail);
        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void The_BCL_verifies_the_same_bytes_natively_with_Rfc3279DerSequence()
    {
        // Evidence for ADR-021: .NET needs no conversion step for a DER signature (no P1363 shim in the server).
        using var key = new TestKey();
        var der = key.SignDer(Message);
        using var verifier = key.PublicKey.CreateEcdsa();

        verifier.VerifyData(Message, der, System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.DSASignatureFormat.Rfc3279DerSequence).ShouldBeTrue();
        der[0].ShouldBe((byte)0x30, "a DER signature always starts with SEQUENCE");
    }

    [Fact]
    public void DER_signatures_of_every_legitimate_length_verify()
    {
        // A strict parser must not reject genuine signatures: DER length varies with the sign bytes of r and s.
        using var key = new TestKey();
        var lengths = new HashSet<int>();

        for (var i = 0; i < 600; i++)
        {
            var der = key.SignDer(Message);
            lengths.Add(der.Length);
            Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der)).Status
                .ShouldBe(VerificationStatus.Valid, $"signature #{i} of {der.Length} bytes");
        }

        lengths.ShouldBeSubsetOf(Enumerable.Range(8, 65), "every DER length for P-256 is between 8 and 72 bytes");
        // 2-byte header + 2 INTEGER headers + 32 or 33 bytes per scalar (the 33rd is the 0x00 sign byte): 70, 71 or 72.
        lengths.ShouldContain(70);
        lengths.ShouldContain(71);
        lengths.ShouldContain(72);
    }

    [Fact]
    public void A_signature_whose_r_or_s_has_a_leading_zero_byte_encodes_that_scalar_in_31_bytes_and_still_verifies()
    {
        // The minimal DER form drops a leading 0x00 of the scalar itself (about 1 signature in 128): the strict parser must
        // accept it, exactly as it rejects a redundant 0x00 that is NOT needed as a sign byte.
        using var key = new TestKey();
        var der = key.SignDerUntil(Message, candidate =>
        {
            var (r, s) = SignatureForge.Split(candidate);
            return SignatureForge.IntegerContent(r).Length < 32 || SignatureForge.IntegerContent(s).Length < 32;
        });

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der)).Status.ShouldBe(VerificationStatus.Valid);
    }

    // ---- Tampering ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Changing_one_byte_of_the_message_makes_the_signature_invalid()
    {
        using var key = new TestKey();
        var signature = Base64UrlStrict.Encode(key.SignDer(Message));
        var tampered = (byte[])Message.Clone();
        tampered[10] ^= 0x01;

        Es256Verifier.Verify(key.PublicJwk, tampered, signature).Status.ShouldBe(VerificationStatus.InvalidSignature);
    }

    [Fact]
    public void A_signature_from_another_key_is_invalid_not_malformed()
    {
        using var signer = new TestKey();
        using var other = new TestKey();
        var signature = Base64UrlStrict.Encode(signer.SignDer(Message));

        Es256Verifier.Verify(other.PublicJwk, Message, signature).Status.ShouldBe(VerificationStatus.InvalidSignature);
    }

    [Fact]
    public void Flipping_any_single_bit_of_a_valid_signature_never_yields_Valid()
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);
        var accepted = new List<string>();

        for (var index = 0; index < der.Length; index++)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                var mutated = (byte[])der.Clone();
                mutated[index] ^= (byte)(1 << bit);
                if (Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(mutated)).IsValid)
                {
                    accepted.Add($"byte {index}, bit {bit}");
                }
            }
        }

        accepted.ShouldBeEmpty("no signature with an altered bit may verify");
    }

    [Fact]
    public void Every_truncation_of_a_valid_signature_is_malformed()
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);

        for (var length = 0; length < der.Length; length++)
        {
            Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der.AsSpan(0, length))).Status
                .ShouldBe(VerificationStatus.MalformedSignature, $"recortada a {length} bytes");
        }
    }

    // ---- Signature format: what the contract forbids -----------------------------------------------------------------

    [Fact]
    public void A_64_byte_P1363_signature_is_rejected_even_though_it_is_a_genuine_signature_of_the_message()
    {
        using var key = new TestKey();
        var p1363 = SignP1363StartingWith(key, first => first != 0x30);

        p1363.Length.ShouldBe(64);
        var result = Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(p1363));

        result.Status.ShouldBe(VerificationStatus.MalformedSignature, result.Detail);
        result.Detail.ShouldNotBeNull().ShouldContain("P1363");
    }

    // Una firma P1363 cuyo primer byte (el de r) es 0x30 parece el inicio de una SEQUENCE DER. El verificador debe rechazarla
    // igual (por la longitud de la SEQUENCE), aunque el mensaje ya no mencione P1363. La prueba anterior dependía del azar:
    // con una clave aleatoria, 1 de cada 256 firmas empieza con 0x30.
    [Fact]
    public void A_64_byte_P1363_signature_whose_first_byte_looks_like_a_DER_sequence_is_still_rejected()
    {
        using var key = new TestKey();
        var p1363 = SignP1363StartingWith(key, first => first == 0x30);

        p1363.Length.ShouldBe(64);
        p1363[0].ShouldBe((byte)0x30);
        var result = Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(p1363));

        result.Status.ShouldBe(VerificationStatus.MalformedSignature, result.Detail);
    }

    private static byte[] SignP1363StartingWith(TestKey key, Func<byte, bool> firstByte)
    {
        // ECDSA usa un nonce aleatorio: firmar de nuevo da otra firma válida; en promedio bastan ~2 intentos (o ~256 para 0x30).
        for (var attempt = 0; attempt < 20_000; attempt++)
        {
            var signature = key.SignP1363(Message);
            if (firstByte(signature[0]))
            {
                return signature;
            }
        }

        throw new InvalidOperationException("No se obtuvo una firma con el primer byte pedido en 20,000 intentos.");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public void Bytes_after_the_DER_sequence_are_rejected(int extraBytes)
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);
        var withTrailing = SignatureForge.AppendTrailing(der, new byte[extraBytes]);

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(withTrailing)).Status
            .ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void Two_signatures_concatenated_are_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode([.. der, .. der])).Status
            .ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void A_BER_long_form_sequence_length_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(SignatureForge.WithBerLongFormLength(der))).Status
            .ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void A_BER_indefinite_length_sequence_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);
        byte[] indefinite = [0x30, 0x80, .. der.AsSpan(2).ToArray(), 0x00, 0x00];

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(indefinite)).Status
            .ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void A_non_minimal_INTEGER_with_a_redundant_leading_zero_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDerUntil(Message, candidate => SignatureForge.Split(candidate).R.ToByteArray(isUnsigned: true, isBigEndian: true)[0] < 0x80);

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der)).Status.ShouldBe(VerificationStatus.Valid, "control");
        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(SignatureForge.WithNonMinimalR(der))).Status
            .ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void A_negative_INTEGER_missing_its_sign_byte_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDerUntil(Message, candidate => SignatureForge.Split(candidate).R.ToByteArray(isUnsigned: true, isBigEndian: true)[0] >= 0x80);
        var (r, s) = SignatureForge.Split(der);
        var withoutSignByte = SignatureForge.RawSequence(
            SignatureForge.RawInteger(r.ToByteArray(isUnsigned: true, isBigEndian: true)),
            SignatureForge.RawInteger(SignatureForge.IntegerContent(s)));

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(withoutSignByte)).Status
            .ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void An_empty_INTEGER_is_rejected()
    {
        using var key = new TestKey();
        var (_, s) = SignatureForge.Split(key.SignDer(Message));
        var emptyR = SignatureForge.RawSequence(SignatureForge.RawInteger(), SignatureForge.RawInteger(SignatureForge.IntegerContent(s)));

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(emptyR)).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void An_INTEGER_longer_than_a_P256_scalar_is_rejected()
    {
        using var key = new TestKey();
        var (r, s) = SignatureForge.Split(key.SignDer(Message));
        byte[] tooLong = [0x00, .. SignatureForge.IntegerContent(r)];
        var signature = SignatureForge.RawSequence(SignatureForge.RawInteger(tooLong), SignatureForge.RawInteger(SignatureForge.IntegerContent(s)));

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(signature)).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void A_SET_tag_instead_of_SEQUENCE_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);
        der[0] = 0x31;

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der)).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void A_wrong_tag_for_r_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDer(Message);
        der[2] = 0x03;

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der)).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void Data_inside_the_sequence_after_s_is_rejected()
    {
        using var key = new TestKey();
        var (r, s) = SignatureForge.Split(key.SignDer(Message));
        var withExtra = SignatureForge.RawSequence(
            SignatureForge.RawInteger(SignatureForge.IntegerContent(r)),
            SignatureForge.RawInteger(SignatureForge.IntegerContent(s)),
            SignatureForge.RawInteger(0x01));

        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(withExtra)).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    // ---- Scalar range: 1 <= r, s <= n-1 ------------------------------------------------------------------------------

    [Fact]
    public void Zero_scalars_and_scalars_at_or_above_the_group_order_are_malformed()
    {
        using var key = new TestKey();
        var (r, s) = SignatureForge.Split(key.SignDer(Message));
        var n = P256Curve.Order;
        var cases = new Dictionary<string, byte[]>
        {
            ["r = 0"] = SignatureForge.ToDer(BigInteger.Zero, s),
            ["s = 0"] = SignatureForge.ToDer(r, BigInteger.Zero),
            ["r = n"] = SignatureForge.ToDer(n, s),
            ["s = n"] = SignatureForge.ToDer(r, n),
            ["r = n + 1"] = SignatureForge.ToDer(n + 1, s),
            ["s = 2^256 - 1"] = SignatureForge.ToDer(r, (BigInteger.One << 256) - 1),
        };

        foreach (var (name, der) in cases)
        {
            Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der)).Status
                .ShouldBe(VerificationStatus.MalformedSignature, name);
        }
    }

    [Fact]
    public void The_range_boundaries_are_inclusive_of_1_and_n_minus_1_and_those_values_are_merely_invalid()
    {
        using var key = new TestKey();
        var n = P256Curve.Order;

        foreach (var (r, s) in new[] { (BigInteger.One, BigInteger.One), (n - 1, n - 1), (BigInteger.One, n - 1) })
        {
            Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(SignatureForge.ToDer(r, s))).Status
                .ShouldBe(VerificationStatus.InvalidSignature, $"r={r}, s={s}");
        }
    }

    // ---- Text encoding: base64url WITHOUT padding --------------------------------------------------------------------

    [Fact]
    public void Base64_padding_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDerUntil(Message, candidate => candidate.Length % 3 != 0);
        var padded = Convert.ToBase64String(der).Replace('+', '-').Replace('/', '_');

        padded.ShouldEndWith("=");
        Es256Verifier.Verify(key.PublicJwk, Message, padded).Status.ShouldBe(VerificationStatus.MalformedSignature);
        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(der)).Status.ShouldBe(VerificationStatus.Valid, "control without padding");
    }

    [Fact]
    public void The_standard_base64_alphabet_is_rejected()
    {
        using var key = new TestKey();
        var der = key.SignDerUntil(Message, candidate => Base64UrlStrict.Encode(candidate).AsSpan().IndexOfAny('-', '_') >= 0);
        var standard = Base64UrlStrict.Encode(der).Replace('-', '+').Replace('_', '/');

        Es256Verifier.Verify(key.PublicJwk, Message, standard).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\t")]
    public void Whitespace_around_the_signature_is_rejected(string whitespace)
    {
        using var key = new TestKey();
        var signature = Base64UrlStrict.Encode(key.SignDer(Message));

        Es256Verifier.Verify(key.PublicJwk, Message, whitespace + signature).Status.ShouldBe(VerificationStatus.MalformedSignature);
        Es256Verifier.Verify(key.PublicJwk, Message, signature + whitespace).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void Whitespace_inside_the_signature_is_rejected()
    {
        using var key = new TestKey();
        var signature = Base64UrlStrict.Encode(key.SignDer(Message));

        Es256Verifier.Verify(key.PublicJwk, Message, signature.Insert(20, " ")).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void A_non_canonical_encoding_with_stray_trailing_bits_is_rejected()
    {
        // Same decoded bytes, different text: accepting it would give one signature several spellings (malleability).
        using var key = new TestKey();
        var signature = Base64UrlStrict.Encode(key.SignDerUntil(Message, candidate => Base64UrlStrict.Encode(candidate).Length % 4 != 0));
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        var last = alphabet.IndexOf(signature[^1], StringComparison.Ordinal);
        var stray = signature[..^1] + alphabet[last ^ 1];

        stray.ShouldNotBe(signature);
        Es256Verifier.Verify(key.PublicJwk, Message, stray).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("AAAAA")]
    [InlineData("MEUCIQ!")]
    [InlineData("MEUC IQ")]
    [InlineData("====")]
    [InlineData("éééé")]
    public void Text_that_is_not_base64url_is_rejected(string text)
    {
        using var key = new TestKey();

        Es256Verifier.Verify(key.PublicJwk, Message, text).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    [Fact]
    public void An_empty_or_missing_signature_is_malformed_and_never_throws()
    {
        using var key = new TestKey();

        Es256Verifier.Verify(key.PublicJwk, Message, string.Empty).Status.ShouldBe(VerificationStatus.MalformedSignature);
        Es256Verifier.Verify(key.PublicJwk, Message, null).Status.ShouldBe(VerificationStatus.MalformedSignature);
    }

    // ---- Evaluation order --------------------------------------------------------------------------------------------

    [Fact]
    public void A_malformed_key_wins_over_a_malformed_signature_so_the_result_is_deterministic()
    {
        var badKey = TestKey.ParseDetached("{\"kty\":\"RSA\"}");

        Es256Verifier.Verify(badKey, Message, string.Empty).Status.ShouldBe(VerificationStatus.MalformedKey);
    }

    // ---- High-s policy (SUPUESTO for ADR-021) ------------------------------------------------------------------------

    [Fact]
    public void The_high_s_twin_of_a_valid_signature_also_verifies_and_the_server_accepts_it()
    {
        // SUPUESTO (ADR-021): "high-s" signatures are ACCEPTED. For any valid (r, s), (r, n - s) is also valid in ECDSA.
        // Android Keystore and Secure Enclave do not normalize s, so rejecting high-s would reject about half of the
        // genuine signatures. It is harmless: the ledger hashes the envelope (envelopeSha256), not the signature, and
        // idempotence is decided by (TenantId, ClientPunchId) plus the envelope hash, so a flipped s changes no chained
        // value and opens no replay.
        using var key = new TestKey();
        var original = key.SignDer(Message);
        var twin = SignatureForge.NegateS(original);
        var halfOrder = P256Curve.Order >> 1;

        twin.ShouldNotBe(original, "the twin has different bytes");
        SignatureForge.Split(original).S.ShouldNotBe(SignatureForge.Split(twin).S);
        (SignatureForge.Split(original).S > halfOrder).ShouldNotBe(SignatureForge.Split(twin).S > halfOrder, "one has a high s and the other a low s");
        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(original)).Status.ShouldBe(VerificationStatus.Valid);
        Es256Verifier.Verify(key.PublicJwk, Message, Base64UrlStrict.Encode(twin)).Status.ShouldBe(VerificationStatus.Valid);
    }

    [Fact]
    public void The_envelope_hash_does_not_depend_on_the_signature_so_a_high_s_twin_changes_no_chained_value()
    {
        using var key = new TestKey();
        const string envelope = "{\"deviceSeq\":311,\"type\":\"ClockIn\",\"v\":1}";
        var message = RestrictedJcs.ToUtf8(RestrictedJcs.Canonicalize(envelope));
        var original = key.SignDer(message);
        var twin = SignatureForge.NegateS(original);

        var first = EnvelopeSignatureVerifier.Verify(envelope, Base64UrlStrict.Encode(original), key.PublicJwk);
        var second = EnvelopeSignatureVerifier.Verify(envelope, Base64UrlStrict.Encode(twin), key.PublicJwk);

        first.Status.ShouldBe(VerificationStatus.Valid);
        second.Status.ShouldBe(VerificationStatus.Valid);
        second.EnvelopeSha256.ShouldBe(first.EnvelopeSha256);
    }

    // ---- Independent known answer: RFC 6979 appendix A.2.5 (P-256, SHA-256) ------------------------------------------

    [Theory]
    [InlineData("sample", "EFD48B2AACB6A8FD1140DD9CD45E81D69D2C877B56AAF991C34D0EA84EAF3716", "F7CB1C942D657C41D436C7A1B6E29F65F3E900DBB9AFF4064DC4AB2F843ACDA8")]
    [InlineData("test", "F1ABB023518351CD71D881567B1EA663ED3EFCF6C5132B354F28D3B0B7D38367", "019F4113742A2B14BD25926B49C649155F267E60D3814B4C0CC84250E46F0083")]
    public void RFC_6979_known_answer_signatures_verify_when_encoded_as_DER(string message, string rHex, string sHex)
    {
        // Provenance: RFC 6979 A.2.5, key x = C9AFA9D845BA75166B5C215767B1D6934E50C3DB36E89B127B8A622B120F6721.
        // Only the public point is used here; no private key exists in this repository.
        var jwk = TestKey.JwkOf(
            Convert.FromHexString("60FED4BA255A9D31C961EB74C6356D68C049B8923B61FA6CE669622E60F29FB6"),
            Convert.FromHexString("7903FE1008B8BC99A41AE9E95628BC64F2F1B20C2D7E9F5177A3C294D4462299"));
        var r = P256Curve.ToInteger(Convert.FromHexString(rHex));
        var s = P256Curve.ToInteger(Convert.FromHexString(sHex));
        var signature = Base64UrlStrict.Encode(SignatureForge.ToDer(r, s));

        var result = Es256Verifier.Verify(jwk, Encoding.ASCII.GetBytes(message), signature);

        result.Status.ShouldBe(VerificationStatus.Valid, result.Detail);
    }

    [Fact]
    public void The_RFC_6979_sample_signature_is_naturally_high_s_which_is_why_high_s_must_be_accepted()
    {
        var s = P256Curve.ToInteger(Convert.FromHexString("F7CB1C942D657C41D436C7A1B6E29F65F3E900DBB9AFF4064DC4AB2F843ACDA8"));

        (s > (P256Curve.Order >> 1)).ShouldBeTrue("a legitimate signature from a standard signer has s > n/2");
    }

    [Fact]
    public void RFC_6979_signature_does_not_verify_for_a_different_message()
    {
        var jwk = TestKey.JwkOf(
            Convert.FromHexString("60FED4BA255A9D31C961EB74C6356D68C049B8923B61FA6CE669622E60F29FB6"),
            Convert.FromHexString("7903FE1008B8BC99A41AE9E95628BC64F2F1B20C2D7E9F5177A3C294D4462299"));
        var der = SignatureForge.ToDer(
            P256Curve.ToInteger(Convert.FromHexString("EFD48B2AACB6A8FD1140DD9CD45E81D69D2C877B56AAF991C34D0EA84EAF3716")),
            P256Curve.ToInteger(Convert.FromHexString("F7CB1C942D657C41D436C7A1B6E29F65F3E900DBB9AFF4064DC4AB2F843ACDA8")));

        Es256Verifier.Verify(jwk, Encoding.ASCII.GetBytes("Sample"), Base64UrlStrict.Encode(der)).Status
            .ShouldBe(VerificationStatus.InvalidSignature);
    }
}
