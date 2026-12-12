using System.Net;
using System.Net.Sockets;
using Jornada.Modules.Platform.Contracts.Network;
using Jornada.Modules.Platform.Persistence;

namespace Jornada.Modules.Platform.Anonymizers;

/// <summary>
/// <see cref="IAnonymizerNetworks"/> over <c>plat.AnonymizerNetwork</c>, with the context of the scope: inside a command it reads over the connection and
/// the transaction of the command (the punch path), with one seek of the key (<see cref="AnonymizerNetworksReader.ContainsAsync"/>).
/// </summary>
/// <param name="context">The context of the <c>plat</c> schema.</param>
internal sealed class SqlAnonymizerNetworks(PlatformDbContext context) : IAnonymizerNetworks
{
    /// <inheritdoc />
    public async ValueTask<bool> IsAnonymizerAsync(IPAddress address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        var family = plain.AddressFamily == AddressFamily.InterNetwork ? AnonymizerFamilies.IPv4 : AnonymizerFamilies.IPv6;
        return await AnonymizerNetworksReader.ContainsAsync(context.Database, family, plain.GetAddressBytes(), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>The values of <c>plat.AnonymizerNetwork.Family</c>.</summary>
internal static class AnonymizerFamilies
{
    public const byte IPv4 = 4;

    public const byte IPv6 = 6;
}
