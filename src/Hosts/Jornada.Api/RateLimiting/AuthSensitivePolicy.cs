using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Jornada.Infrastructure.Http;
using Jornada.ServiceDefaults;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The anonymous requests of the policy <c>auth-sensitive</c> of 07 §1.7 in this host, the public verification of <c>/verify</c> (BLK-F1-031 part 31e): a
/// token bucket for each address of a client, with the limits of <see cref="AuthSensitiveLimits"/>, and a 429 that says how long to wait
/// (<see cref="RateLimitResponse"/>). Every operation of the policy shares the bucket of its address, so the code, the folio and the manifest are guessed
/// against one quota.
/// </summary>
/// <remarks>
/// SUPUESTO: 07 §1.7 partitions <c>auth-sensitive</c> by IP and account. <c>/verify</c> has no account, and a partition by what is looked up (the code, the
/// folio or the hash, as the activation does with its code) would give each guess a quota of its own; so the partition is the address alone. A plant or an
/// office behind one address shares the quota (question 18 of the note of BLK-F1-031).
/// SUPUESTO: an IPv6 address counts by its /64, the prefix a provider gives one subscriber: otherwise a single client would change its address on every
/// request. An IPv4 address mapped in IPv6 is the IPv4 address. A request whose address the hops do not say (ADR-IMP-001) shares one bucket with the others
/// in that case.
/// SUPUESTO: every request that reaches an operation of the policy counts, also one the operation answers <c>NoMatch</c> or 400.
/// </remarks>
internal sealed class AuthSensitivePolicy(IOptions<AuthSensitiveLimits> options) : IRateLimiterPolicy<string>
{
    /// <summary>The bits of an IPv6 address that name the subscriber.</summary>
    public const int Ipv6SubscriberPrefixLength = 64;

    /// <summary>The partition of the requests whose address is unknown.</summary>
    public const string UnknownAddress = "unknown";

    private readonly AuthSensitiveLimits _limits = options.Value;

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => (context, _) =>
    {
        RateLimitResponse.Reject(context.HttpContext, context.Lease, RateLimitPolicies.AuthSensitive, _limits.Requests, _limits.Window);
        return ValueTask.CompletedTask;
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return RateLimitPartition.GetTokenBucketLimiter(PartitionOf(httpContext.Connection.RemoteIpAddress), _ => _limits.ToTokenBucket());
    }

    /// <summary>
    /// The partition of an address: the IPv4 address, the /64 of an IPv6 address, or <see cref="UnknownAddress"/>. The key lives only in the memory of the
    /// instance (05 §14.7); it is never logged.
    /// </summary>
    internal static string PartitionOf(IPAddress? address)
    {
        if (address is null)
        {
            return UnknownAddress;
        }

        var canonical = ForwardedRequest.Canonical(address);
        return canonical.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPNetwork(Subscriber(canonical), Ipv6SubscriberPrefixLength).ToString()
            : canonical.ToString();
    }

    // The first 64 bits of the address, the rest cleared (IPNetwork refuses a base address with bits after its prefix). The scope of a link-local address
    // goes too: it is not part of the address.
    private static IPAddress Subscriber(IPAddress address)
    {
        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[(Ipv6SubscriberPrefixLength / 8)..].Clear();
        return new IPAddress(bytes);
    }
}
