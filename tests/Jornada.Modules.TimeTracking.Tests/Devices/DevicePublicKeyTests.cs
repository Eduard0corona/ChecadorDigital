using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jornada.Modules.TimeTracking.Domain.Devices;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Devices;

/// <summary>The public JWK of a device and its RFC 7638 thumbprint (BLK-F1-011 part 11a; 05 §6.1, SEC-012, 06 ENT-EmployeeDevice, ADR-021 §1).</summary>
public sealed class DevicePublicKeyTests
{
    // The key of the example of 07 API-Devices (also RFC 7517 A.1); its thumbprint was computed apart, with Python's hashlib over the same canonical text.
    private const string X = "f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU";
    private const string Y = "x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0";
    private const string ExampleThumbprint = "oKIywvGUpTVTyxMQ3bwIIeQUudfr_CkLMjCE19ECD-U";

    // The generator of P-256 (FIPS 186-4 D.1.2.3), a second point with a thumbprint computed apart.
    private const string Gx = "axfR8uEsQkf4vOblY6RA8ncDfYEt6zOg9KE5RdiYwpY";
    private const string Gy = "T-NC4v4af5uO5-tKfA-eFivOM1drMV7Oy7ZAaDe_UfU";
    private const string GeneratorThumbprint = "xx0BcA-wMohw8atYDJOe6peGModklG2wRHBlXHMvl0M";

    // The prime of the field: a coordinate equal to it is not reduced, so it is no point.
    private const string Prime = "_____wAAAAEAAAAAAAAAAAAAAAD_______________8";

    [Fact]
    public void The_key_of_the_example_of_07_reads_and_its_thumbprint_is_the_one_of_RFC_7638()
    {
        var key = Read($$"""{"kty":"EC","crv":"P-256","x":"{{X}}","y":"{{Y}}"}""");

        key.CanonicalJwk.ShouldBe($$"""{"crv":"P-256","kty":"EC","x":"{{X}}","y":"{{Y}}"}""");
        Base64Url.EncodeToString(key.Thumbprint.Span).ShouldBe(ExampleThumbprint);
        key.Thumbprint.Length.ShouldBe(32, "06 PublicKeyThumbprint b32");
        Base64Url.EncodeToString(key.X).ShouldBe(X);
        Base64Url.EncodeToString(key.Y).ShouldBe(Y);
        Base64Url.EncodeToString(Read($$"""{"kty":"EC","crv":"P-256","x":"{{Gx}}","y":"{{Gy}}"}""").Thumbprint.Span).ShouldBe(GeneratorThumbprint);
    }

    [Fact]
    public void The_order_of_the_members_and_the_tolerated_metadata_change_neither_the_stored_text_nor_the_thumbprint()
    {
        var plain = Read($$"""{"kty":"EC","crv":"P-256","x":"{{X}}","y":"{{Y}}"}""");
        var decorated = Read($$"""{"y":"{{Y}}","kid":"installation-7","use":"sig","x":"{{X}}","alg":"ES256","crv":"P-256","kty":"EC"}""");

        decorated.CanonicalJwk.ShouldBe(plain.CanonicalJwk);
        decorated.Thumbprint.ToArray().ShouldBe(plain.Thumbprint.ToArray());
    }

