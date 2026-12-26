using System.Globalization;
using System.Threading.RateLimiting;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The limit of each instance of the policy <c>imports</c> (07 §1.7): one concurrency limiter for the whole instance, held while the upload streams, with
/// the limits of <see cref="ImportsLimits"/>. The limits of each tenant are counted by the reservation of the upload, in SQL (Organization).
/// </summary>
/// <remarks>
/// SUPUESTO: its 429 carries <c>Retry-After</c> (<see cref="ImportsLimits.RetryAfterSeconds"/>) and <c>RateLimit-Policy</c> with the permits at once and no
/// window (<c>"imports";q=4</c>): the draft of the headers names a quota by window, and a concurrency limit has none.
/// </remarks>
internal sealed class ImportsPolicy(IOptions<ImportsLimits> options) : IRateLimiterPolicy<string>
{
    // One partition for the instance: the limit protects its memory, whoever uploads.
    private const string Instance = "instance";

    private readonly ImportsLimits _limits = options.Value;

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => (context, _) =>
    {
        var headers = context.HttpContext.Response.Headers;
        var seconds = _limits.RetryAfterSeconds.ToString(CultureInfo.InvariantCulture);
        headers.RetryAfter = seconds;
        headers[RateLimitResponse.PolicyHeader] = string.Create(CultureInfo.InvariantCulture, $"\"{RateLimitPolicies.Imports}\";q={_limits.UploadsPerInstance}");
        headers[RateLimitResponse.LimitHeader] = string.Create(CultureInfo.InvariantCulture, $"\"{RateLimitPolicies.Imports}\";r=0;t={seconds}");
        return ValueTask.CompletedTask;
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // Without a tenant there is nothing to upload: the authorization answered before (UseRateLimiter goes after it).
        return ExportsPolicy.PartitionOf(httpContext.User) is not null
            ? RateLimitPartition.GetConcurrencyLimiter(Instance, _ => _limits.ToConcurrency())
            : RateLimitPartition.GetNoLimiter(string.Empty);
    }
}
