using Azure.Monitor.OpenTelemetry.AspNetCore;
using Jornada.SharedKernel.Telemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Defaults shared by every host (ADR-001, 05 §16): OpenTelemetry, health checks, HTTP resilience and log redaction. It started
/// from the shape of the .NET Aspire service defaults template, hardened for the privacy rules of the platform; Aspire itself is not
/// used (D53), so there is no service discovery: outbound clients take their base address from configuration.
/// </summary>
public static class ServiceDefaultsExtensions
{
    /// <summary>Liveness and readiness endpoint: runs every registered health check.</summary>
    public const string HealthEndpointPath = "/health";

    /// <summary>Liveness endpoint: runs only the checks tagged <see cref="LiveTag"/>.</summary>
    public const string AliveEndpointPath = "/alive";

    /// <summary>Tag of the health checks that decide liveness.</summary>
    public const string LiveTag = "live";

    private const string ApplicationInsightsConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string OtelServiceNameKey = "OTEL_SERVICE_NAME";

    /// <summary>
    /// Adds the shared defaults: log redaction (classified parameters, and exceptions: type and call stack only, never the message,
    /// see <c>ExceptionRedactionExtensions</c>), the log categories of the framework and of libraries that copy request data into their messages
    /// capped below the level at which they do it (<c>FrameworkLoggingPolicy</c>: the categories that a sweep evidenced and, by default, every category
    /// of ASP.NET Core and of the HttpClient stack), OpenTelemetry (with the allow-list of span tags), health checks and the
    /// standard HTTP resilience handler for every <see cref="HttpClient"/>.
    /// </summary>
    /// <typeparam name="TBuilder">Type of the host builder.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <returns>The same builder.</returns>
    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddJornadaRedaction();
        builder.AddJornadaExceptionRedaction();
        builder.AddFrameworkLoggingPolicy();
        builder.ConfigureOpenTelemetry();
        builder.AddDefaultHealthChecks();

        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Retry, circuit breaker and timeouts for every outbound call. Polly arrives only as a transitive dependency
            // of Microsoft.Extensions.Http.Resilience (05 §3.4 rule 4).
            http.AddStandardResilienceHandler();
        });

        return builder;
    }

    /// <summary>
    /// Maps <c>/health</c> (all checks) and <c>/alive</c> (only checks tagged <c>live</c>) in every environment, for GET and HEAD
    /// only. The body is just the status text (<c>Healthy</c>, <c>Degraded</c>, <c>Unhealthy</c>): no check names, descriptions
    /// or exceptions.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <returns>The same application.</returns>
    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // SUPUESTO: both probes are anonymous and exposed in every environment (probes and the synthetic availability test
        // of 05 §16 need them). The default response writer prints only the status; unhealthy answers 503.
        // Only GET and HEAD (what probes and availability tests send): any other method answers 405 instead of running every
        // health check, so a POST or OPTIONS cannot be used to make the host do work. They are probes, not part of the public API
        // contract, so they stay out of the OpenAPI document.
        string[] probeMethods = [HttpMethods.Get, HttpMethods.Head];
        app.MapHealthChecks(HealthEndpointPath)
            .AllowAnonymous()
            .WithMetadata(new HttpMethodMetadata(probeMethods))
            .ExcludeFromDescription();
        app.MapHealthChecks(AliveEndpointPath, new HealthCheckOptions { Predicate = registration => registration.Tags.Contains(LiveTag) })
            .AllowAnonymous()
            .WithMetadata(new HttpMethodMetadata(probeMethods))
            .ExcludeFromDescription();

        return app;
    }

    private static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        // "self" only proves the process is serving requests. Dependency checks (SQL, Blob) join in the blocks that add them.
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LiveTag]);

        return builder;
    }

    private static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            // The formatted message is built from the already redacted state (see AddJornadaRedaction).
            logging.IncludeFormattedMessage = true;

            // Scopes are not passed through the redaction pipeline, so they are not exported.
            logging.IncludeScopes = false;
        });

        // The categories of the framework and of libraries that copy request data into the TEXT of a log message (the access log, the
        // HttpClient logs, Polly, routing, Kestrel bad requests, parameter binding, the result executors and the link generator) are pinned in
        // FrameworkLoggingPolicy, with the reason of each, and every other category of ASP.NET Core and of the HttpClient stack is capped by default.
        // Revisit when a block needs request logging with an explicit redaction.

        var serviceName = builder.Configuration[OtelServiceNameKey] is { Length: > 0 } configured
            ? configured
            : builder.Environment.ApplicationName;

        var openTelemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName)
                .AddAttributes([new("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithLogging(logging =>
            {
                // Both processors are registered first so they run before any exporter added later (Azure Monitor, OTLP, tests).
                // The exception goes first: an exporter must never see its message (SEC-047), in any environment.
                logging.AddProcessor(new LogExceptionRedactingProcessor());

                // It captures the redacted text of classified values before the logging infrastructure recycles them.
                logging.AddProcessor(new LogAttributeMaterializingProcessor());
            })
            .WithMetrics(metrics =>
            {
                // Exemplars (OTEL_METRICS_EXEMPLAR_FILTER=always_on|trace_based) keep the FilteredTags: precisely the tags that the view
                // below dropped from the metric point. Off by code, so an environment variable of the operator cannot turn them on.
                metrics.SetExemplarFilter(ExemplarFilterType.AlwaysOff);

                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddMeter(JornadaTelemetry.MeterName)

                    // PRV-002: EVERY instrument keeps only allow-listed tag names (the rest are dropped): the Jornada meter the names of
                    // JornadaTelemetry, every other one the names that the stock instrumentations emit (MetricTagPolicy). The stock instruments take
                    // tags from the application (IHttpMetricsTagsFeature, HttpMetricsEnrichmentContext) and the metrics pipeline has no processor.
                    .AddView(MetricTagPolicy.ViewFor);
            })
            .WithTracing(tracing =>
            {
                // Registered first so it runs before any exporter added later (Azure Monitor, OTLP, tests).
                tracing.AddProcessor(new TelemetryTagFilterProcessor());

                tracing
                    .AddSource(JornadaTelemetry.ActivitySourceName)
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        // Probes are noise in traces.
                        options.Filter = context =>
                            !context.Request.Path.StartsWithSegments(HealthEndpointPath, StringComparison.Ordinal) &&
                            !context.Request.Path.StartsWithSegments(AliveEndpointPath, StringComparison.Ordinal);

                        // Exception messages can embed user data: the instrumentation does not add an exception event.
                        options.RecordException = false;
                    })

                    // Same for outgoing calls, with a declared limit: on .NET 9 and later the RUNTIME's own HttpClient activity adds an
                    // 'exception' event (type, message and stack) to the span of a call that failed below its diagnostics handler, whatever this
                    // option says, and no processor can remove an event. Network failures carry the host and port only (tested); see the
                    // remarks of TelemetryTagFilterProcessor.
                    .AddHttpClientInstrumentation(options => options.RecordException = false);

                // SQL policy (05 §16): when SQL instrumentation is added (BLK-F0-004 onward) it must run with
                // SetDbStatementForText = false, so no statement text, literal or parameter value reaches a span. Neither
                // request nor response bodies are ever captured by the instrumentations above.
            });

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointKey]))
        {
            // Local development: any OTLP collector (when OTEL_EXPORTER_OTLP_ENDPOINT is set) receives logs, metrics and traces.
            openTelemetry.UseOtlpExporter();
        }

        if (builder.Configuration[ApplicationInsightsConnectionStringKey] is { } connectionString &&
            !string.IsNullOrWhiteSpace(connectionString))
        {
            // Application Insights (workspace-based, Mexico Central). Without the connection string nothing is registered and
            // the host starts normally. The value comes from configuration (Key Vault in deployed environments).
            openTelemetry.UseAzureMonitor(options => options.ConnectionString = connectionString);
        }

        return builder;
    }
}
