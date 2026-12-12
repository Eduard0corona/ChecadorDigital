using Jornada.Modules.Platform.Anonymizers;
using Shouldly;

namespace Jornada.Modules.Platform.Tests.Anonymizers;

/// <summary>The curated list of the autonomous systems of cloud, hosting, VPN and relay providers (05 §7.6, F12; BLK-F1-007 part 7d).</summary>
public sealed class AnonymizerAsnsTests
{
    [Fact]
    public void Each_system_of_the_list_is_once_with_its_name_and_a_number_of_32_bits()
    {
        AnonymizerAsns.All.Select(static entry => entry.Asn).ShouldBeUnique();
        AnonymizerAsns.All.ShouldAllBe(static entry => entry.Asn >= 1 && entry.Asn <= uint.MaxValue && entry.Name.Length > 0);
        AnonymizerAsns.Numbers.Count.ShouldBe(AnonymizerAsns.All.Count);
        Enum.GetValues<AnonymizerKind>().ShouldAllBe(static kind => AnonymizerAsns.All.Any(entry => entry.Kind == kind));
    }

    [Theory]
    [InlineData(8151)] // Uninet (Telmex)
    [InlineData(22884)] // Totalplay
    [InlineData(13999)] // Mega Cable
    [InlineData(6503)] // Axtel
    public void F12_no_access_network_of_Mexico_is_in_the_list(long asn) =>
        AnonymizerAsns.Numbers.ShouldNotContain(asn, "the workers connect from these networks: an address of one is never of an anonymizer");
}
