using System.Text.Json;
using Jornada.Modules.Organization.Contracts.Verification;
using Jornada.Modules.Organization.Domain.Kiosks;
using NodaTime;
using NodaTime.Text;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Kiosks;

/// <summary>
/// The golden vectors of the rotating QR (<c>tests/fixtures/rotating-qr/jqr1-vectors.json</c>; 05 §7.3, ADR-006; BLK-F1-024 part 24a). They were written
/// by an independent implementation with only the standard library of Python, so this checks the C# against a second reading of the format; the app of the
/// kiosk (<c>apps/kiosk</c>, after BLK-F1-012) checks itself against the same file. The keys of the file are test data, never the secret of a kiosk.
/// </summary>
public sealed class RotatingQrVectorTests
{
    private static readonly Lazy<JsonDocument> Vectors = new(static () =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "jqr1-vectors.json"))));

    public static TheoryData<string, string, long, string> IssueVectors()
    {
        var data = new TheoryData<string, string, long, string>();
        foreach (var vector in Root.GetProperty("issue").EnumerateArray())
        {
            data.Add(vector.GetProperty("kiosk").GetString()!, vector.GetProperty("trustedTime").GetString()!, vector.GetProperty("window").GetInt64(), vector.GetProperty("token").GetString()!);
        }

        return data;
    }

    public static TheoryData<string, string, string, string, long?> VerifyVectors()
    {
        var data = new TheoryData<string, string, string, string, long?>();
        foreach (var vector in Root.GetProperty("verify").EnumerateArray())
        {
            var window = vector.GetProperty("window");
            data.Add(
                vector.GetProperty("kiosk").GetString()!,
                vector.GetProperty("token").GetString()!,
                vector.GetProperty("trustedAt").GetString()!,
                vector.GetProperty("result").GetString()!,
                window.ValueKind == JsonValueKind.Null ? null : window.GetInt64());
        }

        return data;
    }

    public static TheoryData<string> MalformedVectors()
    {
        var data = new TheoryData<string>();
        foreach (var text in Root.GetProperty("malformed").EnumerateArray())
        {
            data.Add(text.GetString()!);
        }

        return data;
    }

    private static JsonElement Root => Vectors.Value.RootElement;

    [Theory]
    [MemberData(nameof(IssueVectors))]
    public void RF_VER_004_a_kiosk_issues_the_token_of_the_vector_for_its_trusted_time(string kiosk, string trustedTime, long window, string token)
    {
        var (key, identity) = Kiosk(kiosk);
        var at = Parse(trustedTime);

        RotatingQrCodes.Window(at, identity.StepSeconds).ShouldBe(window);
        RotatingQrCodes.Issue(key, identity, at).Text.ShouldBe(token);
        RotatingQrCodes.Issue(key, identity, window).Text.ShouldBe(token);
    }

    [Theory]
    [MemberData(nameof(VerifyVectors))]
    public void RN_142_the_server_verifies_the_token_of_the_vector_as_the_vector_says(string kiosk, string token, string trustedAt, string result, long? window)
    {
        var (key, identity) = Kiosk(kiosk);
        RotatingQrToken.TryParse(token, out var parsed).ShouldBeTrue("a vector to verify is in the canonical form");

        RotatingQrCodes.Verify(key, identity, parsed, Parse(trustedAt)).ShouldBe(new RotatingQrCheck(Enum.Parse<RotatingQrResult>(result), window));
    }

    [Theory]
    [MemberData(nameof(MalformedVectors))]
    public void A_text_of_the_vectors_that_is_not_a_token_in_its_canonical_form_does_not_read(string text)
    {
        RotatingQrToken.TryParse(text, out var token).ShouldBeFalse();
        token.ShouldBeNull();
    }

    [Fact]
    public void The_vectors_cover_every_result_every_step_bound_and_both_edges_of_the_window()
    {
        var results = Root.GetProperty("verify").EnumerateArray().Select(static vector => vector.GetProperty("result").GetString()).ToHashSet();
        results.ShouldBe(["Valid", "Expired", "SignatureInvalid"], ignoreOrder: true);
        Root.GetProperty("malformed").GetArrayLength().ShouldBeGreaterThan(20);
        Root.GetProperty("kiosks").EnumerateObject().Select(static kiosk => kiosk.Value.GetProperty("stepSeconds").GetInt32()).Distinct()
            .ShouldBe([30, 15, 120], ignoreOrder: true);
    }

    private static (byte[] Key, RotatingQrKiosk Identity) Kiosk(string name)
    {
        var kiosk = Root.GetProperty("kiosks").GetProperty(name);
        return (
            Convert.FromHexString(kiosk.GetProperty("testKeyHex").GetString()!),
            new RotatingQrKiosk(kiosk.GetProperty("tenantShortCode").GetString()!, kiosk.GetProperty("kioskShortCode").GetString()!, kiosk.GetProperty("stepSeconds").GetInt32()));
    }

    private static Instant Parse(string text) => InstantPattern.ExtendedIso.Parse(text).Value;
}
