using NodaTime;
using NodaTime.TimeZones;
using Shouldly;

namespace Jornada.SharedKernel.Tests;

/// <summary>
/// The zone of each state and municipality of Mexico (RF-ADM-003 CA1): it suggests the zone of a work site and gives the zone of each row of
/// <c>plat.Municipality</c> (BLK-F1-010 part 10c-3).
/// </summary>
public sealed class MexicoTimeZonesTests
{
    [Fact]
    public void RF_ADM_003_CA1_an_address_in_sonora_suggests_america_hermosillo() =>
        MexicoTimeZones.Suggest("26").ShouldBe("America/Hermosillo");

    [Theory]
    [InlineData("02", "America/Tijuana")]
    [InlineData("03", "America/Mazatlan")]
    [InlineData("08", "America/Chihuahua")]
    [InlineData("09", "America/Mexico_City")]
    [InlineData("19", "America/Monterrey")]
    [InlineData("23", "America/Cancun")]
    [InlineData("31", "America/Merida")]
    public void Each_state_suggests_the_zone_of_most_of_it(string state, string zone) => MexicoTimeZones.Suggest(state).ShouldBe(zone);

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
            var zone = MexicoTimeZones.Suggest(state).ShouldNotBeNull(state);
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
    public void A_code_that_is_not_of_a_state_suggests_nothing(string? state) => MexicoTimeZones.Suggest(state).ShouldBeNull();

    [Theory]
    [InlineData("08", "08037", "America/Ciudad_Juarez")]
    [InlineData("08", "08052", "America/Ojinaga")]
    [InlineData("08", "08019", "America/Chihuahua")]
    [InlineData("28", "28022", "America/Matamoros")]
    [InlineData("28", "28038", "America/Monterrey")]
    [InlineData("05", "05025", "America/Matamoros")]
    [InlineData("19", "19005", "America/Matamoros")]
    [InlineData("19", "19039", "America/Monterrey")]
    [InlineData("18", "18020", "America/Bahia_Banderas")]
    [InlineData("18", "18017", "America/Mazatlan")]
    [InlineData("26", "26030", "America/Hermosillo")]
    public void RF_ADM_003_CA1_the_municipality_suggests_its_own_zone_where_it_differs_from_its_state(string state, string municipality, string zone) =>
        MexicoTimeZones.Suggest(state, municipality).ShouldBe(zone);

    [Theory]
    [InlineData("08", null, "America/Chihuahua")]
    [InlineData("19", "08037", "America/Monterrey")]
    [InlineData("33", "08037", null)]
    [InlineData(null, "08037", null)]
    public void Without_a_municipality_of_its_state_the_state_suggests_the_zone(string? state, string? municipality, string? zone) =>
        MexicoTimeZones.Suggest(state, municipality).ShouldBe(zone);

    [Fact]
    public void Each_municipality_of_another_zone_names_a_zone_of_mexico_that_is_not_the_one_of_its_state()
    {
        var mexican = (TzdbDateTimeZoneSource.Default.Zone1970Locations ?? [])
            .Where(static location => location.Countries.Any(static country => country.Code == "MX"))
            .Select(static location => location.ZoneId)
            .ToHashSet(StringComparer.Ordinal);
        MexicoTimeZones.Exceptions.Count.ShouldBe(31, "22 of America/Matamoros, 5 of America/Ciudad_Juarez, 3 of America/Ojinaga and Bahía de Banderas");
        foreach (var (municipality, zone) in MexicoTimeZones.Exceptions)
        {
            municipality.Length.ShouldBe(5, municipality);
            mexican.ShouldContain(zone, municipality);
            zone.ShouldNotBe(MexicoTimeZones.Suggest(municipality[..2]), municipality);
        }

        MexicoTimeZones.Exceptions.Values.Distinct().Order(StringComparer.Ordinal)
            .ShouldBe(["America/Bahia_Banderas", "America/Ciudad_Juarez", "America/Matamoros", "America/Ojinaga"]);
    }
}
