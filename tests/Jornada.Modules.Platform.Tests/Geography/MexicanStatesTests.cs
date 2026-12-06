using Jornada.Modules.Platform.Geography;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Geography;

/// <summary>The abbreviations of the states for the readable reference of a municipality (05 §7.2, BLK-F1-010 part 10c-3).</summary>
public sealed class MexicanStatesTests
{
    [Theory]
    [InlineData("01", "Ags.")]
    [InlineData("09", "CDMX")]
    [InlineData("23", "Q. Roo")]
    [InlineData("25", "Sin.")]
    [InlineData("32", "Zac.")]
    public void Each_state_has_its_abbreviation(string stateCode, string abbreviation) =>
        MexicanStates.Abbreviation(stateCode).ShouldBe(abbreviation);

    [Fact]
    public void Each_of_the_32_states_has_an_abbreviation_and_no_two_share_one()
    {
        var abbreviations = Enumerable.Range(1, 32).Select(static state => MexicanStates.Abbreviation($"{state:00}")).ToList();

        abbreviations.ShouldAllBe(static abbreviation => abbreviation != null);
        abbreviations.ShouldBeUnique();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("33")]
    [InlineData("1")]
    [InlineData("001")]
    [InlineData("2a")]
    [InlineData("\uFF12\uFF15")] // in full-width digits
    public void A_code_that_is_not_a_state_has_none(string? stateCode) => MexicanStates.Abbreviation(stateCode).ShouldBeNull();
}
