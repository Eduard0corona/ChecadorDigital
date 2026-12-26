using System.Threading.RateLimiting;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The limit of each instance of the policy <c>imports</c> (07 §1.7, D57: at most 4 uploads streaming at once in each instance of the API, which protects
/// its memory), from the section <c>RateLimiting:Imports</c> of the configuration. The limits of each tenant (10 an hour and 2 at once) live in the same
/// section and are counted in SQL by Organization (BLK-F1-009 part 9f-2a), so they hold across instances.
/// </summary>
internal sealed class ImportsLimits
{
    /// <summary>The section of the configuration (the same one where Organization reads the limits of each tenant).</summary>
    public const string Section = "RateLimiting:Imports";

    /// <summary>How many uploads stream at once in one instance (07 §1.7: 4).</summary>
    public int UploadsPerInstance { get; set; } = 4;

    /// <summary>
    /// The <c>Retry-After</c> of its 429, in seconds. <c>SUPUESTO</c>: a concurrency limiter does not know when a permit comes back; 07 gives no value, and
    /// an upload of 20 MB takes about that long.
    /// </summary>
    public int RetryAfterSeconds { get; set; } = 30;

    /// <summary>Whether the limits make sense: from 1 to 1,000 uploads at once, and a wait of 1 second to an hour.</summary>
    public bool IsValid => UploadsPerInstance is >= 1 and <= 1_000 && RetryAfterSeconds is >= 1 and <= 3_600;

    /// <summary>The limiter of the instance. No queue: an upload over the limit is answered at once with its 429, never held with its body open.</summary>
    public ConcurrencyLimiterOptions ToConcurrency() => new() { PermitLimit = UploadsPerInstance, QueueLimit = 0 };
}
