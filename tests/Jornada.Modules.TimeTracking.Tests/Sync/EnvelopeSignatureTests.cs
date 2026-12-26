using System.Buffers.Text;
using System.Globalization;
using System.Numerics;
using System.Text;
using Jornada.Modules.TimeTracking.Domain.Sync;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests.Sync;

/// <summary>
/// ES256 over <c>JCS(envelope)</c> with the signature in strict DER and strict base64url (07 §4.3, ADR-021 §1, BLK-F1-013 part 13b): the key, then the form
/// of the signature, then the cryptography; the hostile shapes of the reference of BLK-F0-002; the known answers of RFC 6979; a high <c>s</c> accepted.
/// </summary>
public sealed class EnvelopeSignatureTests
{
    private static readonly byte[] Jcs = Envelopes.Read(Envelopes.Full).Canonical.EnvelopeJcs.ToArray();

    // RFC 6979 A.2.5: the key of ECDSA P-256, and its deterministic signatures with SHA-256 of "sample" (whose s is above n/2) and of "test".
    private static readonly byte[] Rfc6979X = Convert.FromHexString("60FED4BA255A9D31C961EB74C6356D68C049B8923B61FA6CE669622E60F29FB6");
    private static readonly byte[] Rfc6979Y = Convert.FromHexString("7903FE1008B8BC99A41AE9E95628BC64F2F1B20C2D7E9F5177A3C294D4462299");

    private const string SampleR = "EFD48B2AACB6A8FD1140DD9CD45E81D69D2C877B56AAF991C34D0EA84EAF3716";
    private const string SampleS = "F7CB1C942D657C41D436C7A1B6E29F65F3E900DBB9AFF4064DC4AB2F843ACDA8";

    public static TheoryData<string, string, string> Rfc6979Answers() => new()
    {
        { "sample", SampleR, SampleS },
        { "test", "F1ABB023518351CD71D881567B1EA663ED3EFCF6C5132B354F28D3B0B7D38367", "019F4113742A2B14BD25926B49C649155F267E60D3814B4C0CC84250E46F0083" },
    };

    [Fact]
    public void A_signature_of_the_device_over_the_JCS_of_the_envelope_is_valid()
    {
        using var key = new TestDeviceKey();

        Verify(Jcs, Encode(key.SignDer(Jcs)), key).ShouldBe(EnvelopeSignatureVerdict.Valid);
    }

    [Theory]
    [MemberData(nameof(Rfc6979Answers))]
    public void The_known_answers_of_RFC_6979_verify(string message, string r, string s)
    {
        var der = Forge.Der(Scalar(r), Scalar(s));

        EnvelopeSignature.Verify(Encoding.UTF8.GetBytes(message), Encode(der), Rfc6979X, Rfc6979Y).ShouldBe(EnvelopeSignatureVerdict.Valid);
        EnvelopeSignature.Verify(Encoding.UTF8.GetBytes(message + "."), Encode(der), Rfc6979X, Rfc6979Y).ShouldBe(EnvelopeSignatureVerdict.InvalidSignature);
    }

    [Fact]
    public void A_high_s_is_accepted_as_ES256_does_and_its_low_twin_too()
    {
        // The "sample" answer of RFC 6979 has s > n/2 as the signer produced it; (r, n − s) is the same signature with the other s.
        var r = Scalar(SampleR);
        var s = Scalar(SampleS);
        (s > P256.Order / 2).ShouldBeTrue("the case needs a high s");

        foreach (var der in new[] { Forge.Der(r, s), Forge.Der(r, P256.Order - s) })
        {
            EnvelopeSignature.Verify("sample"u8, Encode(der), Rfc6979X, Rfc6979Y).ShouldBe(EnvelopeSignatureVerdict.Valid);
        }

        using var key = new TestDeviceKey();
        var high = key.SignDerUntil(Jcs, static der => Forge.Split(der).S > P256.Order / 2);
        Verify(Jcs, Encode(high), key).ShouldBe(EnvelopeSignatureVerdict.Valid);
        Verify(Jcs, Encode(Forge.NegateS(high)), key).ShouldBe(EnvelopeSignatureVerdict.Valid);
    }

