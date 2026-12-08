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
    /// Declares an integration event that the module publishes and that no module of this version consumes yet (ADR-IMP-008): the worker marks its
    /// messages processed at the first dispatch, without a transaction or a record in the inbox, instead of retrying them until they are poison. A type
    /// that no module declares or consumes is still retried: it may be the event of a newer version. The producer declares it next to the code that adds
    /// it to the outbox, and the block that adds its first consumer removes the declaration (a test of the composition of the worker fails while both
    /// exist, and fails too for an event that is published and neither consumed nor declared).
    /// </summary>
    /// <typeparam name="TEvent">The integration event.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddIntegrationEventWithoutConsumer<TEvent>(this IServiceCollection services)
        where TEvent : class
    {
        ArgumentNullException.ThrowIfNull(services);
        Registry(services).DeclareWithoutConsumer(typeof(TEvent));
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
