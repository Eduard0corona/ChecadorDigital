using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;

namespace Jornada.Identity.Activation;

/// <summary>
/// The quota <c>auth-sensitive</c> of 07 §1.7 for the activation: 10 requests per 15 minutes per <b>IP and account</b>. Before the account exists, the
/// account is the code being activated: the HMAC of the code and its number in <c>start</c>, the code of the ticket in <c>verify-otp</c>. A plant behind
/// one address (NAT, CGNAT) activates its workers side by side, and nobody at that address can spend the quota of another worker's code; the WAF limits
/// per address before (SEC-055), and the attempts of each code are counted on its row (SEC-027).
/// </summary>
/// <remarks>
/// The partition key never holds a code in the clear (the HMAC is keyed with the pepper) and is never logged. What does not parse as a code or a ticket
/// shares one partition per address. The counters live in memory per instance, as 05 §14.7 allows in the MVP.
/// </remarks>
internal sealed class ActivationAttemptLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(static key => RateLimitPartition.GetFixedWindowLimiter(
        key,
        static _ => new FixedWindowRateLimiterOptions { PermitLimit = ActivationEndpoints.PermitsPerWindow, Window = ActivationEndpoints.Window, QueueLimit = 0 }));

    /// <summary>The account of what cannot be a code or a ticket.</summary>
    public const string Malformed = "malformed";

    /// <summary>Takes one request of the address for the account; when the quota is spent, the seconds to wait (at least 1).</summary>
    public bool TryAcquire(IPAddress? address, string route, string account, out int retryAfterSeconds)
    {
        ArgumentException.ThrowIfNullOrEmpty(route);
        ArgumentException.ThrowIfNullOrEmpty(account);
        var key = string.Join('|', address?.ToString() ?? "unknown", route, account);
        using var lease = _limiter.AttemptAcquire(key);
        retryAfterSeconds = 0;
        if (lease.IsAcquired)
        {
            return true;
        }

        retryAfterSeconds = lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
            ? Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds))
            : (int)ActivationEndpoints.Window.TotalSeconds;
        return false;
    }

    /// <summary>The value of <c>Retry-After</c>.</summary>
    public static string RetryAfter(int seconds) => seconds.ToString(CultureInfo.InvariantCulture);

    public void Dispose() => _limiter.Dispose();
}
