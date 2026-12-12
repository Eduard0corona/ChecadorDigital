using Jornada.SharedKernel;
using NodaTime;

namespace Jornada.Infrastructure.Outbox;

/// <summary>A message of the outbox on its way to its consumers.</summary>
/// <param name="MessageId">The id of the message, the same on every delivery.</param>
/// <param name="TenantId">The tenant of the message.</param>
/// <param name="Type">The wire name of the event.</param>
/// <param name="PayloadJson">The event, serialized.</param>
/// <param name="OccurredAt">When the command that added it ran.</param>
public sealed record OutboxEnvelope(Guid MessageId, TenantId TenantId, string Type, string PayloadJson, Instant OccurredAt);

/// <summary>
/// How the dispatcher hands a message to its consumers (05 §9.1, ADR-011): in process today, Azure Service Bus when one of the triggers of ADR-011 happens,
/// without touching the publishers (<see cref="Application.IOutbox"/>) or the handlers.
/// </summary>
public interface IIntegrationEventTransport
{
    /// <summary>Delivers the message to every consumer; an exception means it was not delivered to all of them and will be retried.</summary>
    /// <param name="envelope">The message.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task DeliverAsync(OutboxEnvelope envelope, CancellationToken cancellationToken);
}
