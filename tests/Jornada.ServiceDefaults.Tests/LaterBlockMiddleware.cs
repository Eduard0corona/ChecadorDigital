using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Rewrite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The middlewares that the blocks after BLK-F0-003 will plausibly add to a host, with traffic that holds personal data where each of them looks:
/// CORS (the <c>Origin</c> of the caller), HTTP logging (the whole request: path, headers, query), forwarded headers (the proxy chain), URL rewriting
/// (the rewritten URL), static files (the requested path), rate limiting, response compression, output cache, authentication and authorization. None of
/// them is on a host today: this is what shows that the default policy of <see cref="FrameworkLoggingPolicy"/> (a cap on every category of ASP.NET Core) closes the
/// ones nobody has listed, and that the control host (without the policy) does log the data (V2-PRIV 1 of round 3: the residues that the review listed).
/// </summary>
internal static class LaterBlockMiddleware
{
    /// <summary>The folder that the static-files middleware serves in the test. Created and deleted by the test.</summary>
    public static string NewStaticDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "jornada-static-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "a.txt"), "x");
        File.WriteAllText(Path.Combine(directory, Marker.Email + ".txt"), "x"); // a file whose NAME holds personal data: the range test below asks for it
        return directory;
    }

    /// <summary>Registers the services of those middlewares.</summary>
    public static void AddServices(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        HostileTraffic.AddClient(builder);
        builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy.WithOrigins("https://permitido.test")));
        builder.Services.AddHttpLogging(options => options.LoggingFields = HttpLoggingFields.All);
        builder.Services.Configure<ForwardedHeadersOptions>(options => options.ForwardedHeaders = ForwardedHeaders.All);
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("probe", limiter =>
        {
            limiter.PermitLimit = 1000;
            limiter.Window = TimeSpan.FromMinutes(1);
        }));
        builder.Services.AddResponseCompression();
        builder.Services.AddOutputCache();
        builder.Services.AddAuthorization();
        builder.Services.AddAuthentication().AddCookie();
    }

    /// <summary>Puts the middlewares in the pipeline and maps the endpoints of <see cref="HostileTraffic"/> plus two of the middlewares.</summary>
    public static void Map(WebApplication app, string staticDirectory)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseForwardedHeaders();
        app.UseHttpLogging();
        app.UseCors();
        app.UseRewriter(new RewriteOptions().AddRewrite("^old/(.*)", "employees/$1", skipRemainingRules: true));
        app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(staticDirectory), RequestPath = "/files" });
        app.UseRateLimiter();
        app.UseResponseCompression();
        app.UseOutputCache();
        app.UseAuthentication();
        app.UseAuthorization();
        HostileTraffic.Map(app);
        app.MapGet("/secure/{id}", (string id) => id).RequireAuthorization().RequireRateLimiting("probe");
        app.MapGet("/cached/{id}", (string id) => id).CacheOutput();
    }

    /// <summary>
    /// The traffic that makes a middleware or a result executor write data of the caller AT Warning, above the cap of the family (V3-PRIV 3 of round 4): static files
    /// with a range that cannot be satisfied ('Range not satisfiable for {Path}') and an MVC result whose content type comes from the request.
    /// </summary>
    public static async Task RunWarningTrafficAsync(WebApplication app, Marker marker)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(marker);

        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = new HttpClient { BaseAddress = TestApp.BaseAddress(app) };
        using (var range = new HttpRequestMessage(HttpMethod.Get, new Uri($"/files/{Uri.EscapeDataString(Marker.Email)}.txt", UriKind.Relative)))
        {
            range.Headers.TryAddWithoutValidation("Range", "bytes=500-600");
            using var response = await client.SendAsync(range, cancellationToken);
        }

        await HostileTraffic.NegotiateAsync(client, marker, cancellationToken);
    }

    /// <summary>The traffic: an origin, a proxy chain and a file path with an e-mail, a rewritten URL with a worker id, a protected and a cached endpoint.</summary>
    public static async Task RunAsync(WebApplication app, Marker marker)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(marker);

        var cancellationToken = TestContext.Current.CancellationToken;
        var address = TestApp.BaseAddress(app);
        using var client = new HttpClient { BaseAddress = address };
        client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", "https://" + Marker.Email.Replace("@", ".", StringComparison.Ordinal));
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.42, " + Marker.Curp);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-Host", Marker.Email);
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Worker-Email", Marker.Email);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Encoding", "gzip");

        _ = await client.GetAsync(new Uri($"/files/{Uri.EscapeDataString(Marker.Email)}.txt", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/files/a.txt?curp={Marker.Curp}", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/old/{marker.WorkerId}", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/secure/{marker.WorkerId}", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/cached/{marker.WorkerId}", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/cached/{marker.WorkerId}", UriKind.Relative), cancellationToken);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, new Uri($"/employees/{marker.WorkerId}", UriKind.Relative));
        preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "GET");
        _ = await client.SendAsync(preflight, cancellationToken);
        _ = await RawHttp.SendAsync(address, $"GET /employees/{marker.WorkerId} HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\nX-Forwarded-For: {Marker.Email}\r\n\r\n", cancellationToken);
    }
}
