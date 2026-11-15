using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Jornada.ServiceDefaults.Tests;

/// <summary>
/// The control host of the span and metric tests: the stock instrumentations of ASP.NET Core and HttpClient (spans AND metrics) with the REAL OTLP and Azure Monitor
/// exporters and NONE of the platform's processors or views, so a test can show that what the platform removes is really on the wire when nothing removes it. Use it with
/// <c>ProbeOptions { ServiceDefaults = false, AzureMonitor = true, Configure = StockTelemetry.Add }</c>.
/// </summary>
internal static class StockTelemetry
{
    /// <summary>Registers the stock instrumentations and both real exporters on the builder (the endpoints come from the settings of the probe).</summary>
    public static void Add(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var openTelemetry = builder.Services.AddOpenTelemetry();
        openTelemetry.WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation());
        openTelemetry.WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation());
        openTelemetry.UseOtlpExporter();

        var connectionString = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"];
        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            openTelemetry.UseAzureMonitor(options => options.ConnectionString = connectionString);
        }
    }
}
