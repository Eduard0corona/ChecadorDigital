using System.Security.Claims;
using System.Threading.RateLimiting;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The requests of the policy <c>exports</c> of 07 §1.7: a token bucket for each tenant, with the limits of <see cref="ExportsLimits"/>, and a 429 that
/// says how long to wait (<see cref="RateLimitResponse"/>). The exports in progress (at most 3) are counted by the handler of the request.
/// </summary>
/// <remarks>
/// SUPUESTO: every request that reaches an endpoint of the policy counts, also one the handler refuses afterwards (400, 403, 404, 422) and the replay of
/// an <c>Idempotency-Key</c>: 07 counts requests, and the limiter runs before the endpoint and before the idempotency (a 429 is never stored as the
/// answer of a key).
/// SUPUESTO: the larger limits of a plan (07 §1.7: <c>plat.Plan.LimitsJson</c>) arrive with the plans; until then every tenant has the limits of the host.
/// </remarks>
internal sealed class ExportsPolicy(IOptions<ExportsLimits> options) : IRateLimiterPolicy<string>
{
    private readonly ExportsLimits _limits = options.Value;

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => (context, _) =>
    {
        RateLimitResponse.Reject(context.HttpContext, context.Lease, RateLimitPolicies.Exports, _limits.RequestsPerHour, TimeSpan.FromHours(1));
        return ValueTask.CompletedTask;
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // Without a tenant there is nothing to count: the exports are of a tenant, and the authorization answers before (UseRateLimiter goes after it).
        return PartitionOf(httpContext.User) is { } partition
            ? RateLimitPartition.GetTokenBucketLimiter(partition, _ => _limits.ToTokenBucket())
            : RateLimitPartition.GetNoLimiter(string.Empty);
    }

    /// <summary>
    /// The partition of a tenant: the tenant of the session (<c>tenant_id</c>), or <c>null</c> without a session or without a tenant. The key lives only in
    /// the memory of the instance (05 §14.7); it is never logged.
    /// </summary>
    internal static string? PartitionOf(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Identity?.IsAuthenticated == true && user.FindFirst(JornadaOidc.TenantIdClaim)?.Value is { Length: > 0 } tenant ? tenant : null;
    }
}
