using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jornada.ServiceDefaults;

/// <summary>
/// SEC-031 in the hosts that answer browsers (Jornada.Api with the cookie of the BFF, Jornada.Identity with its pages): HSTS with preload, so a browser
/// that saw the host once never talks to it over HTTP again, and the session cookies (all <c>Secure</c>) never travel in clear. Only outside
/// Development: the development certificate of localhost must not stay pinned in the browser. TLS 1.2+ and HTTPS only are settings of the platform
/// (App Service, BLK-F0-008).
/// </summary>
public static class TransportSecurityExtensions
{
    /// <summary>One year, the minimum of the preload list.</summary>
    public static readonly TimeSpan HstsMaxAge = TimeSpan.FromDays(365);

    /// <summary>Registers the HSTS policy: one year, subdomains included, preload.</summary>
    public static IServiceCollection AddJornadaTransportSecurity(this IServiceCollection services) =>
        services.AddHsts(static options =>
        {
            options.Preload = true;
            options.IncludeSubDomains = true;
            options.MaxAge = HstsMaxAge;
        });

    /// <summary>
    /// Sends the HSTS header on every HTTPS answer outside Development, errors included. The HSTS middleware writes the header before the rest of the
    /// pipeline runs, and the exception handler clears the answer (headers too) before it writes a 500: the header goes back on when the answer starts.
    /// </summary>
    public static WebApplication UseJornadaTransportSecurity(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Environment.IsDevelopment())
        {
            return app;
        }

        app.UseHsts();
        app.Use(static (context, next) =>
        {
            // The value the HSTS middleware chose for this request (none for plain HTTP or an excluded host such as localhost).
            var hsts = context.Response.Headers.StrictTransportSecurity.ToString();
            if (hsts.Length > 0)
            {
                context.Response.OnStarting(static state =>
                {
                    var (response, value) = ((HttpResponse Response, string Value))state;
                    if (!response.Headers.ContainsKey("Strict-Transport-Security"))
                    {
                        response.Headers.StrictTransportSecurity = value;
                    }

                    return Task.CompletedTask;
                }, (context.Response, hsts));
            }

            return next(context);
        });
        return app;
    }
}
