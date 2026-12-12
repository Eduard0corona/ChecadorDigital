using Jornada.Modules.Organization.Structure;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.EmployersAndSites;

/// <summary>The format of the RFC of an employer (RF-ADM-002 CA1): its letters by type of person, a date that exists and its homoclave.</summary>
public sealed class RfcTests
{
    [Theory]
    [InlineData("CPR990101AB1", "Moral")]
    [InlineData("C&A970301AB1", "Moral")] // the SAT keeps the ampersand of a legal name
    [InlineData("ÑAN000229XY9", "Moral")] // Ñ, and 29 of February of 2000
    [InlineData("GOMR800229XY2", "Physical")]
    [InlineData("XAXX010101000", "Physical")] // the generic RFC of the SAT: its check digit is not recomputed (SUPUESTO)
    public void RF_ADM_002_CA1_a_well_formed_rfc_is_valid(string rfc, string personType) =>
        Rfc.IsValid(rfc, personType).ShouldBeTrue();

    [Theory]
    [InlineData("CPR991301AB1", "Moral")] // month 13
    [InlineData("CPR990431AB1", "Moral")] // 31 of April
    [InlineData("CPR010229AB1", "Moral")] // 2001 and 1901 are not leap years
    [InlineData("cpr990101ab1", "Moral")] // lower case
    [InlineData("CPR990101AB", "Moral")] // 11 characters
    [InlineData("CPR990101AB12", "Moral")] // 13 for a legal person
    [InlineData("CP1990101AB1", "Moral")] // a digit among the letters
    [InlineData("CPR99010AAB1", "Moral")] // a letter in the date
    [InlineData("CPR990101A-1", "Moral")] // a symbol in the homoclave
    [InlineData("GOMR800229XY2", "Moral")]
    [InlineData("CPR990101AB1", "Physical")]
    [InlineData("CPR990101AB1", "Other")]
    [InlineData("CPR990101AB1", null)]
    [InlineData(null, "Moral")]
    [InlineData("", "Physical")]
    public void RF_ADM_002_CA1_an_rfc_with_an_invalid_format_is_not_valid(string? rfc, string? personType) =>
        Rfc.IsValid(rfc, personType).ShouldBeFalse();
}
