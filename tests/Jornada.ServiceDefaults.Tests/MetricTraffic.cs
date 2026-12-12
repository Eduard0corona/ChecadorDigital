using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// Records the tag NAMES that every instrument of the process emits, before any view or processor of the pipeline sees them (a <see cref="MeterListener"/> is
/// independent of the <c>MeterProvider</c>): the raw evidence of what the stock instrumentations write. Create it BEFORE the host.
/// </summary>
internal sealed class MeterTagRecorder : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _tags = new(StringComparer.Ordinal);

    public MeterTagRecorder()
    {
        _listener.InstrumentPublished = static (instrument, listener) => listener.EnableMeasurementEvents(instrument);
        _listener.SetMeasurementEventCallback<long>(Record);
        _listener.SetMeasurementEventCallback<int>(Record);
        _listener.SetMeasurementEventCallback<double>(Record);
        _listener.SetMeasurementEventCallback<float>(Record);
        _listener.SetMeasurementEventCallback<short>(Record);
        _listener.SetMeasurementEventCallback<byte>(Record);
        _listener.SetMeasurementEventCallback<decimal>(Record);
        _listener.Start();
    }

    /// <summary>The tag names by instrument (<c>meter|instrument</c>), as the instruments emitted them.</summary>
    public IReadOnlyDictionary<string, IReadOnlySet<string>> TagsByInstrument =>
        _tags.ToDictionary(pair => pair.Key, pair => (IReadOnlySet<string>)pair.Value.Keys.ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>Asks the observable instruments (the runtime metrics, the memory pool) for a measurement now.</summary>
    public void RecordObservableInstruments() => _listener.RecordObservableInstruments();

    public void Dispose() => _listener.Dispose();

    private void Record<T>(Instrument instrument, T measurement, ReadOnlySpan<KeyValuePair<string, object?>> tags, object? state)
        where T : struct
    {
        var names = _tags.GetOrAdd(instrument.Meter.Name + "|" + instrument.Name, static _ => new ConcurrentDictionary<string, byte>(StringComparer.Ordinal));
        foreach (var tag in tags)
        {
            names[tag.Key] = 0;
        }
    }
}

/// <summary>An exception handler of the traffic: it handles the exception, so ASP.NET Core records which handler dealt with it.</summary>
internal sealed class ProbeExceptionHandler : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return ValueTask.FromResult(true);
    }
}

/// <summary>
/// Traffic that makes every stock instrumentation of the pipeline emit (PRV-002, V3-PRIV 1): requests that match a route, do not match, fail unhandled and handled by an
/// exception handler, are rate limited and use a method that is not a known one; the idioms of <see cref="HostileTraffic"/>; outgoing calls that work, fail, resolve a name
/// through DNS and are measured, and the runtime. With <c>enrich</c> an endpoint and a call add tags to the stock metrics through the two APIs that
/// <c>BannedSymbols.txt</c> bans (see <see cref="RawMetricTags"/>).
/// </summary>
internal static class MetricTraffic
{
    public const string RateLimitPolicy = "probe";

