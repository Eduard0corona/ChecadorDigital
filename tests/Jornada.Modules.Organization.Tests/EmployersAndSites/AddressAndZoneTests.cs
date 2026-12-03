using Jornada.Modules.Organization.Structure;
using NodaTime;
using NodaTime.TimeZones;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.EmployersAndSites;

/// <summary>The postal address of the structure and the IANA zone suggested by its state (RF-ADM-003 CA1).</summary>
public sealed class AddressAndZoneTests
{
    private static readonly PostalAddress Complete = new("Avenida Insurgentes Sur", "1602", null, "Crédito Constructor", "03940", "Benito Juárez", null, "09");

    [Fact]
    public void RF_ADM_003_CA1_an_address_in_sonora_suggests_america_hermosillo() =>
        MexicanTimeZones.Suggest("26").ShouldBe("America/Hermosillo");

    [Theory]
    [InlineData("02", "America/Tijuana")]
    [InlineData("03", "America/Mazatlan")]
    [InlineData("08", "America/Chihuahua")]
    [InlineData("09", "America/Mexico_City")]
    [InlineData("19", "America/Monterrey")]
    [InlineData("23", "America/Cancun")]
    [InlineData("31", "America/Merida")]
    public void Each_state_suggests_the_zone_of_most_of_it(string state, string zone) => MexicanTimeZones.Suggest(state).ShouldBe(zone);

    [Fact]
    public void Every_state_suggests_a_zone_of_mexico_in_the_database_of_zones()
    {
        var mexican = (TzdbDateTimeZoneSource.Default.Zone1970Locations ?? [])
            .Where(static location => location.Countries.Any(static country => country.Code == "MX"))
            .Select(static location => location.ZoneId)
            .ToHashSet(StringComparer.Ordinal);
        mexican.ShouldNotBeEmpty();
        foreach (var state in Enumerable.Range(1, 32).Select(static state => state.ToString("00", System.Globalization.CultureInfo.InvariantCulture)))
        {
            var zone = MexicanTimeZones.Suggest(state).ShouldNotBeNull(state);
            DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone).ShouldNotBeNull(zone);
            mexican.ShouldContain(zone, state);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("00")]
    [InlineData("33")]
    [InlineData("9")]
    [InlineData("+9")]
    [InlineData("ab")]
    [InlineData("026")]
    public void A_code_that_is_not_of_a_state_suggests_nothing(string? state) => MexicanTimeZones.Suggest(state).ShouldBeNull();

    [Fact]
    public void A_complete_address_has_no_errors_and_is_stored_without_its_empty_fields()
    {
        PostalAddress.Errors("address", Complete).ShouldBeEmpty();
        var json = Complete.ToJson();
        json.ShouldNotContain("interiorNumber");
        json.ShouldNotContain("null");
        PostalAddress.FromJson(json).ShouldBe(Complete);
    }

    [Fact]
    public void An_incomplete_address_names_each_field_under_its_path()
    {
        var broken = Complete with
        {
            Street = " ",
            ExteriorNumber = null,
            InteriorNumber = "",
            Neighborhood = new string('x', 121),
            PostalCode = "0394",
            Municipality = null,
            Locality = "   ",
            StateCode = "33",
        };
        PostalAddress.Errors("fiscalAddress", broken).Select(static error => error.Field).ShouldBe(
        [
            "fiscalAddress.street", "fiscalAddress.exteriorNumber", "fiscalAddress.neighborhood", "fiscalAddress.municipality",
            "fiscalAddress.interiorNumber", "fiscalAddress.locality", "fiscalAddress.postalCode", "fiscalAddress.stateCode",
        ]);
        PostalAddress.Errors("address", null).Select(static error => error.Field).ShouldBe(["address"]);
        PostalAddress.Errors("address", Complete with { PostalCode = "０３９４０" }).Select(static error => error.Field).ShouldBe(["address.postalCode"], "only ASCII digits");
    }
}
