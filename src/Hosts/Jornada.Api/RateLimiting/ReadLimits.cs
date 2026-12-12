using System.Threading.RateLimiting;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The limits of the policy <c>read</c> (07 §1.7: 600 per minute by user), from the section <c>RateLimiting:Read</c> of the configuration. A token bucket:
/// it holds up to <see cref="RequestsPerMinute"/> requests and gets one back every minute / <see cref="RequestsPerMinute"/>.
/// </summary>
/// <remarks>
/// SUPUESTO: 07 gives the policy no burst, so the bucket holds the whole minute: 600 requests in a row, and then one every 100 ms. "Mi equipo hoy" polls
/// every 30 seconds (UX-050), so a person with ten tabs open spends 20 a minute.
/// </remarks>
internal sealed class ReadLimits
{
    /// <summary>The section of the configuration.</summary>
    public const string Section = "RateLimiting:Read";

    /// <summary>How many reads a person makes in a minute (07 §1.7: 600).</summary>
    public int RequestsPerMinute { get; set; } = 600;

    /// <summary>Whether the limit makes a bucket: from one request a minute to 100,000 (one every 0.6 ms).</summary>
    public bool IsValid => RequestsPerMinute is >= 1 and <= 100_000;

    /// <summary>The token bucket of one person. No queue: a request over the limit is answered at once with its 429, never held.</summary>
    public TokenBucketRateLimiterOptions ToTokenBucket() => new()
    {
        TokenLimit = RequestsPerMinute,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = TimeSpan.FromMinutes(1) / RequestsPerMinute,
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}
