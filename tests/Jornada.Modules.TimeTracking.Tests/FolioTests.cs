using System.Text.RegularExpressions;
using Jornada.Modules.TimeTracking.Domain;
using Shouldly;

namespace Jornada.Modules.TimeTracking.Tests;

/// <summary>06 ENT-Punch <c>Folio</c>: <c>J-XXXXX-XXXXX</c> from 50 bits of SHA-256 of the id, and how a person writes it.</summary>
public sealed partial class FolioTests
{
    [Theory]
    // Computed apart, in Python: sha256(uuid.UUID(id).bytes), the first 50 bits in Crockford's base32.
    [InlineData("0190a000-0000-7000-8000-000000000001", "J-9P273-X01WF")]
    [InlineData("01937b2e-4c5d-7e8f-9a0b-1c2d3e4f5a6b", "J-XY0TX-DJ9AT")]
    public void The_folio_is_the_hash_of_the_id_in_the_order_of_its_text(string id, string folio)
    {
        Folio.Of(Guid.Parse(id)).ShouldBe(folio);
    }

    [Fact]
    public void Every_folio_has_the_shape_of_06()
    {
        for (var index = 0; index < 200; index++)
        {
            var folio = Folio.Of(Guid.CreateVersion7());

            folio.Length.ShouldBe(Folio.Length);
            Shape().IsMatch(folio).ShouldBeTrue(folio);
        }
    }

    [Fact]
    public void The_same_id_always_gives_the_same_folio()
    {
        var id = Guid.CreateVersion7();

        Folio.Of(id).ShouldBe(Folio.Of(id));
    }

    [Theory]
    [InlineData("J-9P273-X01WF")]
    [InlineData("j-9p273-x01wf")]
    [InlineData("9P273X01WF")]
    [InlineData("J9P273X01WF")]
    [InlineData(" 9p273 x01wf ")]
    [InlineData("J-9P273-XOLWF")]
    [InlineData("J-9P273-XoIWF")]
    public void A_folio_as_a_person_writes_it_reads_as_its_canonical_form(string text)
    {
        Folio.TryNormalize(text, out var folio).ShouldBeTrue();
        folio.ShouldBe("J-9P273-X01WF");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("J-9P273-X01W")]
    [InlineData("j-9P273X01W")]
    [InlineData("J-9P273-X01WFF")]
    [InlineData("J-9P273-X01WU")]
    [InlineData("K-9P273-X01WF")]
    [InlineData("J-9P27*-X01WF")]
    [InlineData("J-9P273-X01WF-J-9P273-X01WF-J-9P273")]
    public void Anything_else_is_no_folio(string? text)
    {
        Folio.TryNormalize(text, out var folio).ShouldBeFalse();
        folio.ShouldBeNull();
    }

    [GeneratedRegex("^J-[0-9A-HJKMNP-TV-Z]{5}-[0-9A-HJKMNP-TV-Z]{5}$")]
    private static partial Regex Shape();
}
