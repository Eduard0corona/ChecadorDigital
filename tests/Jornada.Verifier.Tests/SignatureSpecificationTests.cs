using System.Buffers.Text;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Shouldly;

namespace Jornada.Verifier.Tests;

/// <summary>
/// The edges of <c>jornada-signature/v1</c> that the vectors do not reach: the known answers of RFC 6979 that prove the test signer of the vectors, the
/// curve against the platform's, the flow of Key Vault (a digest signed elsewhere, then written and verified), the writers and what they refuse, and a
/// verification that never throws.
/// </summary>
public sealed class SignatureSpecificationTests
{
    private const string Kid1 = "export-signing-v1";
    private static readonly byte[] Manifest = Encoding.UTF8.GetBytes("""{"v":1}""");

    [Theory]
    [InlineData("sample", "A6E3C57DD01ABE90086538398355DD4C3B17AA873382B0F24D6129493D8AAD60", "EFD48B2AACB6A8FD1140DD9CD45E81D69D2C877B56AAF991C34D0EA84EAF3716", "F7CB1C942D657C41D436C7A1B6E29F65F3E900DBB9AFF4064DC4AB2F843ACDA8")]
    [InlineData("test", "D16B6AE827F17175E040871A1C7EC3500192C4C92677336EC2537ACAEE0008E0", "F1ABB023518351CD71D881567B1EA663ED3EFCF6C5132B354F28D3B0B7D38367", "019F4113742A2B14BD25926B49C649155F267E60D3814B4C0CC84250E46F0083")]
    public void The_test_signer_of_the_vectors_gives_the_known_answers_of_RFC_6979_A_2_5_for_P_256_and_SHA_256(string message, string k, string r, string s)
    {
        // RFC 6979 appendix A.2.5: the private key x and the public key U = xG of its examples. They are published test values, used only here.
        var x = DeterministicEcdsa.Unsigned(Convert.FromHexString("C9AFA9D845BA75166B5C215767B1D6934E50C3DB36E89B127B8A622B120F6721"));
        var ux = Convert.FromHexString("60FED4BA255A9D31C961EB74C6356D68C049B8923B61FA6CE669622E60F29FB6");
        var uy = Convert.FromHexString("7903FE1008B8BC99A41AE9E95628BC64F2F1B20C2D7E9F5177A3C294D4462299");
        var bytes = Encoding.ASCII.GetBytes(message);

        var (px, py) = DeterministicEcdsa.PublicKey(x);
        (Convert.ToHexString(px), Convert.ToHexString(py)).ShouldBe((Convert.ToHexString(ux), Convert.ToHexString(uy)));
        DeterministicEcdsa.Nonce(x, bytes).ShouldBe(DeterministicEcdsa.Unsigned(Convert.FromHexString(k)));
        var signature = DeterministicEcdsa.Sign(x, bytes);
        Convert.ToHexString(signature).ShouldBe(r + s);

        // The platform verifies it with U, and so does a key of the profile with those coordinates.
        using var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = ux, Y = uy } });
        key.VerifyData(bytes, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation).ShouldBeTrue();
        new JwkV1(Kid1, ux, uy).IsKey().ShouldBeTrue();
    }

    [Fact]
    public void The_curve_of_the_test_signer_is_the_P_256_of_the_platform()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var curve = key.ExportExplicitParameters(includePrivateParameters: false).Curve;

        DeterministicEcdsa.Unsigned(curve.Prime!).ShouldBe(DeterministicEcdsa.P);
        DeterministicEcdsa.Unsigned(curve.A!).ShouldBe(DeterministicEcdsa.A);
        DeterministicEcdsa.Unsigned(curve.B!).ShouldBe(DeterministicEcdsa.B);
        DeterministicEcdsa.Unsigned(curve.Order!).ShouldBe(DeterministicEcdsa.N);
        (DeterministicEcdsa.Unsigned(curve.G.X!), DeterministicEcdsa.Unsigned(curve.G.Y!)).ShouldBe(DeterministicEcdsa.G);
    }

    [Fact]
    public void The_header_is_the_canonical_form_of_alg_and_kid_and_the_signing_input_is_the_one_of_RFC_7515()
    {
        Encoding.UTF8.GetString(ManifestSignatureV1.ProtectedHeader(Kid1)).ShouldBe("""{"alg":"ES256","kid":"export-signing-v1"}""");
        var input = Encoding.ASCII.GetString(ManifestSignatureV1.SigningInput(Kid1, Manifest));
        input.ShouldBe("eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0.eyJ2IjoxfQ");
        ManifestSignatureV1.SigningDigest(Kid1, Manifest).ShouldBe(SHA256.HashData(Encoding.ASCII.GetBytes(input)));
        Encoding.ASCII.GetString(ManifestSignatureV1.SigningInput(Kid1, [])).ShouldBe("eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0.");
        ManifestSignatureV1.Specification.ShouldBe("jornada-signature/v1");
    }

    [Fact]
    public void A_digest_signed_elsewhere_as_Key_Vault_does_is_written_and_verified_with_the_published_key_in_both_forms_of_s()
    {
        // Key Vault signs the SHA-256 of the signing input and gives r || s (ES256); a platform key that signs the hash stands for it here.
        for (var version = 1; version <= 16; version++)
        {
            var kid = ManifestSignatureV1.KidOf(version);
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var q = key.ExportParameters(includePrivateParameters: false).Q;
            var jwks = JwksV1.Parse(JwksV1.Create([new JwkV1(kid, q.X!, q.Y!)]).Canonicalize());
            var signature = key.SignHash(ManifestSignatureV1.SigningDigest(kid, Manifest), DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

            var jws = new ManifestSignatureV1(kid, signature).Canonicalize();

            ManifestSignatureV1.Verify(jws, Manifest, jwks).ShouldBe(new SignatureVerification(null, kid));
            var s = DeterministicEcdsa.Unsigned(signature.AsSpan(32));
            byte[] other = [.. signature.AsSpan(0, 32), .. DeterministicEcdsa.Bytes(DeterministicEcdsa.N - s)];
            ManifestSignatureV1.Verify(new ManifestSignatureV1(kid, other).Canonicalize(), Manifest, jwks).IsValid.ShouldBeTrue();
            byte[] spaced = [.. Manifest, (byte)' '];
            ManifestSignatureV1.Verify(jws, spaced, jwks).Break.ShouldBe(SignatureBreak.BadSignature);
        }
    }

    [Fact]
    public void The_file_is_the_ascii_of_the_compact_serialization_with_the_payload_detached_and_its_reader_gives_it_back()
    {
        var (x, y) = DeterministicEcdsa.PublicKey(7);
        var signature = DeterministicEcdsa.Sign(7, ManifestSignatureV1.SigningInput(Kid1, Manifest));
        var jws = new ManifestSignatureV1(Kid1, signature).Canonicalize();

        Encoding.ASCII.GetString(jws).ShouldBe("eyJhbGciOiJFUzI1NiIsImtpZCI6ImV4cG9ydC1zaWduaW5nLXYxIn0.." + Base64Url.EncodeToString(signature));
        jws.ShouldNotContain((byte)'\n');
        var read = ManifestSignatureV1.Parse(jws);
        read.Kid.ShouldBe(Kid1);
        read.Signature.ToArray().ShouldBe(signature);
        ManifestSignatureV1.Verify(read, Manifest, JwksV1.Create([new JwkV1(Kid1, x, y)])).ShouldBe(new SignatureVerification(null, Kid1));
    }

    [Fact]
    public void The_kid_is_export_signing_v_and_a_version_of_one_to_nine_digits_without_leading_zeros()
    {
        ManifestSignatureV1.KidOf(1).ShouldBe(Kid1);
        ManifestSignatureV1.KidOf(ManifestSignatureV1.MaxKeyVersion).ShouldBe("export-signing-v999999999");
        Should.Throw<ArgumentOutOfRangeException>(() => ManifestSignatureV1.KidOf(0));
        Should.Throw<ArgumentOutOfRangeException>(() => ManifestSignatureV1.KidOf(ManifestSignatureV1.MaxKeyVersion + 1));
        foreach (var kid in new[] { "export-signing-v1", "export-signing-v10", "export-signing-v999999999" })
        {
            ManifestSignatureV1.IsKid(kid).ShouldBeTrue(kid);
        }

        foreach (var kid in new[] { null, "", "export-signing-v0", "export-signing-v01", "export-signing-v1000000000", "export-signing-v", "Export-signing-v1", "export-signing-v1\n", "export-signing-v١", "export-signing-v1 " })
        {
            ManifestSignatureV1.IsKid(kid).ShouldBeFalse(kid);
        }
    }

    [Fact]
    public void The_writer_of_the_signature_refuses_a_kid_out_of_its_form_and_a_signature_that_is_not_64_bytes_with_r_and_s_in_range()
    {
        var good = DeterministicEcdsa.Sign(7, ManifestSignatureV1.SigningInput(Kid1, Manifest));
        var n = DeterministicEcdsa.Bytes(DeterministicEcdsa.N);
        Should.Throw<ArgumentException>(() => ManifestSignatureV1.ProtectedHeader("export-signing-v0")).ParamName.ShouldBe("kid");
        Should.Throw<ArgumentException>(() => ManifestSignatureV1.SigningInput("kid", Manifest)).ParamName.ShouldBe("kid");
        Should.Throw<ArgumentException>(() => new ManifestSignatureV1("export-signing-v01", good).Canonicalize()).ParamName.ShouldBe("Kid");
        foreach (var signature in new byte[][] { [], good[..63], [.. good, 0], [.. new byte[32], .. good[32..]], [.. good[..32], .. new byte[32]], [.. n, .. good[32..]], [.. good[..32], .. n] })
        {
            Should.Throw<ArgumentException>(() => new ManifestSignatureV1(Kid1, signature).Canonicalize()).ParamName.ShouldBe("Signature");
            ManifestSignatureV1.Verify(new ManifestSignatureV1(Kid1, signature), Manifest, JwksV1.Create([])).ShouldBe(new SignatureVerification(SignatureBreak.MalformedSignature, Kid1));
        }

        ManifestSignatureV1.Verify(new ManifestSignatureV1("signing-v1", good), Manifest, JwksV1.Create([])).ShouldBe(new SignatureVerification(SignatureBreak.UnsupportedHeader, null));
        ManifestSignatureV1.Verify(new ManifestSignatureV1(null!, good), Manifest, JwksV1.Create([])).ShouldBe(new SignatureVerification(SignatureBreak.UnsupportedHeader, null));
        Should.Throw<ArgumentNullException>(() => ManifestSignatureV1.Verify(new ManifestSignatureV1(Kid1, good).Canonicalize(), Manifest, null!));
    }

    [Fact]
    public void The_writer_of_the_key_set_sorts_its_keys_by_kid_and_writes_exactly_the_seven_members_of_each_one()
    {
        var (x1, y1) = DeterministicEcdsa.PublicKey(11);
        var (x2, y2) = DeterministicEcdsa.PublicKey(12);
        var (x10, y10) = DeterministicEcdsa.PublicKey(13);
        var jwks = JwksV1.Create([new JwkV1("export-signing-v2", x2, y2), new JwkV1("export-signing-v10", x10, y10), new JwkV1(Kid1, x1, y1)]);

        jwks.Kids.ShouldBe(["export-signing-v1", "export-signing-v10", "export-signing-v2"]);
        Encoding.UTF8.GetString(jwks.Canonicalize()).ShouldStartWith(
            """{"keys":[{"alg":"ES256","crv":"P-256","kid":"export-signing-v1","kty":"EC","use":"sig","x":""" + "\"" + Base64Url.EncodeToString(x1)
            + "\",\"y\":\"" + Base64Url.EncodeToString(y1) + "\"},{\"alg\":\"ES256\"");
        JwksV1.Parse(jwks.Canonicalize()).Canonicalize().ShouldBe(jwks.Canonicalize());
        jwks.Find("export-signing-v10")!.X.ToArray().ShouldBe(x10);
        jwks.Find("export-signing-v3").ShouldBeNull();
        Encoding.UTF8.GetString(JwksV1.Create([]).Canonicalize()).ShouldBe("""{"keys":[]}""");
    }

    [Fact]
    public void The_writer_of_the_key_set_refuses_a_key_out_of_the_profile_and_a_kid_twice()
    {
        var (x, y) = DeterministicEcdsa.PublicKey(11);
        byte[] offCurve = [.. y[..31], (byte)(y[31] ^ 1)];
        foreach (var key in new[]
        {
            new JwkV1("export-signing-v0", x, y),
            new JwkV1("other", x, y),
            new JwkV1(Kid1, x.AsMemory(1), y),
            new JwkV1(Kid1, (byte[])[0, .. x], y),
            new JwkV1(Kid1, x, offCurve),
            new JwkV1(Kid1, DeterministicEcdsa.Bytes(DeterministicEcdsa.P), y),
            new JwkV1(Kid1, new byte[32], new byte[32]),
        })
        {
            key.IsKey().ShouldBeFalse();
            Should.Throw<ArgumentException>(() => JwksV1.Create([key])).ParamName.ShouldBe("keys");
        }

        Should.Throw<ArgumentException>(() => JwksV1.Create([new JwkV1(Kid1, x, y), new JwkV1(Kid1, x, y)])).ParamName.ShouldBe("keys");
        Should.Throw<ArgumentNullException>(() => JwksV1.Create([null!]));
    }

    [Fact]
    public void A_listed_entry_that_is_not_a_key_is_found_by_no_kid_and_a_signature_that_names_it_is_a_malformed_key()
    {
        var (x, y) = DeterministicEcdsa.PublicKey(7);
        var text = Encoding.UTF8.GetString(JwksV1.Create([new JwkV1(Kid1, x, y)]).Canonicalize()).Replace("\"use\":\"sig\"", "\"use\":\"enc\"", StringComparison.Ordinal);
        var jwks = JwksV1.Parse(Encoding.UTF8.GetBytes(text));
        jwks.Kids.ShouldBe([Kid1]);
        jwks.Keys.ShouldBeEmpty();
        jwks.Find(Kid1).ShouldBeNull();

        var jws = new ManifestSignatureV1(Kid1, DeterministicEcdsa.Sign(7, ManifestSignatureV1.SigningInput(Kid1, Manifest))).Canonicalize();
        ManifestSignatureV1.Verify(jws, Manifest, jwks).ShouldBe(new SignatureVerification(SignatureBreak.MalformedKey, Kid1));
        Encoding.UTF8.GetString(jwks.Canonicalize()).ShouldBe("""{"keys":[]}""");
    }

    [Fact]
    public void A_verification_and_a_reading_never_throw_whatever_the_bytes_and_a_changed_byte_never_verifies()
    {
        var (x, y) = DeterministicEcdsa.PublicKey(7);
        var jwksBytes = JwksV1.Create([new JwkV1(Kid1, x, y)]).Canonicalize();
        var jwks = JwksV1.Parse(jwksBytes);
        var jws = new ManifestSignatureV1(Kid1, DeterministicEcdsa.Sign(7, ManifestSignatureV1.SigningInput(Kid1, Manifest))).Canonicalize();
        ManifestSignatureV1.Verify(jws, Manifest, jwks).IsValid.ShouldBeTrue();

        // Each byte of the file and of the manifest, changed in each of its bits.
        for (var index = 0; index < jws.Length; index++)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                var changed = jws.ToArray();
                changed[index] ^= (byte)(1 << bit);
                ManifestSignatureV1.Verify(changed, Manifest, jwks).IsValid.ShouldBeFalse($"byte {index}, bit {bit}");
            }
        }

        for (var index = 0; index < Manifest.Length; index++)
        {
            var changed = Manifest.ToArray();
            changed[index] ^= 1;
            ManifestSignatureV1.Verify(jws, changed, jwks).Break.ShouldBe(SignatureBreak.BadSignature);
        }

        // Every prefix of both files, and bytes at random: a verdict, never an exception.
        for (var length = 0; length < jws.Length; length++)
        {
            ManifestSignatureV1.Verify(jws.AsMemory(0, length), Manifest, jwks).IsValid.ShouldBeFalse();
        }

        for (var length = 0; length < jwksBytes.Length; length++)
        {
            Should.NotThrow(() => JwksV1.Read(jwksBytes.AsMemory(0, length)));
        }

        var random = new Random(30_2);
        for (var round = 0; round < 500; round++)
        {
            var bytes = new byte[random.Next(0, 200)];
            random.NextBytes(bytes);
            ManifestSignatureV1.Verify(bytes, Manifest, jwks).IsValid.ShouldBeFalse();
            JwksV1.Read(bytes).IsValid.ShouldBeFalse();
        }
    }

    [Fact]
    public void The_test_keys_of_the_vectors_are_scalars_in_range_derived_from_their_labels()
    {
        foreach (var label in new[] { "jornada-test-export-signing-v1", "jornada-test-export-signing-v2", "jornada-test-export-signing-v3", "jornada-test-attacker" })
        {
            var key = DeterministicEcdsa.PrivateKey(label);
            key.ShouldBeInRange(BigInteger.One, DeterministicEcdsa.N - 1);
            var (x, y) = DeterministicEcdsa.PublicKey(key);
            new JwkV1(Kid1, x, y).IsKey().ShouldBeTrue(label);
        }

        // The files hold no private scalar of them.
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "vectors", "signature-v1")))
        {
            var text = File.ReadAllText(file);
            foreach (var label in new[] { "jornada-test-export-signing-v1", "jornada-test-export-signing-v2", "jornada-test-export-signing-v3", "jornada-test-attacker" })
            {
                var scalar = DeterministicEcdsa.Bytes(DeterministicEcdsa.PrivateKey(label));
                text.ShouldNotContain(Base64Url.EncodeToString(scalar), Case.Sensitive, customMessage: Path.GetFileName(file));
                text.ShouldNotContain(Convert.ToHexStringLower(scalar), Case.Insensitive, customMessage: Path.GetFileName(file));
            }
        }
    }
}
