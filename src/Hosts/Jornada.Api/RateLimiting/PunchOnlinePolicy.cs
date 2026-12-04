using System.Security.Claims;
using System.Threading.RateLimiting;
using Jornada.Infrastructure.Http;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The policy <c>punch-online</c> of 07 §1.7: a token bucket for each person in each tenant, with the limits of <see cref="PunchOnlineLimits"/>, and a 429
/// that says how long to wait (<see cref="RateLimitResponse"/>).
/// </summary>
/// <remarks>
/// SUPUESTO: 07 §1.7 partitions by device, user or kiosk. The online punch is only of the web today, so the partition is the person of the session in the
/// tenant of the session. The device and the kiosk get their partition when they get their credentials (BLK-F1-011 and the kiosk block).
/// SUPUESTO: the priority 1 of 07 §1.7 comes from the partitions themselves. No limiter is shared with another policy and there is no global limiter, so
/// no other queue can use up the quota of a punch.
/// </remarks>
internal sealed class PunchOnlinePolicy(IOptions<PunchOnlineLimits> options) : IRateLimiterPolicy<string>
{
    private readonly PunchOnlineLimits _limits = options.Value;

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => (context, _) =>
    {
        RateLimitResponse.Reject(context.HttpContext, context.Lease, RateLimitPolicies.PunchOnline, _limits.PermitsPerMinute, TimeSpan.FromMinutes(1));
        return ValueTask.CompletedTask;
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        // Without a person there is nothing to count: the operation requires a session, and its 401 comes before (UseRateLimiter goes after the
        // authorization).
        return PartitionOf(httpContext.User) is { } partition
            ? RateLimitPartition.GetTokenBucketLimiter(partition, _ => _limits.ToTokenBucket())
            : RateLimitPartition.GetNoLimiter(string.Empty);
    }

    /// <summary>
    /// The partition of a person: the tenant and the subject of the session (<c>tenant_id</c> and <c>sub</c>), or <c>null</c> without a person. A session
    /// without a tenant (the platform) has its own partition. The key lives only in the memory of the instance (05 §14.7); it is never logged.
    /// </summary>
    internal static string? PartitionOf(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Identity?.IsAuthenticated != true || user.FindFirst(JornadaOidc.SubjectClaim)?.Value is not { Length: > 0 } subject)
        {
            return null;
        }

        return (user.FindFirst(JornadaOidc.TenantIdClaim)?.Value ?? "-") + "|" + subject;
    }
}
