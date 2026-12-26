using Jornada.Infrastructure.Http;

namespace Jornada.Api.RateLimiting;

/// <summary>
/// The rate limiting of the API (07 §1.7): <c>Microsoft.AspNetCore.RateLimiting</c> with partitioned token buckets, counted in the memory of each instance
/// in the MVP (05 §14.7). A rejected request is a 429 <c>RateLimited</c> with <c>Retry-After</c>. Each endpoint names its policy
/// (<see cref="RateLimitPolicies"/>); an endpoint without one is not limited here (the WAF limits by IP before, SEC-055).
/// </summary>
public static class RateLimitingSetup
{
    /// <summary>
    /// Registers the policies of 07 §1.7 that exist: <c>punch-online</c> (BLK-F1-006 part 6g-2), <c>exports</c> (BLK-F1-029 part 29e-3), <c>reports</c>
    /// (BLK-F1-032 part 32c-1), <c>read</c> (part 32c-2), <c>auth-sensitive</c> (the public verification of <c>/verify</c>, BLK-F1-031 part 31e) and the limit
    /// of each instance of <c>imports</c> (BLK-F1-009 part 9f-2a).
    /// </summary>
    public static IServiceCollection AddJornadaRateLimiting(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Wrong limits fail the start of the host, not the first punch.
        services.AddOptions<PunchOnlineLimits>()
            .BindConfiguration(PunchOnlineLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:PunchOnline: PermitsPerMinute va de 1 a 60000 y Burst de 1 a 10000.")
            .ValidateOnStart();
        services.AddOptions<ExportsLimits>()
            .BindConfiguration(ExportsLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:Exports: RequestsPerHour va de 1 a 100000.")
            .ValidateOnStart();
        services.AddOptions<ReportsLimits>()
            .BindConfiguration(ReportsLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:Reports: RequestsPerMinute va de 1 a 100000.")
            .ValidateOnStart();
        services.AddOptions<ReadLimits>()
            .BindConfiguration(ReadLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:Read: RequestsPerMinute va de 1 a 100000.")
            .ValidateOnStart();
        services.AddOptions<ImportsLimits>()
            .BindConfiguration(ImportsLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:Imports: UploadsPerInstance va de 1 a 1000 y RetryAfterSeconds de 1 a 3600.")
            .ValidateOnStart();
        services.AddOptions<AuthSensitiveLimits>()
            .BindConfiguration(AuthSensitiveLimits.Section)
            .Validate(static limits => limits.IsValid, "RateLimiting:AuthSensitive: Requests va de 1 a 100000 y WindowMinutes de 1 a 1440.")
            .ValidateOnStart();
        services.AddRateLimiter(static options =>
        {
            // The body of the 429 is the Problem Details RateLimited of the status code pages (07 §1.3); each policy writes its headers.
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy<string, PunchOnlinePolicy>(RateLimitPolicies.PunchOnline);
            options.AddPolicy<string, ExportsPolicy>(RateLimitPolicies.Exports);
            options.AddPolicy<string, ReportsPolicy>(RateLimitPolicies.Reports);
            options.AddPolicy<string, ReadPolicy>(RateLimitPolicies.Read);
            options.AddPolicy<string, AuthSensitivePolicy>(RateLimitPolicies.AuthSensitive);
            options.AddPolicy<string, ImportsPolicy>(RateLimitPolicies.Imports);
        });
        return services;
    }

    /// <summary>
    /// Counts the requests of the endpoints that name a policy. It goes after the authorization, so the partition is the person of the session and a
    /// request without one gets its 401 without spending anything. The anonymous operations of <c>auth-sensitive</c> count by the address of the client,
    /// which <c>UseJornadaForwardedRequest</c> resolved before.
    /// </summary>
    public static IApplicationBuilder UseJornadaRateLimiting(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.UseRateLimiter();
    }
}
