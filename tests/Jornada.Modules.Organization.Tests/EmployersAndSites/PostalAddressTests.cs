using Jornada.Modules.Organization.Structure;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.EmployersAndSites;

/// <summary>The postal address of the structure. The zone its municipality and its state suggest (RF-ADM-003 CA1) is in <c>MexicoTimeZonesTests</c>.</summary>
public sealed class PostalAddressTests
{
    private static readonly PostalAddress Complete = new("Avenida Insurgentes Sur", "1602", null, "Crédito Constructor", "03940", "Benito Juárez", null, "09");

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
