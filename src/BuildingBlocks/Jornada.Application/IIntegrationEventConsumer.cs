using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Application;

/// <summary>
/// A consumer of an integration event (05 §9.1; a "handler" in the spec). The worker calls it in a DI scope of its own, inside the tenant of the event and inside a transaction that
/// also records the delivery in the inbox: a message delivered twice reaches each handler once. Delivery is at least once and without a global order, so a
/// handler whose result depends on order recomputes from the source instead of applying a delta.
/// </summary>
/// <typeparam name="TEvent">The integration event type.</typeparam>
public interface IIntegrationEventConsumer<in TEvent>
    where TEvent : class
{
    /// <summary>Handles the event. An exception rolls back the work of the handler and the delivery is retried later.</summary>
    /// <param name="integrationEvent">The event.</param>
    /// <param name="context">The envelope of the message: its id, its tenant and when it occurred.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task HandleAsync(TEvent integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken);
}

/// <summary>The envelope of an integration event as a handler receives it.</summary>
/// <param name="MessageId">The id of the outbox message, the same on every delivery.</param>
/// <param name="TenantId">The tenant the event belongs to; the handler runs inside it.</param>
/// <param name="OccurredAt">When the command that added the event ran.</param>
public sealed record IntegrationEventContext(Guid MessageId, TenantId TenantId, Instant OccurredAt);
