using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The traffic that makes the framework log data of the caller: a request whose route holds a worker id, whose bound values
/// are invalid, raw bytes that Kestrel rejects (request line, Host and headers with an e-mail), the idioms of a REST API that copy a
/// destination or a download name into the log of the result executor or of the link generator (created, redirect, file, stream: in minimal
/// APIs and in MVC controllers) and an outgoing call whose path, query and headers hold personal data.
/// </summary>
internal static class HostileTraffic
{
    public const string ClientName = "probe";

    /// <summary>Name of the route that the created/redirect/link idioms point at.</summary>
    public const string EmployeeRoute = "getEmployee";

    /// <summary>Endpoints the traffic needs.</summary>
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/employees/{id}/punches", (string id) => "ok");
        app.MapGet("/count/{n}", (int n) => n);
        app.MapGet("/page", (int page) => page);
        app.MapGet("/by-guid/{id:guid}", (Guid id) => id);
        app.MapGet("/by-int/{id:int}", (int id) => id);
        app.MapPost("/punches", (PunchBody body) => body.Age);

        // The idioms of a REST API that put the id of a worker (or a name built from personal data) in a destination: the result executor
        // logs the destination or the download name (Information, the default level) and the link generator the URL it built (Debug).
        app.MapGet("/employees/{id}", (string id) => "ok").WithName(EmployeeRoute);
        app.MapPost("/created/{id}", (string id) => Results.CreatedAtRoute(EmployeeRoute, new { id }));
        app.MapGet("/links/{id}", (string id, LinkGenerator links, HttpContext http) =>
            Results.Text(links.GetPathByName(http, EmployeeRoute, new { id }) + " " + links.GetUriByName(http, EmployeeRoute, new { id })));
        app.MapGet("/redirect/{id}", (string id) => Results.Redirect($"/employees/{id}"));
        app.MapGet("/local-redirect/{id}", (string id) => Results.LocalRedirect($"/employees/{id}"));
        app.MapGet("/redirect-route/{id}", (string id) => Results.RedirectToRoute(EmployeeRoute, new { id }));
        app.MapGet("/file/{id}", (string id) => Results.File(Encoding.UTF8.GetBytes("a,b"), "text/csv", $"reporte-{Marker.Email}.csv"));
        app.MapGet("/stream/{id}", (string id) => Results.Stream(new MemoryStream(Encoding.UTF8.GetBytes("a,b")), "text/csv", $"{Marker.Curp}.csv"));

