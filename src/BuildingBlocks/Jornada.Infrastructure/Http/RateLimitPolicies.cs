namespace Jornada.Infrastructure.Http;

/// <summary>
/// The rate limiting policies of 07 §1.7 by their name in the contract (<c>x-rate-limit-policy</c>). The host registers each policy with its partition and
/// its limits; an endpoint names the one that applies to it with <c>RequireRateLimiting</c>, and the contract declares it with its <c>429</c>.
/// </summary>
public static class RateLimitPolicies
{
    /// <summary>The online punches (07 §1.7): by device, user or kiosk, 12 per minute with a burst of 6; priority 1, never degraded by other queues.</summary>
    public const string PunchOnline = "punch-online";

    /// <summary>
    /// The requests of exports (07 §1.7): by tenant, 20 an hour and at most 3 in progress; priority 5. The host counts the requests (a token bucket); the
    /// handler of each request counts the exports in progress, which only the database knows (BLK-F1-029 part 29e-3).
    /// </summary>
    public const string Exports = "exports";

    /// <summary>
    /// The uploads of the imports (07 §1.7, D57): at most 4 streaming at once in each instance of the API, counted by the host (a concurrency limiter);
    /// the limits of each tenant (10 an hour, 2 at once) are counted in SQL by the reservation of each upload (BLK-F1-009 part 9f-2a); priority 5.
    /// </summary>
    public const string Imports = "imports";

    /// <summary>
    /// The reads of the boards and reports (07 §1.7): by tenant, 120 per minute; priority 4. The board of the day (<c>GET /dashboards/today</c>, BLK-F1-032
    /// part 32c-1) is the first; the reports of 04 join it.
    /// </summary>
    public const string Reports = "reports";

    /// <summary>
    /// The reads of a person (07 §1.7): by user, 600 per minute; priority 3. "Mi equipo hoy" (<c>GET /team/today</c>, BLK-F1-032 part 32c-2) is the first;
    /// the other reads of 07 join it as they are touched.
    /// </summary>
    public const string Read = "read";

    /// <summary>
    /// The sensitive anonymous operations (07 §1.7: by IP and account, 10 per 15 minutes; OTP, activation, pairing and <c>/verify</c>). Jornada.Identity
    /// counts its activation per IP and code itself (ActivationAttemptLimiter); the API counts the public verification of <c>/verify</c> (BLK-F1-031 part
    /// 31e) per address, since it has no account.
    /// </summary>
    public const string AuthSensitive = "auth-sensitive";
}
