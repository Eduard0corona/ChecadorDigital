using System.Threading.RateLimiting;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The limits of the policy <c>reports</c> (07 §1.7: 120 per minute by tenant), from the section <c>RateLimiting:Reports</c> of the configuration. A token
/// bucket: it holds up to <see cref="RequestsPerMinute"/> requests and gets one back every minute / <see cref="RequestsPerMinute"/>.
/// </summary>
/// <remarks>
/// SUPUESTO: 07 gives the policy no burst, so the bucket holds the whole minute: 120 requests in a row, and then one every half second. The board of the
/// day polls every 30 seconds (RF-REP-001), so a tenant with 60 boards open spends half of it.
/// </remarks>
internal sealed class ReportsLimits
{
    /// <summary>The section of the configuration.</summary>
    public const string Section = "RateLimiting:Reports";

    /// <summary>How many reads of boards and reports a tenant makes in a minute (07 §1.7: 120).</summary>
    public int RequestsPerMinute { get; set; } = 120;

    /// <summary>Whether the limit makes a bucket: from one request a minute to 100,000 (one every 0.6 ms).</summary>
    public bool IsValid => RequestsPerMinute is >= 1 and <= 100_000;

    /// <summary>The token bucket of one tenant. No queue: a request over the limit is answered at once with its 429, never held.</summary>
    public TokenBucketRateLimiterOptions ToTokenBucket() => new()
    {
        TokenLimit = RequestsPerMinute,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = TimeSpan.FromMinutes(1) / RequestsPerMinute,
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}
