using System.Numerics;
using System.Text;
using Jornada.DeviceKeys.Interop.Tests.Reference;
using Shouldly;

namespace Jornada.DeviceKeys.Interop.Tests;

/// <summary>JWK validation of the device public key (registered by POST /devices, 07 section 4.3): P-256, on the curve, no private part.</summary>
[Trait("Block", "BLK-F0-002")]
public class EcP256PublicKeyTests
{
    private const string GeneratorX = "6B17D1F2E12C4247F8BCE6E563A440F277037D812DEB33A0F4A13945D898C296";
    private const string GeneratorY = "4FE342E2FE1A7F9B8EE7EB4A7C0F9E162BCE33576B315ECECBB6406837BF51F5";

    private static readonly byte[] Message = Encoding.UTF8.GetBytes("message");

    [Fact]
    public void A_freshly_generated_P256_public_key_is_accepted()
    {
        using var key = new TestKey();

        EcP256PublicKey.TryParseJwk(key.PublicJwk, out var parsed, out var error).ShouldBeTrue(error);

        parsed.ShouldNotBeNull();
        parsed.X.ToArray().ShouldBe(key.X);
        parsed.Y.ToArray().ShouldBe(key.Y);
    }

    [Fact]
    public void The_P256_base_point_is_on_the_curve_which_pins_the_curve_constants()
    {
        P256Curve.IsOnCurve(P256Curve.ToInteger(Convert.FromHexString(GeneratorX)), P256Curve.ToInteger(Convert.FromHexString(GeneratorY)))
            .ShouldBeTrue();
    }

    [Fact]
    public void Generated_points_are_on_the_curve_for_many_keys()
    {
        for (var i = 0; i < 50; i++)
        {
            using var key = new TestKey();
            P256Curve.IsOnCurve(P256Curve.ToInteger(key.X), P256Curve.ToInteger(key.Y)).ShouldBeTrue($"key #{i}");
        }
    }