    [Fact]
    public void A_well_formed_signature_of_another_message_or_another_key_is_invalid()
    {
        using var key = new TestDeviceKey();
        using var other = new TestDeviceKey();
        var signature = Encode(key.SignDer(Jcs));
        var tampered = Jcs.ToArray();
        tampered[^2] ^= 0x01;

        Verify(tampered, signature, key).ShouldBe(EnvelopeSignatureVerdict.InvalidSignature);
        Verify(Jcs, signature, other).ShouldBe(EnvelopeSignatureVerdict.InvalidSignature);
        Verify(Jcs, Encode(key.SignDer(Envelopes.Read(Envelopes.Minimal).Canonical.EnvelopeJcs.Span)), key).ShouldBe(EnvelopeSignatureVerdict.InvalidSignature);
    }

    [Fact]
    public void Any_change_to_a_signed_member_invalidates_the_signature()
    {
        using var key = new TestDeviceKey();
        var signature = Encode(key.SignDer(Jcs));
        string[] changes =
        [
            Envelopes.FullWithRaw("deviceSeq", "312"),
            Envelopes.FullWithRaw("type", "\"ClockOut\""),
            Envelopes.FullWithRaw("time.deviceWallClock", "\"2027-01-15T10:30:00.001-06:00\""),
            Envelopes.FullWithRaw("time.lastSync.timeToken", "null"),
            Envelopes.FullWithRaw("evidence.location.accuracyM", "13"),
            Envelopes.FullWithout("comment"),
            Envelopes.FullWith(tree => tree["comment"] = null),
        ];

        foreach (var changed in changes)
        {
            Verify(Envelopes.Read(changed).Canonical.EnvelopeJcs.ToArray(), signature, key).ShouldBe(EnvelopeSignatureVerdict.InvalidSignature, changed);
        }
    }

    [Fact]
    public void The_order_of_members_and_the_spelling_of_escapes_received_do_not_matter()
    {
        // The server rebuilds JCS from what it received (07 §4.3): the device may serialize however it likes.
        using var key = new TestDeviceKey();
        var signature = Encode(key.SignDer(Jcs));
        var reordered = new System.Text.Json.Nodes.JsonObject(Envelopes.FullTree().Reverse().Select(member => KeyValuePair.Create(member.Key, member.Value?.DeepClone())));
        var escaped = Envelopes.Full.Replace("Llegu\\u00e9", "Llegué", StringComparison.Ordinal).Replace("🚀", "\\ud83d\\ude80", StringComparison.Ordinal);

        Verify(Envelopes.Read(reordered.ToJsonString()).Canonical.EnvelopeJcs.ToArray(), signature, key).ShouldBe(EnvelopeSignatureVerdict.Valid);
        Verify(Envelopes.Read(escaped).Canonical.EnvelopeJcs.ToArray(), signature, key).ShouldBe(EnvelopeSignatureVerdict.Valid);
    }

    public static TheoryData<string, string> MalformedTexts()
    {
        using var key = new TestDeviceKey();
        var good = Encode(key.SignDer(Jcs));
        var noStrayBits = good.Length % 4 == 3 ? good : Encode(key.SignDerUntil(Jcs, static der => der.Length % 3 == 2));
        var lastSymbol = noStrayBits[^1];
        var stray = Base64UrlAlphabet[Base64UrlAlphabet.IndexOf(lastSymbol, StringComparison.Ordinal) ^ 0x01];
        return new TheoryData<string, string>
        {
            { "empty", string.Empty },
            { "padding", good.Length % 4 == 0 ? good + "==" : good + new string('=', 4 - (good.Length % 4)) },
            { "standard alphabet", good.Replace('-', '+').Replace('_', '/') + (good.Contains('-') || good.Contains('_') ? string.Empty : "+") },
            { "leading space", " " + good },
            { "trailing newline", good + "\n" },
            { "inner whitespace", good[..10] + " " + good[10..] },
            { "a lone last symbol", good + "A" },
            { "stray bits in the last symbol", noStrayBits[..^1] + stray },
            { "longer than a DER P-256 signature", Encode(new byte[73]) },
            { "non-ASCII digit", good[..^1] + "٣" },
        };
    }

    [Theory]
    [MemberData(nameof(MalformedTexts))]
    public void A_text_that_is_not_strict_base64url_without_padding_is_a_malformed_signature(string name, string text)
    {
        using var key = new TestDeviceKey();

        Verify(Jcs, text, key).ShouldBe(EnvelopeSignatureVerdict.MalformedSignature, name);
    }

