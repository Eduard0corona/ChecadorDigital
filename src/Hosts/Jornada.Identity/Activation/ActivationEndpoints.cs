using Jornada.Identity.Security;
using Jornada.Infrastructure.Http;

namespace Jornada.Identity.Activation;

/// <summary>The body of <c>POST /api/activation/start</c>: what the person typed, or what the app read from the QR (<c>JACT1:{code}:{number}</c>).</summary>
/// <param name="Code">The activation code, with or without its dash, in any case.</param>
/// <param name="EmployeeNumber">The employee number.</param>
internal sealed record StartActivationRequest(string? Code, string? EmployeeNumber);

/// <summary>The answer of <c>POST /api/activation/start</c>.</summary>
/// <param name="ActivationId">
/// The activation ticket: with <paramref name="OtpChannel"/>, it goes to <c>verify-otp</c> with the password; without it, it already goes in
/// <c>login_hint=activation:{activationId}</c>.
/// </param>
/// <param name="OtpChannel">Where the one-time password went (<c>Sms</c> or <c>Email</c>); null when none was needed.</param>
/// <param name="OtpDestination">A hint of where it went (the end of the mobile, the start of the e-mail); null without a password.</param>
internal sealed record StartActivationResponse(string ActivationId, string? OtpChannel, string? OtpDestination);

/// <summary>The body of <c>POST /api/activation/verify-otp</c>.</summary>
/// <param name="ActivationId">The pending ticket of <c>start</c>.</param>
/// <param name="Otp">The six digits received.</param>
internal sealed record VerifyActivationOtpRequest(string? ActivationId, string? Otp);

/// <summary>The answer of <c>POST /api/activation/verify-otp</c>: the verified ticket, for <c>login_hint=activation:{activationId}</c>.</summary>
/// <param name="ActivationId">The verified ticket.</param>
internal sealed record VerifyActivationOtpResponse(string ActivationId);

/// <summary>
/// The JSON endpoints of the activation (07 API-Session, 05 §8.4; ADR-IMP-005): anonymous, limited per IP and code by <c>auth-sensitive</c> (07 §1.7;
/// <see cref="ActivationAttemptLimiter"/>) and never cached. A failure is always the same <c>422 ActivationCodeInvalid</c>, whatever was wrong (SEC-027: generic messages, no enumeration).
/// </summary>
internal static class ActivationEndpoints
{
    /// <summary>The policy <c>auth-sensitive</c> of 07 §1.7 for the activation: 10 requests per 15 minutes per IP and code, on each endpoint.</summary>
    public const string AttemptsPolicy = RateLimitPolicies.AuthSensitive;

    /// <summary>07 §1.7: 10 per 15 minutes.</summary>
    public const int PermitsPerWindow = 10;

    /// <summary>07 §1.7: the window of <c>auth-sensitive</c>.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    /// <summary>The prefix of the paths.</summary>
    public const string Prefix = "/api/activation";

    /// <summary>The code of the problem of every failure (07 §1.3).</summary>
    public const string InvalidCode = "ActivationCodeInvalid";

    /// <summary>The code of the problem of a spent quota (07 §1.3).</summary>
    public const string RateLimitedCode = "RateLimited";

    /// <summary>
    /// The flow and its quota. The quota is taken in the endpoint, once the body is read: its partition needs the code, which a rate-limiting policy,
    /// partitioned before the body, cannot see.
    /// </summary>
    public static IServiceCollection AddActivationEndpoints(this IServiceCollection services)
    {
        services.AddScoped<ActivationContactReader>();
        services.AddSingleton<ActivationTickets>();
        services.AddSingleton<ActivationAttemptLimiter>();
        services.AddScoped<ActivationFlow>();
        services.AddScoped<ActivationRedemptionReader>();
        services.AddScoped<ActivationAccounts>();
        return services;
    }

    public static IEndpointRouteBuilder MapJornadaActivationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Prefix);
        group.MapPost("/start", StartAsync);
        group.MapPost("/verify-otp", VerifyOtpAsync);
        return endpoints;
    }

    internal static async Task<IResult> StartAsync(HttpContext context, StartActivationRequest? request, ActivationFlow flow, ActivationAttemptLimiter limiter)
    {
        NoStore(context);
        if (!limiter.TryAcquire(context.Connection.RemoteIpAddress, "start", flow.StartAccount(request?.Code, request?.EmployeeNumber), out var wait))
        {
            return Limited(context, wait);
        }

        var started = await flow.StartAsync(request?.Code, request?.EmployeeNumber, context.RequestAborted).ConfigureAwait(false);
        return started is null
            ? Invalid()
            : Results.Ok(new StartActivationResponse(started.Ticket, started.OtpChannel?.ToString(), started.OtpDestination));
    }

    internal static async Task<IResult> VerifyOtpAsync(
        HttpContext context, VerifyActivationOtpRequest? request, ActivationFlow flow, ActivationTickets tickets, ActivationAttemptLimiter limiter)
    {
        NoStore(context);
        var account = tickets.Read(request?.ActivationId, verified: false)?.CodeId.ToString("N") ?? ActivationAttemptLimiter.Malformed;
        if (!limiter.TryAcquire(context.Connection.RemoteIpAddress, "verify-otp", account, out var wait))
        {
            return Limited(context, wait);
        }

        var verified = await flow.VerifyOtpAsync(request?.ActivationId, request?.Otp, context.RequestAborted).ConfigureAwait(false);
        return verified is null ? Invalid() : Results.Ok(new VerifyActivationOtpResponse(verified));
    }

    // The tickets are credentials for a few minutes: no cache keeps them.
    private static void NoStore(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";
    }

    // 07 §1.3 and §1.7: 429 RateLimited with Retry-After.
    private static IResult Limited(HttpContext context, int retryAfterSeconds)
    {
        context.Response.Headers.RetryAfter = ActivationAttemptLimiter.RetryAfter(retryAfterSeconds);
        return Results.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Demasiados intentos",
            detail: "Espera unos minutos y vuelve a intentarlo.",
            type: "https://errors.jornada.mx/" + RateLimitedCode,
            extensions: new Dictionary<string, object?> { ["code"] = RateLimitedCode });
    }

    private static IResult Invalid() => Results.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity,
        title: "El código de activación no es válido",
        detail: "Revisa el código y tu número de empleado. Si venció o ya lo usaste, pide otro a Recursos Humanos.",
        type: "https://errors.jornada.mx/" + InvalidCode,
        extensions: new Dictionary<string, object?> { ["code"] = InvalidCode });
}
