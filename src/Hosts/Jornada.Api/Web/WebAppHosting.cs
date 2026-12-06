using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Jornada.Api.Web;

/// <summary>
/// The web app (<c>apps/web</c>, BLK-F0-010) served by this host from <c>wwwroot</c>, on the same origin as the API and the BFF (05 §15.1), and the
/// security headers of every answer of the host (SEC-044, 05 §15.2): a strict CSP without <c>unsafe-inline</c>, never framed, no MIME sniffing, no
/// Referer. The build of the web writes <c>wwwroot</c> (<c>pnpm --filter @jornada/web build</c>); without it the host serves the API alone.
/// </summary>
internal static class WebAppHosting
{
    /// <summary>
    /// Everything from this origin only: no inline script or style (React sets styles through the DOM, which CSP does not govern), no framing, no
    /// <c>&lt;base&gt;</c>, no plugins, and forms post here only. <c>data:</c> images for the icons the CSS inlines. Workers from this origin only, never
    /// from <c>blob:</c>: the map runs the worker of MapLibre as a file of the build, and its tiles, glyphs and icons come from the API (ADR-022 §3,
    /// BLK-F1-010 part 10f-2).
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; manifest-src 'self'; "
        + "worker-src 'self'; frame-ancestors 'none'; base-uri 'none'; object-src 'none'; form-action 'self'";

    /// <summary>The cache of the assets of the build: their names carry the hash of their content, so they never change.</summary>
    public const string ImmutableCache = "public, max-age=31536000, immutable";

    /// <summary>The cache of <c>index.html</c> and the other files without a hash: always revalidated, so a new build is seen at once.</summary>
    public const string RevalidateCache = "no-cache";

    /// <summary>
    /// The routes of the app: no file name (a path with an extension is a file, which the static files serve or answer 404; routing picks the endpoint
    /// before them, and they serve nothing once an endpoint is chosen), and never the API, its document or the probes, so a route of the API that does
    /// not exist is a 404 in Problem Details, never the page of the app.
    /// </summary>
    private const string FallbackPattern = "{*path:nonfile:regex(^(?!api/|openapi/|health$|alive$).*$)}";

    /// <summary>Registers the options of the web app (where its files are: the web root of the host by default).</summary>
    public static IServiceCollection AddJornadaWebApp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddOptions<WebAppOptions>();
        return services;
    }

    /// <summary>
    /// Sends the security headers on every answer, errors included: the exception handler clears the answer before it writes a 500, so they are
    /// written when the answer starts.
    /// </summary>
    public static WebApplication UseJornadaSecurityHeaders(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.Use(static (context, next) =>
        {
            context.Response.OnStarting(static state =>
            {
                var headers = ((HttpResponse)state).Headers;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                return Task.CompletedTask;
            }, context.Response);
            return next(context);
        });
        return app;
    }

    /// <summary>
    /// The files of the build in <c>wwwroot</c>, before authentication: they are public (the data comes from the API, with its session). The root
    /// (<c>/</c>) answers <c>index.html</c> as a default file.
    /// </summary>
    public static WebApplication UseJornadaWebApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var files = FilesOf(app);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files, OnPrepareResponse = static context => SetCache(context) });
        return app;
    }

    /// <summary>
    /// Any other path that is not of the API answers <c>index.html</c>, so a route of the app opened directly works (React Router decides). Anonymous:
    /// the page itself holds no data, and it starts the sign-in when the session is missing.
    /// </summary>
    public static WebApplication MapJornadaWebApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapFallbackToFile(FallbackPattern, "index.html", new StaticFileOptions { FileProvider = FilesOf(app), OnPrepareResponse = static context => SetCache(context) })
            .AllowAnonymous()
            .ExcludeFromDescription();
        return app;
    }

    private static IFileProvider FilesOf(WebApplication app) =>
        app.Services.GetRequiredService<IOptions<WebAppOptions>>().Value.FileProvider ?? app.Environment.WebRootFileProvider;

    private static void SetCache(StaticFileResponseContext context) =>
        context.Context.Response.Headers[HeaderNames.CacheControl] =
            context.Context.Request.Path.StartsWithSegments("/assets", StringComparison.Ordinal) ? ImmutableCache : RevalidateCache;
}

/// <summary>Where the files of the web app are.</summary>
internal sealed class WebAppOptions
{
    /// <summary>The files of the build; null for the web root of the host (<c>wwwroot</c>). The tests give their own.</summary>
    public IFileProvider? FileProvider { get; set; }
}
