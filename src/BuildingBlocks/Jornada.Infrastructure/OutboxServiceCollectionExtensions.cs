using Jornada.Application;
using Jornada.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registration of the consumers and the dispatcher of the outbox (05 §9.1, ADR-011).</summary>
public static class OutboxServiceCollectionExtensions
{
    /// <summary>
    /// Subscribes a handler to an integration event. The handler is resolved in a DI scope of its own for each delivery (scoped), inside the tenant of the
    /// message. The worker calls the handlers; the API only adds events.
    /// </summary>
    /// <typeparam name="TEvent">The integration event.</typeparam>
    /// <typeparam name="THandler">The handler.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddIntegrationEventConsumer<TEvent, THandler>(this IServiceCollection services)
        where TEvent : class
        where THandler : class, IIntegrationEventConsumer<TEvent>
    {
        ArgumentNullException.ThrowIfNull(services);
        Registry(services).Register(typeof(TEvent), typeof(THandler));
        services.TryAddScoped<THandler>();
        return services;
    }

    /// <summary>
    /// Registers the <see cref="OutboxDispatcher"/> as a hosted service of the worker, with the in-process transport (after
    /// <c>AddJornadaPersistence</c>). The options can be bound from configuration with <c>Configure&lt;OutboxDispatcherOptions&gt;</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddOutboxDispatcher(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Registry(services);
        services.AddOptions<OutboxDispatcherOptions>();
        services.TryAddSingleton<IIntegrationEventTransport, InProcessIntegrationEventTransport>();
        services.TryAddSingleton<OutboxDispatcher>();
        services.AddHostedService(provider => provider.GetRequiredService<OutboxDispatcher>());
        return services;
    }

    /// <summary>The one registry of the collection, created on first use (handlers can be added before or after the persistence).</summary>
    internal static IntegrationEventRegistry Registry(IServiceCollection services)
    {
        if (services.FirstOrDefault(static d => d.ServiceType == typeof(IntegrationEventRegistry))?.ImplementationInstance is IntegrationEventRegistry existing)
        {
            return existing;
        }

        var registry = new IntegrationEventRegistry();
        services.AddSingleton(registry);
        return registry;
    }
}
