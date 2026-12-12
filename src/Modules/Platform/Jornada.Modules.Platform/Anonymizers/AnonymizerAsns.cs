namespace Jornada.Modules.Platform.Anonymizers;

/// <summary>What kind of provider announces an autonomous system of <see cref="AnonymizerAsns"/>.</summary>
internal enum AnonymizerKind
{
    /// <summary>A public cloud: its addresses are of servers, not of the connection of a person.</summary>
    Cloud,

    /// <summary>Hosting and dedicated servers, where VPN and proxy services rent their exits.</summary>
    Hosting,

    /// <summary>The network of a VPN service itself.</summary>
    Vpn,

    /// <summary>A relay that hides the address of whoever uses it (Cloudflare WARP, iCloud Private Relay).</summary>
    Relay,
}

/// <summary>An autonomous system of the curated list: its number, who announces it and what kind of provider it is.</summary>
/// <param name="Asn">The number of the autonomous system.</param>
/// <param name="Name">Who announces it, as the routing registries name it.</param>
/// <param name="Kind">What kind of provider it is.</param>
internal sealed record AnonymizerAsn(long Asn, string Name, AnonymizerKind Kind);

/// <summary>
/// The curated list of the autonomous systems of cloud, hosting, VPN and relay providers (05 §7.6 "base local de ASN de nube/VPN", F12): only the ranges
/// they announce enter <c>plat.AnonymizerNetwork</c>. <c>SUPUESTO:</c> no document fixes the list; these are the large public clouds, the hosting where VPN
/// services rent their exits, the networks of the best known VPN services and the relays of Cloudflare WARP and iCloud Private Relay. None is an access
/// network of Mexico (Telmex, Totalplay, Megacable, Axtel...), where the workers connect from (<c>AnonymizerAsnsTests</c>). A change of the list is a change of
/// code, reviewed in its PR; the signal it feeds is <c>Medium</c> and only accompanies an address that already failed its rule (RF-VER-009 CA2).
/// </summary>
internal static class AnonymizerAsns
{
    /// <summary>The list, by kind and number.</summary>
    public static IReadOnlyList<AnonymizerAsn> All { get; } =
    [
        new(8075, "Microsoft (Azure)", AnonymizerKind.Cloud),
        new(8987, "Amazon Data Services Ireland (AWS)", AnonymizerKind.Cloud),
        new(14618, "Amazon (AWS)", AnonymizerKind.Cloud),
        new(16509, "Amazon (AWS)", AnonymizerKind.Cloud),
        new(31898, "Oracle Cloud", AnonymizerKind.Cloud),
        new(37963, "Hangzhou Alibaba Advertising (Alibaba Cloud)", AnonymizerKind.Cloud),
        new(45090, "Shenzhen Tencent Computer Systems (Tencent Cloud)", AnonymizerKind.Cloud),
        new(45102, "Alibaba (US) Technology (Alibaba Cloud)", AnonymizerKind.Cloud),
        new(132203, "Tencent Cloud", AnonymizerKind.Cloud),
        new(396982, "Google Cloud", AnonymizerKind.Cloud),

        new(8560, "IONOS", AnonymizerKind.Hosting),
        new(9009, "M247", AnonymizerKind.Hosting),
        new(12876, "Scaleway", AnonymizerKind.Hosting),
        new(14061, "DigitalOcean", AnonymizerKind.Hosting),
        new(16276, "OVH", AnonymizerKind.Hosting),
        new(20473, "The Constant Company (Vultr)", AnonymizerKind.Hosting),
        new(24940, "Hetzner Online", AnonymizerKind.Hosting),
        new(26496, "GoDaddy", AnonymizerKind.Hosting),
        new(28753, "Leaseweb Deutschland", AnonymizerKind.Hosting),
        new(30633, "Leaseweb USA", AnonymizerKind.Hosting),
        new(36352, "ColoCrossing", AnonymizerKind.Hosting),
        new(46606, "Unified Layer", AnonymizerKind.Hosting),
        new(51167, "Contabo", AnonymizerKind.Hosting),
        new(53667, "FranTech Solutions", AnonymizerKind.Hosting),
        new(60068, "Datacamp", AnonymizerKind.Hosting),
        new(60781, "Leaseweb Netherlands", AnonymizerKind.Hosting),
        new(63949, "Akamai Connected Cloud (Linode)", AnonymizerKind.Hosting),
        new(197540, "netcup", AnonymizerKind.Hosting),
        new(212238, "Datacamp", AnonymizerKind.Hosting),

        new(39351, "31173 Services (Mullvad VPN)", AnonymizerKind.Vpn),
        new(136787, "Tefincom (NordVPN)", AnonymizerKind.Vpn),
        new(207137, "PacketHub (NordVPN)", AnonymizerKind.Vpn),

        new(13335, "Cloudflare (WARP)", AnonymizerKind.Relay),
        new(36183, "Akamai (iCloud Private Relay)", AnonymizerKind.Relay),
        new(54113, "Fastly (iCloud Private Relay)", AnonymizerKind.Relay),
    ];

    /// <summary>The numbers of <see cref="All"/>.</summary>
    public static IReadOnlySet<long> Numbers { get; } = All.Select(static entry => entry.Asn).ToHashSet();
}