    /// <summary>The services the traffic needs: the named client, the MVC controllers of <see cref="HostileTraffic"/>, the exception handler and the rate limiter.</summary>
    public static void AddServices(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        HostileTraffic.AddClient(builder);
        builder.Services.AddExceptionHandler<ProbeExceptionHandler>();
        builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter(RateLimitPolicy, limiter =>
        {
            limiter.PermitLimit = 1;
            limiter.QueueLimit = 0;
            limiter.Window = TimeSpan.FromMinutes(5);
        }));
    }

    /// <summary>The endpoints: those of <see cref="HostileTraffic"/> plus the ones below. <paramref name="enrich"/> adds tags to the server metrics of <c>/m/{id}</c>.</summary>
    public static void Map(WebApplication app, bool enrich)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseWhen(
            context => context.Request.Path.StartsWithSegments("/handled", StringComparison.Ordinal),
            branch => branch.UseExceptionHandler(handler => handler.Run(static _ => Task.CompletedTask)));
        app.UseRateLimiter();
        HostileTraffic.Map(app);
        app.MapGet("/ok/{id}", (string id) => id.Length);
        app.MapGet("/boom", (Func<string>)(() => throw new InvalidOperationException("boom")));
        app.MapGet("/handled/boom", (Func<string>)(() => throw new InvalidOperationException("boom")));
        app.MapGet("/limited/{id}", (string id) => id).RequireRateLimiting(RateLimitPolicy);
        app.MapGet("/m/{id}", (string id, HttpContext context) =>
        {
            if (enrich)
            {
                context.RawAddServerTag("employee.email", Marker.Email);
                context.RawAddServerTag("employee.id", id);
                context.RawAddServerTag("employee.curp", Marker.Curp);
            }

            return "ok";
        });
    }

    /// <summary>The whole traffic, for the tests that look at every instrument.</summary>
    public static async Task RunAsync(WebApplication app, Marker marker, bool enrich)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(marker);

        var cancellationToken = TestContext.Current.CancellationToken;
        var address = TestApp.BaseAddress(app);
        using (var client = new HttpClient { BaseAddress = address })
        {
            _ = await client.GetAsync(new Uri($"/ok/{marker.WorkerId}?email={Uri.EscapeDataString(Marker.Email)}", UriKind.Relative), cancellationToken);
            _ = await client.GetAsync(new Uri("/boom", UriKind.Relative), cancellationToken);
            _ = await client.GetAsync(new Uri("/handled/boom", UriKind.Relative), cancellationToken);
            _ = await client.GetAsync(new Uri($"/missing/{Uri.EscapeDataString(Marker.Email)}", UriKind.Relative), cancellationToken);
            _ = await client.GetAsync(new Uri($"/limited/{marker.WorkerId}", UriKind.Relative), cancellationToken);
            _ = await client.GetAsync(new Uri($"/limited/{marker.WorkerId}", UriKind.Relative), cancellationToken); // the limiter rejects it
        }

        // A method that is not a known one: the instrumentations record '_OTHER', never the text (a CURP is a valid HTTP method token).
        _ = await RawHttp.SendAsync(address, $"{Marker.Curp} /ok/1 HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n", cancellationToken);

        await HostileTraffic.RunAsync(app, marker);
        await EnrichmentAsync(app, marker, enrich);

        // A call that needs a DNS lookup (the name of the host is resolved), and one that cannot connect.
        using (var byName = new HttpClient())
        {
            _ = await byName.GetAsync(new Uri($"http://localhost:{address.Port}/ok/1"), cancellationToken);
        }

        using (var dead = new HttpClient())
        {
            try
            {
                _ = await dead.GetAsync(new Uri("http://127.0.0.1:1/x"), cancellationToken);
            }
            catch (HttpRequestException)
            {
                // The failure is the traffic: the instrumentation records error.type.
            }
        }

        // The runtime counts the exceptions that are thrown and collections: make sure there is one of each.
        try
        {
            throw new InvalidOperationException("counted by the runtime");
        }
        catch (InvalidOperationException)
        {
            GC.Collect();
        }
    }

    /// <summary>
    /// Only what the enrichment tests need: a request whose endpoint adds tags to the server metrics (when <paramref name="enrich"/>) and an outgoing call that adds tags to the
    /// client metrics, both with data of a person.
    /// </summary>
    public static async Task EnrichmentAsync(WebApplication app, Marker marker, bool enrich)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(marker);

        var cancellationToken = TestContext.Current.CancellationToken;
        var address = TestApp.BaseAddress(app);
        using var client = new HttpClient { BaseAddress = address };
        _ = await client.GetAsync(new Uri($"/m/{marker.WorkerId}", UriKind.Relative), cancellationToken);

        using var outgoing = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient(HostileTraffic.ClientName);
        outgoing.BaseAddress = address;
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri($"/m/{marker.WorkerId}", UriKind.Relative));
        if (enrich)
        {
            request.RawAddClientTag("worker.email", Marker.Email);
            request.RawAddClientTag("worker.curp", Marker.Curp);
        }

        using var response = await outgoing.SendAsync(request, cancellationToken);

        // The server records the duration of a request when it has finished sending the response, a moment after the client has it.
        await Task.Delay(300, cancellationToken);
    }
}
