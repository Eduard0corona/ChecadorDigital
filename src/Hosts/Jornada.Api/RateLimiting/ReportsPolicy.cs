using System.Threading.RateLimiting;
using Jornada.Infrastructure.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The reads of the policy <c>reports</c> of 07 §1.7: a token bucket for each tenant (the partition of <see cref="ExportsPolicy.PartitionOf"/>), with the
/// limits of <see cref="ReportsLimits"/>, and a 429 that says how long to wait (<see cref="RateLimitResponse"/>).
/// </summary>
/// <remarks>
/// SUPUESTO: every request that reaches an endpoint of the policy counts, also a 304 and one the handler refuses (400, 403, 404): 07 counts requests, and
/// the limiter runs before the endpoint. SUPUESTO: the larger limits of a plan (07 §1.7: <c>plat.Plan.LimitsJson</c>) arrive with the plans.
/// </remarks>
internal sealed class ReportsPolicy(IOptions<ReportsLimits> options) : IRateLimiterPolicy<string>
{
    private readonly ReportsLimits _limits = options.Value;

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => (context, _) =>
    {
        RateLimitResponse.Reject(context.HttpContext, context.Lease, RateLimitPolicies.Reports, _limits.RequestsPerMinute, TimeSpan.FromMinutes(1));
        return ValueTask.CompletedTask;
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // Without a tenant there is nothing to count: the boards are of a tenant, and the authorization answers before (UseRateLimiter goes after it).
        return ExportsPolicy.PartitionOf(httpContext.User) is { } partition
            ? RateLimitPartition.GetTokenBucketLimiter(partition, _ => _limits.ToTokenBucket())
            : RateLimitPartition.GetNoLimiter(string.Empty);
    }
}
