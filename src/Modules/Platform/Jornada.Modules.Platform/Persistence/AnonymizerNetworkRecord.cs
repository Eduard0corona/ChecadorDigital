namespace Jornada.Modules.Platform.Persistence;

/// <summary>
/// A row of <c>plat.AnonymizerNetwork</c> (05 §7.6, F12; BLK-F1-007 part 7d): a range of addresses announced by a cloud, hosting, VPN or relay provider of
/// the curated list (<c>AnonymizerAsns</c>). Global, without a tenant (06 §4.2), and without personal data: it is the public routing table of the
/// Internet. The monthly job replaces every row at once; nothing else writes it.
/// </summary>
internal sealed class AnonymizerNetworkRecord
{
    /// <summary>4 or 6.</summary>
    public byte Family { get; set; }

    /// <summary>The first address of the range, in network order: 4 bytes for IPv4, 16 for IPv6.</summary>
    public byte[] RangeStart { get; set; } = [];

    /// <summary>The last address of the range, of the length of <see cref="RangeStart"/>.</summary>
    public byte[] RangeEnd { get; set; } = [];

    /// <summary>The autonomous system that announces the range (for whoever reads the base; the lookup only asks whether an address is in it).</summary>
    public long Asn { get; set; }
}
