using System.Threading.RateLimiting;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The limits of the policy <c>auth-sensitive</c> in this host (07 §1.7: 10 per 15 minutes), from the section <c>RateLimiting:AuthSensitive</c> of the
/// configuration. A token bucket: it holds up to <see cref="Requests"/> requests and gets one back every <see cref="WindowMinutes"/> / <see cref="Requests"/>.
/// </summary>
/// <remarks>
/// SUPUESTO: a token bucket, as the other policies of 07 §1.7 in this host ("token bucket particionado"), with no burst beyond the window: 10 requests in a
/// row, and then one every 90 seconds. Jornada.Identity counts its activation with a fixed window of its own. The value in production and the rule of the
/// WAF for <c>verify.</c> are decisions of the owner (BLK-F1-031, plan entry 31e).
/// </remarks>
internal sealed class AuthSensitiveLimits
{
    /// <summary>The section of the configuration.</summary>
    public const string Section = "RateLimiting:AuthSensitive";

    /// <summary>How many requests an address makes in the window (07 §1.7: 10).</summary>
    public int Requests { get; set; } = 10;

    /// <summary>The window, in minutes (07 §1.7: 15).</summary>
    public int WindowMinutes { get; set; } = 15;

    /// <summary>The window.</summary>
    public TimeSpan Window => TimeSpan.FromMinutes(WindowMinutes);

    /// <summary>Whether the limits make a bucket: from 1 to 100,000 requests, in a window of 1 minute to a day.</summary>
    public bool IsValid => Requests is >= 1 and <= 100_000 && WindowMinutes is >= 1 and <= 1_440;

    /// <summary>The token bucket of one address. No queue: a request over the limit is answered at once with its 429, never held.</summary>
    public TokenBucketRateLimiterOptions ToTokenBucket() => new()
    {
        TokenLimit = Requests,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = Window / Requests,
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}
