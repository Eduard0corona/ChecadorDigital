using System.Net;

namespace Jornada.Modules.Organization.Domain.Network;

/// <summary>An allowed range as the match of a web punch reads it: its id, its level and its first and last addresses (06 <c>RangeStart</c>/<c>RangeEnd</c>).</summary>
/// <param name="Id">The range.</param>
/// <param name="Scope">The whole organization or one work site.</param>
/// <param name="Start">The first address, 4 or 16 bytes in network order.</param>
/// <param name="End">The last address, of the same length.</param>
internal sealed record AllowedIpRangeCandidate(Guid Id, IpRangeScope Scope, byte[] Start, byte[] End);

/// <summary>
/// Which allowed range a web punch matches (RF-VER-009, 05 §7.6, RN-142): the address is between the first and the last address of the range, of its same
/// family. Among the ranges that hold it, the one of the work site before the one of the organization (the most specific level, as the policies, RN-220),
/// then the narrowest, then the smallest id, so the same punch always names the same range.
/// </summary>
internal static class AllowedIpRangeMatch
{
    /// <summary>
    /// The bytes of an address in network order: 4 for IPv4, 16 for IPv6. An IPv4 address mapped in IPv6 (<c>::ffff:201.150.10.45</c>) is its IPv4 address,
    /// as the proxies of SEC-020 already give it; the zone of an IPv6 address of a link is not part of it.
    /// </summary>
    public static byte[] Bytes(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).GetAddressBytes();
    }

    /// <summary>The family of <see cref="Bytes"/>, as 06 <c>Family</c> keeps it: 4 or 6.</summary>
    public static byte Family(ReadOnlySpan<byte> address) => address.Length == 4 ? (byte)4 : (byte)6;

    /// <summary>The range of <paramref name="candidates"/> that holds <paramref name="address"/>, by the order of this class; null when none does.</summary>
    public static Guid? Best(IEnumerable<AllowedIpRangeCandidate> candidates, byte[] address) =>
        Holding(candidates, address).Select(static candidate => (Guid?)candidate.Id).FirstOrDefault();

    /// <summary>The ranges of <paramref name="candidates"/> that hold <paramref name="address"/>, by the order of this class: the best one first.</summary>
    public static IEnumerable<AllowedIpRangeCandidate> Holding(IEnumerable<AllowedIpRangeCandidate> candidates, byte[] address)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(address);
        return candidates
            .Where(candidate => Holds(candidate, address))
            .OrderBy(static candidate => candidate.Scope == IpRangeScope.WorkSite ? 0 : 1)
            .ThenByDescending(static candidate => PrefixLength(candidate.Start, candidate.End))
            .ThenBy(static candidate => candidate.Id);
    }

    /// <summary>Whether the range holds the address: the three of the same length, and the address between the first and the last one, byte by byte.</summary>
    public static bool Holds(AllowedIpRangeCandidate candidate, ReadOnlySpan<byte> address)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        return candidate.Start.Length == address.Length
               && candidate.End.Length == address.Length
               && candidate.Start.AsSpan().SequenceCompareTo(address) <= 0
               && address.SequenceCompareTo(candidate.End) <= 0;
    }

    /// <summary>The prefix of a range in CIDR (every row is one, CK of 7b-1): the leading bits its first and last addresses share.</summary>
    public static int PrefixLength(ReadOnlySpan<byte> start, ReadOnlySpan<byte> end)
    {
        var bits = 0;
        for (var index = 0; index < start.Length && index < end.Length; index++)
        {
            var differ = start[index] ^ end[index];
            if (differ == 0)
            {
                bits += 8;
                continue;
            }

            return bits + System.Numerics.BitOperations.LeadingZeroCount((uint)differ) - 24;
        }

        return bits;
    }
}