    [Fact]
    public void A_point_with_a_changed_y_is_not_on_the_curve_and_the_key_is_rejected()
    {
        using var key = new TestKey();
        var y = (byte[])key.Y.Clone();
        y[^1] ^= 0x01;

        var jwk = TestKey.JwkOf(key.X, y);

        EcP256PublicKey.TryParseJwk(jwk, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull().ShouldContain("not on the P-256 curve");
        Es256Verifier.Verify(jwk, Message, "MAYCAQEC").Status.ShouldBe(VerificationStatus.MalformedKey);
    }

    [Fact]
    public void The_point_0_0_is_rejected()
    {
        EcP256PublicKey.TryParseJwk(TestKey.JwkOf(new byte[32], new byte[32]), out _, out _).ShouldBeFalse();
    }

    [Fact]
    public void Coordinates_equal_to_or_above_the_field_prime_are_rejected()
    {
        using var key = new TestKey();
        var prime = P256Curve.Prime.ToByteArray(isUnsigned: true, isBigEndian: true);

        EcP256PublicKey.TryParseJwk(TestKey.JwkOf(prime, key.Y), out _, out _).ShouldBeFalse("x = p");
        EcP256PublicKey.TryParseJwk(TestKey.JwkOf(key.X, prime), out _, out _).ShouldBeFalse("y = p");
        EcP256PublicKey.TryParseJwk(TestKey.JwkOf(Enumerable.Repeat((byte)0xFF, 32).ToArray(), key.Y), out _, out _).ShouldBeFalse("x = 2^256 - 1");
    }

    [Theory]
    [InlineData(31)]
    [InlineData(33)]
    [InlineData(0)]
    [InlineData(64)]
    public void Coordinates_must_be_exactly_32_bytes(int length)
    {
        using var key = new TestKey();
        var wrong = new byte[length];
        key.X.AsSpan(0, Math.Min(length, 32)).CopyTo(wrong);

        EcP256PublicKey.TryParseJwk(TestKey.JwkOf(wrong, key.Y), out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("{\"kty\":\"RSA\",\"crv\":\"P-256\"}")]
    [InlineData("{\"kty\":\"OKP\",\"crv\":\"Ed25519\"}")]
    [InlineData("{\"crv\":\"P-256\"}")]
    [InlineData("{\"kty\":\"EC\"}")]
    [InlineData("{\"kty\":\"ec\",\"crv\":\"P-256\"}")]
    [InlineData("{\"kty\":\"EC\",\"crv\":\"p-256\"}")]
    [InlineData("{\"kty\":\"EC\",\"crv\":\"secp256r1\"}")]
    [InlineData("{\"kty\":\"EC\",\"crv\":\"P-384\"}")]
    [InlineData("{\"kty\":\"EC\",\"crv\":\"P-521\"}")]
    [InlineData("{\"kty\":\"EC\",\"crv\":\"secp256k1\"}")]
    [InlineData("{\"kty\":1,\"crv\":\"P-256\"}")]
    [InlineData("[]")]
    [InlineData("\"EC\"")]
    [InlineData("null")]
    [InlineData("{}")]
    public void A_JWK_that_is_not_an_EC_P256_key_is_rejected(string jwkJson)
    {
        var jwk = TestKey.ParseDetached(jwkJson);

        EcP256PublicKey.TryParseJwk(jwk, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull();
        Es256Verifier.Verify(jwk, Message, "MAYCAQEC").Status.ShouldBe(VerificationStatus.MalformedKey);
    }

    [Fact]
    public void A_JWK_with_the_private_scalar_d_is_rejected_because_private_material_must_never_be_registered()
    {
        using var key = new TestKey();
        var withD = TestKey.ParseDetached(
            $"{{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"{Base64UrlStrict.Encode(key.X)}\",\"y\":\"{Base64UrlStrict.Encode(key.Y)}\",\"d\":\"{Base64UrlStrict.Encode(new byte[32])}\"}}");

        EcP256PublicKey.TryParseJwk(withD, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull().ShouldContain("private");
        Es256Verifier.Verify(withD, Message, "MAYCAQEC").Status.ShouldBe(VerificationStatus.MalformedKey);
    }

    [Fact]
    public void Coordinates_with_base64_padding_or_the_standard_alphabet_are_rejected()
    {
        using var key = new TestKey();
        var x = Base64UrlStrict.Encode(key.X);

        string Jwk(string xValue) =>
            $"{{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"{xValue}\",\"y\":\"{Base64UrlStrict.Encode(key.Y)}\"}}";

        EcP256PublicKey.TryParseJwk(Jwk(x + "="), out _, out _).ShouldBeFalse("padding");
        EcP256PublicKey.TryParseJwk(Jwk(x.Replace('-', '+').Replace('_', '/') + "="), out _, out _).ShouldBeFalse("standard alphabet with padding");
        EcP256PublicKey.TryParseJwk(Jwk(x), out _, out var error).ShouldBeTrue(error);
    }

    [Fact]
    public void A_duplicate_member_in_the_JWK_is_rejected()
    {
        using var key = new TestKey();
        var x = Base64UrlStrict.Encode(key.X);
        var y = Base64UrlStrict.Encode(key.Y);
        var jwk = TestKey.ParseDetached($"{{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"{x}\",\"x\":\"{x}\",\"y\":\"{y}\"}}");

        EcP256PublicKey.TryParseJwk(jwk, out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull().ShouldContain("duplicate");
    }

    [Theory]
    [InlineData("\"alg\":\"ES256\"", true)]
    [InlineData("\"alg\":\"ES384\"", false)]
    [InlineData("\"alg\":\"none\"", false)]
    [InlineData("\"use\":\"sig\"", true)]
    [InlineData("\"use\":\"enc\"", false)]
    [InlineData("\"kid\":\"device-1\"", true)]
    [InlineData("\"key_ops\":[\"verify\"]", true)]
    public void Optional_alg_and_use_must_agree_with_ES256_signing_and_other_metadata_is_tolerated(string extraMember, bool accepted)
    {
        using var key = new TestKey();
        var jwk = TestKey.ParseDetached(
            $"{{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"{Base64UrlStrict.Encode(key.X)}\",\"y\":\"{Base64UrlStrict.Encode(key.Y)}\",{extraMember}}}");

        EcP256PublicKey.TryParseJwk(jwk, out _, out _).ShouldBe(accepted);
    }

    [Fact]
    public void A_JWK_given_as_text_is_parsed_and_invalid_JSON_is_a_result_not_an_exception()
    {
        using var key = new TestKey();
        var text = $"{{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"{Base64UrlStrict.Encode(key.X)}\",\"y\":\"{Base64UrlStrict.Encode(key.Y)}\"}}";

        EcP256PublicKey.TryParseJwk(text, out _, out _).ShouldBeTrue();
        EcP256PublicKey.TryParseJwk("{not json", out _, out var error).ShouldBeFalse();
        error.ShouldNotBeNull();
    }
}