        // The same idioms through MVC controllers (the result executors of MVC are other categories than the ones of minimal APIs).
        app.MapControllers();
    }

    /// <summary>Registers the named client the outgoing call uses and the MVC controllers of the traffic.</summary>
    public static void AddClient(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHttpClient(ClientName);
        builder.Services.AddControllers();
    }

    public static async Task RunAsync(WebApplication app, Marker marker)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(marker);

        var cancellationToken = TestContext.Current.CancellationToken;
        var address = TestApp.BaseAddress(app);
        using var client = new HttpClient { BaseAddress = address };
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Worker-Email", Marker.Email);

        // 1. A route with the id of a worker (matched, unmatched, and with a query string that holds the e-mail).
        _ = await client.GetAsync(new Uri($"/employees/{marker.WorkerId}/punches", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/employees/{marker.WorkerId}/punches?email={Uri.EscapeDataString(Marker.Email)}&curp={Marker.Curp}", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/employees/{marker.WorkerId}/unknown/{Uri.EscapeDataString(Marker.Email)}", UriKind.Relative), cancellationToken);

        // 2. Values that cannot be bound: the framework logs the source value.
        _ = await client.GetAsync(new Uri($"/count/{Uri.EscapeDataString(Marker.Email)}", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/page?page={Uri.EscapeDataString(Marker.Email)}", UriKind.Relative), cancellationToken);
        using (var invalidBody = new StringContent($$"""{"age":"{{Marker.Email}}","name":"{{Marker.Curp}}"}""", System.Text.Encoding.UTF8, "application/json"))
        {
            _ = await client.PostAsync(new Uri("/punches", UriKind.Relative), invalidBody, cancellationToken);
        }

        using (var brokenBody = new StringContent($$"""{"age":1,"name":"{{Marker.Email}}""", System.Text.Encoding.UTF8, "application/json"))
        {
            _ = await client.PostAsync(new Uri("/punches", UriKind.Relative), brokenBody, cancellationToken);
        }

        _ = await client.GetAsync(new Uri($"/by-guid/{Uri.EscapeDataString(Marker.Email)}", UriKind.Relative), cancellationToken);
        _ = await client.GetAsync(new Uri($"/by-int/{marker.WorkerId}", UriKind.Relative), cancellationToken);

        // 3. Raw bytes Kestrel rejects: the request line, the Host header and a header, each holding the e-mail and the id.
        _ = await RawHttp.SendAsync(address, $"GET /employees/{marker.WorkerId}/{Marker.Email} \u0001 HTTP/1.1\r\nHost: localhost\r\n\r\n", cancellationToken);
        _ = await RawHttp.SendAsync(address, $"GET / HTTP/1.1\r\nHost: {Marker.Email}\r\n\r\n", cancellationToken);
        _ = await RawHttp.SendAsync(address, $"GET / HTTP/1.1\r\nHost: localhost\r\nX-Bad Header: {Marker.Email}\r\n\r\n", cancellationToken);

        // 4. The idioms that copy a destination or a download name: created, link generation, redirect, file and stream, in minimal APIs and in MVC.
        using (var empty = new StringContent(string.Empty))
        {
            _ = await client.PostAsync(new Uri($"/created/{marker.WorkerId}", UriKind.Relative), empty, cancellationToken);
            _ = await client.PostAsync(new Uri($"/mvc/created/{marker.WorkerId}", UriKind.Relative), empty, cancellationToken);
        }

        foreach (var path in new[]
                 {
                     "links", "redirect", "local-redirect", "redirect-route", "file", "stream",
                     "mvc/redirect", "mvc/local-redirect", "mvc/redirect-route", "mvc/file", "mvc/stream", "mvc/links", "mvc/object",
                 })
        {
            _ = await client.GetAsync(new Uri($"/{path}/{marker.WorkerId}", UriKind.Relative), cancellationToken);
        }

        // 4b. A content type taken from the request: ObjectResultExecutor warns (AT Warning, above the cap of the family) with the content types of the result.
        await NegotiateAsync(client, marker, cancellationToken);

        // 5. An outgoing call whose path, query and headers hold personal data (the platform HttpClient pipeline, with resilience).
        await OutgoingCallAsync(app, marker);
    }

    /// <summary>A request whose <c>Accept</c> header holds personal data, to a controller that uses it as the content type of its result (see <see cref="HostileMvcController"/>).</summary>
    public static async Task NegotiateAsync(HttpClient client, Marker marker, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(marker);

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/mvc/negotiate/{marker.WorkerId}", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("Accept", "application/x-" + Marker.Curp);
        using var response = await client.SendAsync(request, cancellationToken);
    }

    /// <summary>An outgoing call (through the platform HttpClient pipeline) whose path, query and headers hold personal data.</summary>
    public static async Task OutgoingCallAsync(WebApplication app, Marker marker)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(marker);

        var cancellationToken = TestContext.Current.CancellationToken;
        var address = TestApp.BaseAddress(app);
        using var outgoing = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(ClientName);
        outgoing.BaseAddress = address;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/employees/{marker.WorkerId}/punches?email={Uri.EscapeDataString(Marker.Email)}&curp={Marker.Curp}", UriKind.Relative));
        request.Headers.TryAddWithoutValidation("X-Worker-Email", Marker.Email);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + Marker.Curp);
        using var response = await outgoing.SendAsync(request, cancellationToken);
    }

    internal sealed record PunchBody(int Age, string? Name);
}