    [Fact]
    public void A_null_signature_is_malformed()
    {
        using var key = new TestDeviceKey();

        Verify(Jcs, null, key).ShouldBe(EnvelopeSignatureVerdict.MalformedSignature);
    }

    [Fact]
    public void The_P1363_form_and_every_non_strict_DER_are_malformed_signatures()
    {
        using var key = new TestDeviceKey();
        var der = key.SignDerUntil(Jcs, static der => der[4] < 0x80 && der[4] != 0x00);
        var (r, s) = Forge.Split(der);
        var cases = new Dictionary<string, byte[]>
        {
            ["P1363 (r||s)"] = key.SignP1363(Jcs),
            ["trailing byte"] = [.. der, 0x00],
            ["BER long-form length"] = [der[0], 0x81, der[1], .. der[2..]],
            ["indefinite length"] = [der[0], 0x80, .. der[2..], 0x00, 0x00],
            ["length one too long"] = [der[0], (byte)(der[1] + 1), .. der[2..]],
            ["length one too short"] = [der[0], (byte)(der[1] - 1), .. der[2..]],
            ["truncated"] = der[..^1],
            ["not a SEQUENCE"] = [0x31, .. der[1..]],
            ["r not an INTEGER"] = Forge.Sequence([0x03, .. Forge.Integer(r)[1..]], Forge.Integer(s)),
            ["non-minimal r"] = Forge.Sequence(Forge.Raw([0x00, .. Forge.Content(r)]), Forge.Integer(s)),
            ["negative r"] = Forge.Sequence(Forge.Raw([(byte)(Forge.Content(r)[0] | 0x80), .. Forge.Content(r)[1..]]), Forge.Integer(s)),
            ["empty r"] = Forge.Sequence(Forge.Raw(), Forge.Integer(s)),
            ["r of 34 bytes"] = Forge.Sequence(Forge.Raw([0x00, 0x00, .. new byte[32]]), Forge.Integer(s)),
            ["r is zero"] = Forge.Der(BigInteger.Zero, s),
            ["s is zero"] = Forge.Der(r, BigInteger.Zero),
            ["r is n"] = Forge.Der(P256.Order, s),
            ["s is n"] = Forge.Der(r, P256.Order),
            ["s above n"] = Forge.Der(r, P256.Order + 1),
            ["a third INTEGER"] = Forge.Sequence(Forge.Integer(r), Forge.Integer(s), Forge.Integer(BigInteger.One)),
            ["only r"] = Forge.Sequence(Forge.Integer(r)),
            ["shorter than 8 bytes"] = [0x30, 0x04, 0x02, 0x01, 0x01, 0x02],
        };

        foreach (var (name, bytes) in cases)
        {
            bytes.ShouldNotBe(der, name);
            DerEcdsaSignature.IsStrict(bytes).ShouldBeFalse(name);
            Verify(Jcs, Encode(bytes), key).ShouldBe(EnvelopeSignatureVerdict.MalformedSignature, name);
        }

        DerEcdsaSignature.IsStrict(der).ShouldBeTrue();
        DerEcdsaSignature.IsStrict(Forge.Der(BigInteger.One, P256.Order - 1)).ShouldBeTrue("the edges of [1, n−1] are scalars");
    }

    [Fact]
    public void A_registered_key_that_is_not_a_point_of_P256_is_a_malformed_key()
    {
        using var key = new TestDeviceKey();
        var signature = Encode(key.SignDer(Jcs));
        var notOnCurve = key.Y.ToArray();
        notOnCurve[^1] ^= 0x01;
        var prime = P256.Prime.ToByteArray(isUnsigned: true, isBigEndian: true);
        var cases = new Dictionary<string, (byte[] X, byte[] Y)>
        {
            ["y off the curve"] = (key.X, notOnCurve),
            ["x of 31 bytes"] = (key.X[1..], key.Y),
            ["y of 33 bytes"] = (key.X, [0x00, .. key.Y]),
            ["x equal to p"] = (prime, key.Y),
            ["the point at infinity written as zeros"] = (new byte[32], new byte[32]),
            ["empty"] = ([], []),
        };

        foreach (var (name, (x, y)) in cases)
        {
            P256.IsPublicKey(x, y).ShouldBeFalse(name);
            EnvelopeSignature.Verify(Jcs, signature, x, y).ShouldBe(EnvelopeSignatureVerdict.MalformedKey, name);
        }

        P256.IsPublicKey(key.X, key.Y).ShouldBeTrue();
    }

