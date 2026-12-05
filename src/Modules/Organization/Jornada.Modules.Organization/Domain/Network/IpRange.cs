using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Jornada.Modules.Organization.Domain.Network;

/// <summary>The level of an allowed range of addresses (06 ENT-AllowedIpRange <c>ScopeType</c>): the whole organization or one work site.</summary>
internal enum IpRangeScope
{
    /// <summary>The whole organization: every worker of the tenant (05 §7.6, "por tenant").</summary>
    Tenant,

    /// <summary>One work site: the workers of the site on the day (05 §7.6, "por centro").</summary>
    WorkSite,
}

/// <summary>
/// A range of addresses from which a web punch may come (RF-VER-009, 05 §7.6, 06 ENT-AllowedIpRange): a network in CIDR notation, IPv4 or IPv6, written
/// exactly as one. Its text is canonical, so the same range is always the same text; its first and last addresses are the bytes of 06
/// <c>RangeStart</c>/<c>RangeEnd</c>.
/// </summary>
internal sealed class IpRange
{
    /// <summary>The shortest IPv4 prefix: a /8 is already sixteen million addresses. <c>SUPUESTO</c> (BLK-F1-007 part 7b): no range stands for the Internet.</summary>
    public const int MinIPv4Prefix = 8;

    /// <summary>The shortest IPv6 prefix, for the same reason as <see cref="MinIPv4Prefix"/>.</summary>
    public const int MinIPv6Prefix = 16;

    /// <summary>The longest text of a range (06 ENT-AllowedIpRange <c>Cidr vc(43)</c>: an IPv6 address of 39 characters and <c>/128</c>).</summary>
    public const int MaxLength = 43;

    private IpRange(IPNetwork network) => Network = network;

    /// <summary>The network.</summary>
    public IPNetwork Network { get; }

    /// <summary>The canonical text: the address of the network as .NET writes it (IPv6 compressed and in lower case) and its prefix.</summary>
    public string Cidr => $"{Network.BaseAddress}/{Network.PrefixLength.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>4 or 6 (06 <c>Family</c>).</summary>
    public byte Family => Network.BaseAddress.AddressFamily == AddressFamily.InterNetwork ? (byte)4 : (byte)6;

    /// <summary>The first address, 4 or 16 bytes in network order (06 <c>RangeStart</c>).</summary>
    public byte[] Start => Network.BaseAddress.GetAddressBytes();

    /// <summary>The last address, 4 or 16 bytes in network order (06 <c>RangeEnd</c>): the address of the network with every bit after the prefix set.</summary>
    public byte[] End
    {
        get
        {
            var bytes = Network.BaseAddress.GetAddressBytes();
            for (var bit = Network.PrefixLength; bit < bytes.Length * 8; bit++)
            {
                bytes[bit / 8] |= (byte)(0x80 >> (bit % 8));
            }

            return bytes;
        }
    }

    /// <summary>
    /// Reads a range as an administrator writes it. Returns null with the reason, in Spanish and without the text, when it is not one:
    /// <list type="bullet">
    /// <item>it needs its prefix, <c>201.150.10.0/24</c>; an address alone is not a range;</item>
    /// <item>an IPv4 address is four decimal numbers, so <c>10.1/16</c>, which .NET would read as <c>10.0.0.1</c>, is not one; an IPv6 address has no
    /// zone (<c>%eth0</c>), which only names a link of one machine;</item>
    /// <item>no bits after the prefix: <c>IPNetwork.TryParse</c> would silently clear them, so <c>201.150.10.45/24</c> is a typo, not
    /// <c>201.150.10.0/24</c>;</item>
    /// <item>an IPv4 address mapped in IPv6 is written as IPv4, the form in which the client arrives (<c>ForwardedRequest.Canonical</c>);</item>
    /// <item>from /8 for IPv4 and from /16 for IPv6.</item>
    /// </list>
    /// </summary>
    /// <param name="text">The range; spaces around it are ignored.</param>
    /// <param name="problem">Why it is not a range, or null.</param>
    public static IpRange? Parse(string? text, out string? problem)
    {
        var value = text?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            problem = "Falta el rango, en notación CIDR: por ejemplo, 201.150.10.0/24.";
            return null;
        }

        var slash = value.IndexOf('/', StringComparison.Ordinal);
        if (value.Length > MaxLength
            || slash <= 0
            || value.Contains('%', StringComparison.Ordinal)
            || !IPNetwork.TryParse(value, out var network)
            || !IPAddress.TryParse(value.AsSpan(0, slash), out var address)
            || (address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != value[..slash]))
        {
            problem = "No es un rango en notación CIDR: escribe la dirección de la red y su prefijo, por ejemplo 201.150.10.0/24 o 2001:db8:10::/48.";
            return null;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            problem = "Escribe una red IPv4 como IPv4, por ejemplo 201.150.10.0/24.";
            return null;
        }

        if (!address.Equals(network.BaseAddress))
        {
            problem = $"La dirección tiene bits después del prefijo. La red de ese prefijo empieza en {network.BaseAddress}.";
            return null;
        }

        var range = new IpRange(network);
        var minimum = range.Family == 4 ? MinIPv4Prefix : MinIPv6Prefix;
        if (network.PrefixLength < minimum)
        {
            problem = range.Family == 4
                ? $"Un rango IPv4 va de /{MinIPv4Prefix} a /32: uno más amplio abarca casi todo Internet."
                : $"Un rango IPv6 va de /{MinIPv6Prefix} a /128: uno más amplio abarca casi todo Internet.";
            return null;
        }

        problem = null;
        return range;
    }
}
