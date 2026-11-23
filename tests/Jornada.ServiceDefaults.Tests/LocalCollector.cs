using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// A telemetry endpoint on a loopback port that accepts every POST and keeps its body (decompressed when it is gzip). Pointing a REAL
/// exporter (OTLP, Azure Monitor) at it shows what that exporter puts on the wire, which is what leaves the process. Nothing leaves
/// the machine: the address is 127.0.0.1.
/// </summary>
internal sealed class LocalCollector : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<string> _bodies = new();

    private LocalCollector(WebApplication app) => _app = app;

    /// <summary>Base address (with a trailing slash) of the collector.</summary>
    public Uri Address => TestApp.BaseAddress(_app);

    /// <summary>
    /// Every body received so far, one character per byte (Latin-1) so that the ASCII text of a secret is found in a binary
    /// protocol (protobuf) exactly as it is in a text one (JSON).
    /// </summary>
    public string Wire => string.Concat(_bodies);

    public static async Task<LocalCollector> StartAsync(CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var collector = new LocalCollector(app);
        app.MapPost("/{**path}", async (HttpContext context) =>
        {
            using var raw = new MemoryStream();
            await context.Request.Body.CopyToAsync(raw);
            raw.Position = 0;
            Stream body = raw;
            if (context.Request.Headers.ContentEncoding.ToString().Contains("gzip", StringComparison.OrdinalIgnoreCase))
            {
                body = new GZipStream(raw, CompressionMode.Decompress);
            }

            using var text = new MemoryStream();
            await body.CopyToAsync(text);
            collector._bodies.Enqueue(Encoding.Latin1.GetString(text.ToArray()));

            // The shape that the Azure Monitor ingestion endpoint answers; OTLP exporters ignore the body.
            return Results.Json(new { itemsReceived = 1, itemsAccepted = 1, errors = Array.Empty<string>() });
        });
        await app.StartAsync(cancellationToken);
        return collector;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
}
