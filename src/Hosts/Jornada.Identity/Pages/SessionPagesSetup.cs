using System.Globalization;
using System.Threading.RateLimiting;
using Jornada.Identity.Oidc;
using Jornada.Identity.Security;
using Jornada.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Jornada.Identity.Pages;

/// <summary>
/// The pages of the session (Razor Pages es-MX, UX-130): sign-in, second factor and choice of tenant, with the protections of the account (SEC-027: a limit
/// per IP on top of the lockout of the account, generic messages), the check of breached passwords (SEC-023) and the headers of a page that takes
/// credentials (no framing, no referrer, HSTS outside Development: SEC-031).
/// </summary>
internal static class SessionPagesSetup
{
    /// <summary>
    /// SEC-027: sign-in and second-factor attempts per IP and minute. Above it, 429 until the minute ends; the account is locked by Identity after
    /// <see cref="FailedAttemptsBeforeLockout"/> failures anyway. SUPUESTO: the token endpoint is not limited per IP (the refreshes of a carrier NAT share one).
    /// </summary>
    public const int AttemptsPerIpAndMinute = 20;

    /// <summary>SEC-027: failures (password or code) before the account is locked.</summary>
    public const int FailedAttemptsBeforeLockout = 5;

    /// <summary>SEC-027: how long the account stays locked.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddJornadaSessionPages(this IServiceCollection services, IHostEnvironment environment)
    {
        services.AddRazorPages();
        services.Configure<IdentityOptions>(options =>
        {
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = FailedAttemptsBeforeLockout;
            options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;
        });

        // The cookie of a pending second factor (between the password and the code): the same protections as the session.
        services.Configure<CookieAuthenticationOptions>(IdentityConstants.TwoFactorUserIdScheme, cookie =>
        {
            cookie.Cookie.Name = "__Host-jornada-2fa";
            cookie.Cookie.Path = "/";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.Cookie.SameSite = SameSiteMode.Strict;

            // Long enough to install an authenticator app and enrol it (SEC-024); the password must be typed again after it.
            cookie.ExpireTimeSpan = TimeSpan.FromMinutes(15);
        });

        services.AddSingleton<IBreachedPasswords>(provider => LocalBreachedPasswords.FromConfiguration(provider.GetRequiredService<IConfiguration>(), environment));
        services.AddScoped<IPasswordValidator<JornadaUser>, BreachedPasswordValidator>();
        services.AddScoped<IUserValidator<JornadaUser>, UniqueEmailValidator>();
        services.AddSingleton<ITenantDirectory, UnnamedTenantDirectory>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // One partition per form and IP: 20 failed codes after a right password get the 429 of SEC-027, whatever the sign-in attempts were.
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context => IsAttempt(context.Request)
                ? RateLimitPartition.GetFixedWindowLimiter(
                    context.Request.Path.Value!.ToUpperInvariant() + "|" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
                    static _ => new FixedWindowRateLimiterOptions { PermitLimit = AttemptsPerIpAndMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
                : RateLimitPartition.GetNoLimiter(string.Empty));
        });

        // SEC-031: HSTS with preload (only outside Development; the platform answers HTTPS only).
        services.AddHsts(options =>
        {
            options.Preload = true;
            options.IncludeSubDomains = true;
            options.MaxAge = TimeSpan.FromDays(365);
        });
        return services;
    }

    public static WebApplication UseJornadaSessionPages(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.Use(static (context, next) =>
        {
            // A page that takes credentials is never framed (clickjacking) and never leaks the authorization request in a Referer.
            var headers = context.Response.Headers;
            headers.ContentSecurityPolicy = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'";
            headers.XFrameOptions = "DENY";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            return next(context);
        });
        app.UseRateLimiter();
        return app;
    }

    public static WebApplication MapJornadaSessionPages(this WebApplication app)
    {
        app.MapStaticAssets();
        app.MapRazorPages();
        return app;
    }

    // The attempts that test a credential: the sign-in and second-factor forms.
    private static bool IsAttempt(HttpRequest request) =>
        HttpMethods.IsPost(request.Method)
        && (request.Path.Equals(SessionPaths.Login, StringComparison.OrdinalIgnoreCase)
            || request.Path.Equals(SessionPaths.LoginWith2fa, StringComparison.OrdinalIgnoreCase)
            || request.Path.Equals(SessionPaths.LoginWithRecoveryCode, StringComparison.OrdinalIgnoreCase)
            || request.Path.Equals(SessionPaths.EnrollAuthenticator, StringComparison.OrdinalIgnoreCase));

    /// <summary>The tenant chosen on the selection page, back on the authorization request (<c>tenant_hint</c>).</summary>
    public static string WithTenantHint(string authorizationRequest, Guid tenant) =>
        Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(
            authorizationRequest, JornadaOidc.TenantHintParameter, tenant.ToString("D", CultureInfo.InvariantCulture));
}