    [Fact]
    public void The_key_is_judged_before_the_form_of_the_signature_and_the_form_before_the_cryptography()
    {
        // ADR-021 §1: a broken key says so whatever the signature; a malformed signature says so even when no key could verify it.
        using var key = new TestDeviceKey();
        using var other = new TestDeviceKey();
        var badY = key.Y.ToArray();
        badY[^1] ^= 0x01;

        EnvelopeSignature.Verify(Jcs, string.Empty, key.X, badY).ShouldBe(EnvelopeSignatureVerdict.MalformedKey);
        EnvelopeSignature.Verify(Jcs, Encode(key.SignP1363(Jcs)), key.X, badY).ShouldBe(EnvelopeSignatureVerdict.MalformedKey);
        EnvelopeSignature.Verify(Jcs, Encode(key.SignDer(Jcs)), key.X, badY).ShouldBe(EnvelopeSignatureVerdict.MalformedKey);
        Verify(Jcs, Encode([.. other.SignDer(Jcs), 0x00]), key).ShouldBe(EnvelopeSignatureVerdict.MalformedSignature);
        Verify(Jcs, Encode(Forge.Der(P256.Order, BigInteger.One)), key).ShouldBe(EnvelopeSignatureVerdict.MalformedSignature);
    }

    [Fact]
    public void Strict_base64url_round_trips_and_refuses_what_an_encoder_never_writes()
    {
        for (var length = 0; length <= 40; length++)
        {
            var bytes = Enumerable.Range(0, length).Select(static i => (byte)((i * 37) + 11)).ToArray();
            var text = Base64Url.EncodeToString(bytes);

            if (length == 0)
            {
                StrictBase64Url.Decode(text, 64).ShouldBeNull("an empty text is not a value");
                continue;
            }

            StrictBase64Url.Decode(text, 64).ShouldBe(bytes);
            StrictBase64Url.Decode(text, length - 1).ShouldBeNull("longer than allowed");
        }
    }

    private const string Base64UrlAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    private static EnvelopeSignatureVerdict Verify(byte[] jcs, string? signature, TestDeviceKey key) => EnvelopeSignature.Verify(jcs, signature, key.X, key.Y);

    private static string Encode(byte[] bytes) => Base64Url.EncodeToString(bytes);

    private static BigInteger Scalar(string hex) => BigInteger.Parse("0" + hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    /// <summary>Takes a DER signature apart and puts it back in deliberately wrong ways (ported from the forge of BLK-F0-002). Test only.</summary>
    private static class Forge
    {
        public static (BigInteger R, BigInteger S) Split(byte[] der)
        {
            DerEcdsaSignature.IsStrict(der).ShouldBeTrue("only a strict signature is split");
            var rLength = der[3];
            var r = new BigInteger(der.AsSpan(4, rLength), isUnsigned: true, isBigEndian: true);
            var s = new BigInteger(der.AsSpan(6 + rLength), isUnsigned: true, isBigEndian: true);
            return (r, s);
        }

        public static byte[] Der(BigInteger r, BigInteger s) => Sequence(Integer(r), Integer(s));

        public static byte[] NegateS(byte[] der)
        {
            var (r, s) = Split(der);
            return Der(r, P256.Order - s);
        }

        public static byte[] Content(BigInteger value)
        {
            var bytes = value.IsZero ? [0x00] : value.ToByteArray(isUnsigned: true, isBigEndian: true);
            return bytes[0] >= 0x80 ? [0x00, .. bytes] : bytes;
        }

        public static byte[] Integer(BigInteger value) => Raw(Content(value));

        public static byte[] Raw(params byte[] content) => [0x02, (byte)content.Length, .. content];

        public static byte[] Sequence(params byte[][] parts)
        {
            byte[] body = [.. parts.SelectMany(static part => part)];
            return [0x30, (byte)body.Length, .. body];
        }
    }
}
