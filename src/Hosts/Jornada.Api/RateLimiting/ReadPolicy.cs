using System.Threading.RateLimiting;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The reads of the policy <c>read</c> of 07 §1.7: a token bucket for each person (the partition of <see cref="PunchOnlinePolicy.PartitionOf"/>: the tenant
/// and the subject of the session), with the limits of <see cref="ReadLimits"/>, and a 429 that says how long to wait (<see cref="RateLimitResponse"/>).
/// </summary>
/// <remarks>
/// SUPUESTO: every request that reaches an endpoint of the policy counts, also a 304 and one the handler refuses (400, 403, 404), as in <c>reports</c>.
/// SUPUESTO: only the endpoints that declare it count against it (<c>GET /team/today</c> is the first, BLK-F1-032 part 32c-2); the other reads of 07 join
/// it as they are touched, each with its test of the 429.
/// </remarks>
internal sealed class ReadPolicy(IOptions<ReadLimits> options) : IRateLimiterPolicy<string>
{
    private readonly ReadLimits _limits = options.Value;

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => (context, _) =>
    {
        RateLimitResponse.Reject(context.HttpContext, context.Lease, RateLimitPolicies.Read, _limits.RequestsPerMinute, TimeSpan.FromMinutes(1));
        return ValueTask.CompletedTask;
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // Without a person there is nothing to count: the reads require a session, and its 401 comes before (UseRateLimiter goes after the authorization).
        return PunchOnlinePolicy.PartitionOf(httpContext.User) is { } partition
            ? RateLimitPartition.GetTokenBucketLimiter(partition, _ => _limits.ToTokenBucket())
            : RateLimitPartition.GetNoLimiter(string.Empty);
    }
}
