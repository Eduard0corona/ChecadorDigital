using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventSource;
using Microsoft.Extensions.Options;

namespace Jornada.ServiceDefaults;

/// <summary>
/// Keeps exception messages out of every log sink (SEC-047, PRV-002). Three layers, because three different paths carry them:
/// <list type="number">
/// <item>Health checks (every environment): <see cref="RedactingHealthCheck"/>, because the framework copies the message of a
/// throwing check into the TEXT of its log message.</item>
/// <item>Exporters (every environment): <see cref="LogExceptionRedactingProcessor"/>, registered by <c>AddServiceDefaults</c> in
/// the OpenTelemetry log pipeline, ahead of any exporter.</item>
/// <item>Every logging provider, the console included (outside Development/Test): <see cref="ExceptionRedactingLoggerFactory"/>.
/// DECISION about the console provider: it stays registered in deployed environments (it is the only trace of a host that cannot
/// reach Application Insights) but it can no longer print an exception message or a message-bearing stack, because it never
/// receives the original exception. The alternatives were a category filter (it would hide the Error entries that tell what
/// failed), a custom formatter (it protects the console only) and removing the provider (a host without a connection string
/// would be blind). In Development/Test the console prints the whole exception, as a developer needs. A guard hosted service makes
/// a deployed host refuse to start if a later registration replaced the decorator (it is the last registration of the factory).</item>
/// </list>
/// What none of the layers can see is spelled out in <see cref="ExceptionRedactingLoggerFactory"/>.
/// </summary>
internal static class ExceptionRedactionExtensions
{
    private const string InnerLoggerFactoryKey = "Jornada.ServiceDefaults.InnerLoggerFactory";

    /// <summary>Adds the exception redaction layers. Must run after the logging redaction (it decorates its logger factory).</summary>
    /// <typeparam name="TBuilder">Type of the host builder.</typeparam>
    /// <param name="builder">The host builder.</param>
    /// <returns>The same builder.</returns>
    internal static TBuilder AddJornadaExceptionRedaction<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<HealthCheckServiceOptions>, RedactingHealthChecksSetup>());

        if (!JornadaEnvironments.IsDevelopmentOrTest(builder.Environment))
        {
            DecorateLoggerFactory(builder.Services);

            // The decorator is the LAST registration of ILoggerFactory, and a later registration (a second EnableRedaction, a
            // replaced factory) would silently take its place. Fail closed at host start instead of logging exceptions raw.
            builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ExceptionRedactionGuard>());
        }

        return builder;
    }

    private static void DecorateLoggerFactory(IServiceCollection services)
    {
        if (services.Any(static descriptor => descriptor.ServiceType == typeof(ILoggerFactory) && Equals(descriptor.ServiceKey, InnerLoggerFactoryKey)))
        {
            // Already decorated: decorating the decorator would make it resolve itself.
            return;
        }

        var previous = services.LastOrDefault(static descriptor => descriptor.ServiceType == typeof(ILoggerFactory) && !descriptor.IsKeyedService)
            ?? throw new InvalidOperationException("The logging system is not registered: add the service defaults to a host builder, not to a bare service collection.");
        services.Remove(previous);

        // The original factory (the one that applies logging redaction) is moved under a key, so the container still builds and
        // disposes it; the unkeyed registration becomes the decorator that every consumer of ILoggerFactory and ILogger<T> gets.
        services.Add(previous switch
        {
            { ImplementationInstance: { } instance } => new ServiceDescriptor(typeof(ILoggerFactory), InnerLoggerFactoryKey, instance),
            { ImplementationFactory: { } factory } => new ServiceDescriptor(typeof(ILoggerFactory), InnerLoggerFactoryKey, (provider, _) => factory(provider), previous.Lifetime),
            { ImplementationType: { } type } => new ServiceDescriptor(typeof(ILoggerFactory), InnerLoggerFactoryKey, type, previous.Lifetime),
            _ => throw new InvalidOperationException("The logger factory registration has no implementation."),
        });
        services.AddSingleton<ILoggerFactory>(provider =>
            new ExceptionRedactingLoggerFactory(provider.GetRequiredKeyedService<ILoggerFactory>(InnerLoggerFactoryKey)));
    }

    /// <summary>
    /// Refuses to start a deployed host whose <see cref="ILoggerFactory"/> is not the redacting decorator, because exceptions would
    /// then reach the console and every other provider with their message, and a host where the event-source logging provider is
    /// registered, because that provider ignores the filter rules (see <see cref="FrameworkLoggingPolicy"/>).
    /// </summary>
    private sealed class ExceptionRedactionGuard(ILoggerFactory loggerFactory, IEnumerable<ILoggerProvider> providers) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (providers.Any(static provider => provider is EventSourceLoggerProvider))
            {
                throw new InvalidOperationException(
                    "The event-source logging provider is registered in a deployed host (AddEventSourceLogger, or the default of a host builder " +
                    "after AddServiceDefaults). It ignores the logging filter rules, so any EventListener, dotnet-trace or dotnet-monitor session " +
                    "would receive every category at Trace level with the full URL and query of each request (SEC-047). Remove it: the " +
                    "OpenTelemetry exporters are the way to get the logs out of a deployed host.");
            }

            if (loggerFactory is not ExceptionRedactingLoggerFactory)
            {
                throw new InvalidOperationException(
                    "The logger factory is not the exception-redacting one that AddServiceDefaults installs outside Development/Test: " +
                    "something registered another ILoggerFactory after it (for example a second call to EnableRedaction). Exceptions " +
                    "would reach the console and the logging providers with their message, which can hold personal data (SEC-047).");
            }

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
