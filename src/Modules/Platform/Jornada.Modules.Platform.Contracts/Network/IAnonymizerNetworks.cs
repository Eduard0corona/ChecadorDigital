using System.Net;

namespace Jornada.Modules.Platform.Contracts.Network;

/// <summary>
/// The local base of the networks of cloud, hosting, VPN and relay providers (05 §7.6, F12): whether an address belongs to one. It answers from
/// <c>plat.AnonymizerNetwork</c>, which a monthly job of the worker loads; a punch never calls anything outside (05 §7.6: "sin llamadas externas").
/// </summary>
public interface IAnonymizerNetworks
{
    /// <summary>
    /// Whether <paramref name="address"/> is in a network of the base; false while the base is empty. An IPv4 address mapped in IPv6 is its IPv4 address.
    /// </summary>
    /// <param name="address">The address of the client, as the trusted proxies gave it (SEC-020).</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    ValueTask<bool> IsAnonymizerAsync(IPAddress address, CancellationToken cancellationToken);
}
