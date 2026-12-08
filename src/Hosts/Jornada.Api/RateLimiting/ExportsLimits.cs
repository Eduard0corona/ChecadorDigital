using System.Threading.RateLimiting;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The limits of the requests of the policy <c>exports</c> (07 §1.7: 20 an hour by tenant), from the section <c>RateLimiting:Exports</c> of the configuration.
/// A token bucket: it holds up to <see cref="RequestsPerHour"/> requests and gets one back every hour / <see cref="RequestsPerHour"/>. The other limit of
/// the policy (at most 3 in progress) is counted by the handler of each request, with the database (Reporting, BLK-F1-029 part 29e-3).
/// </summary>
/// <remarks>
/// SUPUESTO: 07 gives the policy no burst, so the bucket holds the whole hour: 20 requests in a row, and then one every 3 minutes.
/// </remarks>
internal sealed class ExportsLimits
{
    /// <summary>The section of the configuration (the same one where Reporting reads the exports in progress).</summary>
    public const string Section = "RateLimiting:Exports";

    /// <summary>How many requests of exports a tenant makes in an hour (07 §1.7: 20).</summary>
    public int RequestsPerHour { get; set; } = 20;

    /// <summary>Whether the limit makes a bucket: from one request an hour to 100,000 (one every 36 ms).</summary>
    public bool IsValid => RequestsPerHour is >= 1 and <= 100_000;

    /// <summary>The token bucket of one tenant. No queue: a request over the limit is answered at once with its 429, never held.</summary>
    public TokenBucketRateLimiterOptions ToTokenBucket() => new()
    {
        TokenLimit = RequestsPerHour,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = TimeSpan.FromHours(1) / RequestsPerHour,
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}
