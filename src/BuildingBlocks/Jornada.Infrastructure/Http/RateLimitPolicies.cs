namespace Jornada.Infrastructure.Http;

/// <summary>
/// The rate limiting policies of 07 §1.7 by their name in the contract (<c>x-rate-limit-policy</c>). The host registers each policy with its partition and
/// its limits; an endpoint names the one that applies to it with <c>RequireRateLimiting</c>, and the contract declares it with its <c>429</c>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>The online punches (07 §1.7): by device, user or kiosk, 12 per minute with a burst of 6; priority 1, never degraded by other queues.</summary>
    public const string PunchOnline = "punch-online";
}