    public static TheoryData<string, string> BadKeys() => new()
    {
        { "[]", "NotAnObject" },
        { "\"EC\"", "NotAnObject" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X}}","x":"{{Gx}}","y":"{{Y}}"}""", "DuplicateMember" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X}}","y":"{{Y}}","d":"jpsQnnGQmL-YBIffH1136cspYG6-0iY7X1fCE9-E9LI"}""", "PrivateKeyPresent" },
        { $$"""{"kty":"RSA","crv":"P-256","x":"{{X}}","y":"{{Y}}","d":""}""", "PrivateKeyPresent" },
        { $$"""{"kty":"RSA","crv":"P-256","x":"{{X}}","y":"{{Y}}"}""", "WrongKeyType" },
        { $$"""{"kty":"ec","crv":"P-256","x":"{{X}}","y":"{{Y}}"}""", "WrongKeyType" },
        { $$"""{"crv":"P-256","x":"{{X}}","y":"{{Y}}"}""", "WrongKeyType" },
        { $$"""{"kty":"EC","crv":"P-384","x":"{{X}}","y":"{{Y}}"}""", "WrongCurve" },
        { $$"""{"kty":"EC","x":"{{X}}","y":"{{Y}}"}""", "WrongCurve" },
        { $$"""{"kty":"EC","crv":"P-256","alg":"RS256","x":"{{X}}","y":"{{Y}}"}""", "WrongAlgorithm" },
        { $$"""{"kty":"EC","crv":"P-256","alg":null,"x":"{{X}}","y":"{{Y}}"}""", "WrongAlgorithm" },
        { $$"""{"kty":"EC","crv":"P-256","use":"enc","x":"{{X}}","y":"{{Y}}"}""", "WrongUse" },
        { $$"""{"kty":"EC","crv":"P-256","y":"{{Y}}"}""", "BadCoordinate" },
        { $$"""{"kty":"EC","crv":"P-256","x":42,"y":"{{Y}}"}""", "BadCoordinate" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X}}=","y":"{{Y}}"}""", "BadCoordinate" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X[..^1]}}","y":"{{Y}}"}""", "BadCoordinate" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X}}A","y":"{{Y}}"}""", "BadCoordinate" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X}}","y":"{{Y.Replace('_', '/')}}"}""", "BadCoordinate" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X}}","y":" {{Y[1..]}}"}""", "BadCoordinate" },
        // 'U' and 'V' differ only in the two bits the last letter carries past the 32 bytes: the same bytes, a second text.
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X[..^1]}}V","y":"{{Y}}"}""", "BadCoordinate" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{X}}","y":"{{Y[..^1]}}4"}""", "NotOnCurve" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{Y}}","y":"{{X}}"}""", "NotOnCurve" },
        { $$"""{"kty":"EC","crv":"P-256","x":"{{Prime}}","y":"{{Y}}"}""", "NotOnCurve" },
    };

    [Theory]
    [MemberData(nameof(BadKeys))]
    public void A_key_that_is_not_a_public_P_256_point_gives_its_first_problem_and_no_key(string jwk, string problem)
    {
        using var document = JsonDocument.Parse(jwk);

        DevicePublicKey.TryRead(document.RootElement, out var key).ToString().ShouldBe(problem);
        key.ShouldBeNull();
    }

    [Fact]
    public void A_key_made_by_the_platform_reads_and_verifies_its_own_der_signature()
    {
        // What a device sends (05 §6.1, ADR-021 §1): a fresh P-256 key, its public JWK and an ES256 signature in DER over a message.
        using var device = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = device.ExportParameters(includePrivateParameters: false);
        var message = Encoding.UTF8.GetBytes("""{"v":1}""");
        var signature = device.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        var key = Read($$"""{"kty":"EC","crv":"P-256","x":"{{Base64Url.EncodeToString(parameters.Q.X)}}","y":"{{Base64Url.EncodeToString(parameters.Q.Y)}}"}""");

        using var server = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = key.X.ToArray(), Y = key.Y.ToArray() } });
        server.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence).ShouldBeTrue();
        DevicePublicKey.IsOnCurve(parameters.Q.X, parameters.Q.Y).ShouldBeTrue();
    }

    [Fact]
    public void The_point_at_infinity_has_no_affine_form_and_is_never_a_key()
    {
        var zero = new byte[DevicePublicKey.CoordinateBytes];

        DevicePublicKey.IsOnCurve(zero, zero).ShouldBeFalse();
    }

    private static DevicePublicKey Read(string jwk)
    {
        using var document = JsonDocument.Parse(jwk);
        DevicePublicKey.TryRead(document.RootElement, out var key).ShouldBeNull();
        return key.ShouldNotBeNull();
    }
}
