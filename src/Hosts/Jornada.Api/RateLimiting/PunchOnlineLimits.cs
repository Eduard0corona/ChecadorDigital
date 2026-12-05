using System.Threading.RateLimiting;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The limits of the policy <c>punch-online</c> (07 §1.7: 12 per minute with a burst of 6), from the section <c>RateLimiting:PunchOnline</c> of the
/// configuration. A token bucket: it holds up to <see cref="Burst"/> punches and gets one back every minute / <see cref="PermitsPerMinute"/>.
/// </summary>
internal sealed class PunchOnlineLimits
{
    /// <summary>The section of the configuration.</summary>
    public const string Section = "RateLimiting:PunchOnline";

    /// <summary>The sustained rate: the bucket gets one punch back every minute divided by this number (07 §1.7: 12, one every 5 seconds).</summary>
    public int PermitsPerMinute { get; set; } = 12;

    /// <summary>How many punches the bucket holds, so how many go in a row before the rate applies (07 §1.7: 6).</summary>
    public int Burst { get; set; } = 6;

    /// <summary>Whether the limits make a bucket: at least one punch a minute and at most one per millisecond, and a burst of at least one.</summary>
    public bool IsValid => PermitsPerMinute is >= 1 and <= 60_000 && Burst is >= 1 and <= 10_000;

    /// <summary>The token bucket of one partition. No queue: a punch over the limit is answered at once with its 429, never held.</summary>
    public TokenBucketRateLimiterOptions ToTokenBucket() => new()
    {
        TokenLimit = Burst,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = TimeSpan.FromMinutes(1) / PermitsPerMinute,
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}
