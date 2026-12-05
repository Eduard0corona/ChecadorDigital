using System.Globalization;
using System.Threading.RateLimiting;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The headers of a 429 (07 §1.7): <c>Retry-After</c> in whole seconds, and <c>RateLimit-Policy</c> and <c>RateLimit</c> of the IETF draft
/// (<c>draft-ietf-httpapi-ratelimit-headers</c>). The body is written by the status code pages of the host, as the Problem Details <c>RateLimited</c> of
/// 07 §1.3.
/// </summary>
/// <remarks>
/// SUPUESTO: the two headers follow the latest draft, as structured fields: <c>RateLimit-Policy: "punch-online";q=12;w=60</c> (the quota of the window,
/// in seconds) and <c>RateLimit: "punch-online";r=0;t=5</c> (none left, and the seconds until there is one). The draft is not an RFC yet, so its format
/// can change.
/// SUPUESTO: they go only on the 429. 07 §1.7 names them with the 429 and does not say whether they also go on the responses that pass; the draft allows
/// them on any response (MINOR of #161).
/// </remarks>
internal static class RateLimitResponse
{
    public const string PolicyHeader = "RateLimit-Policy";

    public const string LimitHeader = "RateLimit";

    /// <summary>Writes the headers of a 429 of <paramref name="policy"/>, whose quota is <paramref name="quota"/> per <paramref name="window"/>.</summary>
    public static void Reject(HttpContext context, RateLimitLease lease, string policy, int quota, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentException.ThrowIfNullOrWhiteSpace(policy);

        // The limiter says when the next permit comes; without that, one permit of the window. Never less than one second (07: minimum 1).
        var wait = lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : window / quota;
        var seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
        var headers = context.Response.Headers;
        headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        headers[PolicyHeader] = string.Create(CultureInfo.InvariantCulture, $"\"{policy}\";q={quota};w={(int)window.TotalSeconds}");
        headers[LimitHeader] = string.Create(CultureInfo.InvariantCulture, $"\"{policy}\";r=0;t={seconds}");
    }
}
