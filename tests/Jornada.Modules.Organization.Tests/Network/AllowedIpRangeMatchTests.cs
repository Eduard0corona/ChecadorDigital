using System.Net;
using Jornada.Modules.Organization.Domain.Network;
using Shouldly;

namespace Jornada.Modules.Organization.Tests.Network;

/// <summary>
/// Which allowed range a web punch matches (RF-VER-009, 05 §7.6, RN-142; BLK-F1-007 part 7c): the address between the first and the last address of a range
/// of its family; the range of the work site before the one of the organization, then the narrowest, then the smallest id.
/// </summary>
public sealed class AllowedIpRangeMatchTests
{
    private static readonly Guid First = Guid.Parse("00000000-0000-7000-8000-000000000001");
    private static readonly Guid Second = Guid.Parse("00000000-0000-7000-8000-000000000002");
    private static readonly Guid Third = Guid.Parse("00000000-0000-7000-8000-000000000003");

    [Fact]
    public void RF_VER_009_the_range_of_the_work_site_wins_over_the_one_of_the_organization_even_when_it_is_wider()
    {
        AllowedIpRangeCandidate[] candidates =
        [
            Candidate(First, IpRangeScope.Tenant, "201.150.10.0/28"),
            Candidate(Third, IpRangeScope.WorkSite, "201.150.0.0/16"),
        ];

        AllowedIpRangeMatch.Best(candidates, Address("201.150.10.5")).ShouldBe(Third);
        AllowedIpRangeMatch.Best(candidates, Address("201.150.200.5")).ShouldBe(Third);
    }

    [Fact]
    public void RF_VER_009_at_the_same_level_the_narrowest_range_wins_and_then_the_smallest_id()
    {
        AllowedIpRangeCandidate[] candidates =
        [
            Candidate(First, IpRangeScope.Tenant, "201.150.0.0/16"),
            Candidate(Third, IpRangeScope.Tenant, "201.150.10.0/24"),
            Candidate(Second, IpRangeScope.Tenant, "201.150.10.0/24"),
        ];

        AllowedIpRangeMatch.Best(candidates, Address("201.150.10.45")).ShouldBe(Second, "two equal networks at one level: the smallest id, always the same");
        AllowedIpRangeMatch.Best(candidates, Address("201.150.11.45")).ShouldBe(First);
        AllowedIpRangeMatch.Best(candidates.Reverse(), Address("201.150.10.45")).ShouldBe(Second, "whatever order the rows come in");
    }

    [Fact]
    public void RF_VER_009_the_ranges_that_hold_an_address_come_in_the_order_of_the_match_the_best_first()
    {
        var outside = Guid.Parse("00000000-0000-7000-8000-000000000004");
        AllowedIpRangeCandidate[] candidates =
        [
            Candidate(First, IpRangeScope.Tenant, "201.150.0.0/16"),
            Candidate(outside, IpRangeScope.WorkSite, "198.51.100.0/24"),
            Candidate(Second, IpRangeScope.Tenant, "201.150.10.0/24"),
            Candidate(Third, IpRangeScope.WorkSite, "201.0.0.0/8"),
        ];

        AllowedIpRangeMatch.Holding(candidates, Address("201.150.10.45")).Select(static candidate => candidate.Id).ShouldBe([Third, Second, First]);
        AllowedIpRangeMatch.Holding(candidates, Address("192.0.2.1")).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("201.150.10.0", true, "the first address")]
    [InlineData("201.150.10.255", true, "the last address")]
    [InlineData("201.150.9.255", false, "just before")]
    [InlineData("201.150.11.0", false, "just after")]
    [InlineData("::ffff:201.150.10.45", true, "an IPv4 address mapped in IPv6 is its IPv4 address")]
    [InlineData("2001:db8:10::1", false, "another family")]
    public void RF_VER_009_an_address_is_in_a_range_from_its_first_to_its_last_address(string address, bool holds, string why)
    {
        var candidate = Candidate(First, IpRangeScope.Tenant, "201.150.10.0/24");

        AllowedIpRangeMatch.Holds(candidate, Address(address)).ShouldBe(holds, why);
        AllowedIpRangeMatch.Best([candidate], Address(address)).ShouldBe(holds ? First : null, why);
    }

    [Fact]
    public void RF_VER_009_an_IPv6_address_matches_its_IPv6_range_and_no_range_matches_without_candidates()
    {
        var candidate = Candidate(First, IpRangeScope.WorkSite, "2001:db8:10::/48");

        AllowedIpRangeMatch.Best([candidate], Address("2001:db8:10:ffff::1")).ShouldBe(First);
        AllowedIpRangeMatch.Best([candidate], Address("2001:db8:11::1")).ShouldBeNull();
        AllowedIpRangeMatch.Best([], Address("201.150.10.45")).ShouldBeNull();
    }

    [Theory]
    [InlineData("201.150.10.45/32", 32)]
    [InlineData("201.150.10.0/24", 24)]
    [InlineData("198.51.100.128/25", 25)]
    [InlineData("10.0.0.0/8", 8)]
    [InlineData("10.128.0.0/9", 9)]
    [InlineData("2001::/16", 16)]
    [InlineData("2001:db8:10::/48", 48)]
    [InlineData("2001:db8::7/128", 128)]
    [InlineData("2001:db8::/33", 33)]
    public void The_prefix_of_a_range_is_the_bits_its_first_and_last_addresses_share(string cidr, int prefix)
    {
        var range = IpRange.Parse(cidr, out _).ShouldNotBeNull();

        AllowedIpRangeMatch.PrefixLength(range.Start, range.End).ShouldBe(prefix);
    }

    [Theory]
    [InlineData("201.150.10.45", 4, 4)]
    [InlineData("::ffff:201.150.10.45", 4, 4)]
    [InlineData("2001:db8::7", 16, 6)]
    [InlineData("fe80::1%3", 16, 6)]
    public void The_bytes_of_an_address_are_4_for_IPv4_and_16_for_IPv6(string address, int length, int family)
    {
        var bytes = AllowedIpRangeMatch.Bytes(IPAddress.Parse(address));

        bytes.Length.ShouldBe(length);
        AllowedIpRangeMatch.Family(bytes).ShouldBe((byte)family);
    }

    private static byte[] Address(string text) => AllowedIpRangeMatch.Bytes(IPAddress.Parse(text));

    private static AllowedIpRangeCandidate Candidate(Guid id, IpRangeScope scope, string cidr)
    {
        var range = IpRange.Parse(cidr, out _).ShouldNotBeNull();
        return new AllowedIpRangeCandidate(id, scope, range.Start, range.End);
    }
}
