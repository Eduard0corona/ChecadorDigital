using Jornada.Modules.Organization.Domain.Network;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Network;

/// <summary>
/// The allowed ranges of a web punch (RF-VER-009, 05 §7.6, 06 ENT-AllowedIpRange; BLK-F1-007 part 7b): CIDR written exactly, IPv4 and IPv6, in one canonical
/// text, with the first and last address of the range.
/// </summary>
public sealed class IpRangeTests
{
    [Theory]
    [InlineData("201.150.10.0/24", "201.150.10.0/24", 4, "201.150.10.0", "201.150.10.255")]
    [InlineData(" 201.150.10.45/32 ", "201.150.10.45/32", 4, "201.150.10.45", "201.150.10.45")]
    [InlineData("10.0.0.0/8", "10.0.0.0/8", 4, "10.0.0.0", "10.255.255.255")]
    [InlineData("198.51.100.128/25", "198.51.100.128/25", 4, "198.51.100.128", "198.51.100.255")]
    [InlineData("2001:DB8:10::/48", "2001:db8:10::/48", 6, "2001:db8:10::", "2001:db8:10:ffff:ffff:ffff:ffff:ffff")]
    [InlineData("2001:0db8:0010:0000::/64", "2001:db8:10::/64", 6, "2001:db8:10::", "2001:db8:10:0:ffff:ffff:ffff:ffff")]
    [InlineData("2001:db8::7/128", "2001:db8::7/128", 6, "2001:db8::7", "2001:db8::7")]
    public void RF_VER_009_a_range_is_read_in_one_canonical_text_with_its_first_and_last_address(
        string text, string cidr, int family, string start, string end)
    {
        var range = IpRange.Parse(text, out var problem).ShouldNotBeNull();

        problem.ShouldBeNull();
        range.Cidr.ShouldBe(cidr);
        range.Family.ShouldBe((byte)family);
        new System.Net.IPAddress(range.Start).ToString().ShouldBe(start);
        new System.Net.IPAddress(range.End).ToString().ShouldBe(end);
        range.Start.Length.ShouldBe(family == 4 ? 4 : 16);
        range.End.Length.ShouldBe(range.Start.Length);
    }

    [Theory]
    [InlineData(null, "Falta el rango", "absent")]
    [InlineData("  ", "Falta el rango", "blank")]
    [InlineData("201.150.10.45", "No es un rango", "an address without its prefix")]
    [InlineData("/24", "No es un rango", "a prefix without its address")]
    [InlineData("oficina/24", "No es un rango", "not an address")]
    [InlineData("201.150.10.0/33", "No es un rango", "a prefix longer than the address")]
    [InlineData("10.1/16", "No es un rango", ".NET reads 10.1 as 10.0.0.1: not four numbers")]
    [InlineData("010.0.0.0/8", "No es un rango", "a number with a leading zero")]
    [InlineData("201.150.10.0/24/8", "No es un rango", "two prefixes")]
    [InlineData("fe80::1%eth0/64", "No es un rango", "a zone of a link")]
    [InlineData("201.150.10.45/24", "empieza en 201.150.10.0", "bits after the prefix: a typo, not 201.150.10.0/24")]
    [InlineData("2001:db8:10::1/48", "empieza en 2001:db8:10::", "bits after the prefix in IPv6")]
    [InlineData("::ffff:201.150.10.0/120", "como IPv4", "an IPv4 network mapped in IPv6")]
    [InlineData("0.0.0.0/0", "de /8 a /32", "the whole Internet")]
    [InlineData("128.0.0.0/7", "de /8 a /32", "half of it")]
    [InlineData("::/0", "de /16 a /128", "the whole Internet in IPv6")]
    [InlineData("2000::/3", "de /16 a /128", "the global IPv6 unicast space")]
    public void RF_VER_009_what_is_not_a_range_written_exactly_is_refused_with_its_reason(string? text, string reason, string why)
    {
        IpRange.Parse(text, out var problem).ShouldBeNull(why);
        problem.ShouldNotBeNull(why).ShouldContain(reason, Case.Sensitive, why);
    }

    [Fact]
    public void A_text_longer_than_the_column_is_not_a_range()
    {
        IpRange.Parse("2001:0db8:0010:0000:0000:0000:0000:0000/0128", out var problem).ShouldBeNull("44 characters, over the 43 of 06 Cidr vc(43)");
        problem.ShouldNotBeNull().ShouldContain("No es un rango");
    }
}
