using System.Buffers.Text;
using Jornada.Modules.TimeTracking.Persistence;
using Jornada.Modules.TimeTracking.Punches;
using Jornada.SharedKernel;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>The note of a worker about a punch (D30): its shape, its commitment (05 §5.3, ADR-004) and the body of <c>PunchAnnotationAdded</c> (06 §5.3).</summary>
public sealed class PunchAnnotationTests
{
    private const string Text = "Llegué tarde por el tráfico; el checador no respondía. 🚌";

    private static readonly UserId Person = UserId.From(Guid.CreateVersion7());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    public void A_note_without_text_is_refused(string? text) =>
        Errors(text).ShouldHaveSingleItem().ShouldBe(("text", "Escribe la nota."));

    [Fact]
    public void A_note_has_at_most_1000_characters_as_the_column_counts_them()
    {
        Errors(new string('a', PunchNoteKinds.TextMaxLength)).ShouldBeEmpty();
        Errors(new string('a', PunchNoteKinds.TextMaxLength + 1)).ShouldHaveSingleItem().ShouldBe(("text", "La nota tiene más de 1,000 caracteres."));

        // nvc(1000) counts UTF-16 code units: an emoji outside the basic plane takes two of them.
        Errors(string.Concat(Enumerable.Repeat("🚌", 500))).ShouldBeEmpty();
        Errors(string.Concat(Enumerable.Repeat("🚌", 500)) + "a").ShouldHaveSingleItem();
    }

    [Fact]
    public void A_note_with_a_lone_surrogate_is_refused_because_it_has_no_UTF8()
    {
        Errors("antes \uD83D después").ShouldHaveSingleItem().ShouldBe(("text", "La nota tiene caracteres que no son válidos."));
        Should.Throw<ArgumentException>(() => PunchNotes.Commitment(new byte[32], "\uDC00"));
    }

    [Fact]
    public void The_commitment_is_the_HMAC_SHA256_of_the_text_exactly_as_written_keyed_by_its_salt()
    {
        // Computed apart (Python: hmac.new(bytes(range(32)), text.encode("utf-8"), hashlib.sha256)).
        var salt = Enumerable.Range(0, 32).Select(static value => (byte)value).ToArray();
        Convert.ToHexStringLower(PunchNotes.Commitment(salt, Text)).ShouldBe("a653232a62a642a303adeaa7e2157a4900a44b8b4342a4bdb3c240675e58bc5d");

        // No trimming nor normalization: another spelling of the same words is another commitment, and another salt too.
        PunchNotes.Commitment(salt, Text + " ").ShouldNotBe(PunchNotes.Commitment(salt, Text));
        PunchNotes.Commitment(new byte[32], Text).ShouldNotBe(PunchNotes.Commitment(salt, Text));
    }

    [Fact]
    public void The_body_of_PunchAnnotationAdded_has_the_3_fields_of_06_with_the_commitment_in_base64url_as_the_golden_vector()
    {
        // The entry of seq 4 of tests/Jornada.Verifier.Tests/vectors/v1/chain.json.
        var annotation = new PunchAnnotation
        {
            Id = Guid.Parse("0193f2d1-4e5f-7061-9273-8495a6b7c8d9"),
            PunchId = Guid.Parse("0193F2AA-1B2C-7D3E-8F40-5A6B7C8D9E0F"),
            Commitment = Base64Url.DecodeFromChars("Hk3Jm5Np7Qr9St1Uv3Wx5Yz7Ab9Cd1Ef3Gh5Ij7Kl9M"),
        };

        PunchLedger.PunchAnnotationAddedBody(annotation).ToJsonString().ShouldBe(
            """{"punchId":"0193f2aa-1b2c-7d3e-8f40-5a6b7c8d9e0f","annotationId":"0193f2d1-4e5f-7061-9273-8495a6b7c8d9","noteCommitment":"Hk3Jm5Np7Qr9St1Uv3Wx5Yz7Ab9Cd1Ef3Gh5Ij7Kl9M"}""",
            "the ids in their one canonical form and never the text");
    }

    private static IEnumerable<(string Field, string Message)> Errors(string? text) =>
        new AnnotatePunchValidator().Validate(new AnnotatePunchCommand(Person, Guid.CreateVersion7(), text))
            .SelectMany(static error => error.FieldErrors!.Select(static field => (field.Key, field.Value.Single())));
}
