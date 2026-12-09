using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Jornada.Application;
using Jornada.Infrastructure.Persistence;
using Jornada.Infrastructure.Tenancy;
using Jornada.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Jornada.Infrastructure.Outbox;

/// <summary>
/// The transport of the MVP (ADR-011): the handlers run in the worker. Each handler gets a DI scope of its own, the tenant of the message
/// (<see cref="TenantScope"/>, 05 §4.3) and a transaction of the unit of work in which the delivery is first recorded in the inbox: when the record
/// already exists, the handler has processed the message and is skipped, so a message delivered twice has its effect once. A command the handler sends
/// joins that transaction (<see cref="SqlUnitOfWork.ExecuteConsumerTransactionAsync"/>), so its effect and the inbox record commit together.
/// </summary>
/// <remarks>
/// SUPUESTO (rolling deployments): a worker delivers a message to the consumers IT registers, and the dispatcher then marks the message processed. A
/// consumer that a newer version adds to an event that already exists therefore misses every message that an older worker processes while both run.
/// Such a change is deployed without overlap of workers (the older ones stop before the newer ones start; the messages wait in the outbox meanwhile), or
/// the newer version publishes a new version of the event (<c>…V2</c>) that only it consumes. A new event type needs neither: an older worker retries
/// a type it does not know (below). The first consumer of an event declared without consumer (ADR-IMP-008) is a consumer added to an existing event: an
/// older worker marks its messages processed.
/// </remarks>
internal sealed class InProcessIntegrationEventTransport(IServiceScopeFactory scopes, IntegrationEventRegistry registry, TimeProvider timeProvider)
    : IIntegrationEventTransport
{
    private static readonly MethodInfo InvokeMethod =
        typeof(InProcessIntegrationEventTransport).GetMethod(nameof(InvokeAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ConcurrentDictionary<Type, Func<object, object, IntegrationEventContext, CancellationToken, Task>> Invokers = new();

    public async Task DeliverAsync(OutboxEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        // SUPUESTO: a type the worker does not know is retried, not dropped: during a rolling deployment an older worker can read the event of a newer
        // version, and the newer worker must still receive it. After the maximum attempts it becomes poison and raises the alert.
        if (!registry.TryResolve(envelope.Type, out var eventType))
        {
            throw new UnknownIntegrationEventException();
        }

        // ADR-IMP-008: a type the worker knows without a handler was declared without consumer: a module of this version publishes it and none consumes it
        // yet. Nothing is delivered, so the dispatcher marks the message processed: no scope, no transaction, no record in the inbox, no payload to read.
        var handlerTypes = registry.HandlersOf(eventType);
        if (handlerTypes.Count == 0)
        {
            return;
        }

        var integrationEvent = JsonSerializer.Deserialize(envelope.PayloadJson, eventType, IntegrationEventRegistry.JsonOptions)
            ?? throw new JsonException("The payload of the integration event is null.");
        var context = new IntegrationEventContext(envelope.MessageId, envelope.TenantId, envelope.OccurredAt);
        var invoke = Invokers.GetOrAdd(eventType, static type => InvokeMethod.MakeGenericMethod(type)
            .CreateDelegate<Func<object, object, IntegrationEventContext, CancellationToken, Task>>());

        foreach (var handlerType in handlerTypes)
        {
            await using var scope = scopes.CreateAsyncScope();
            using var tenantScope = TenantScope.Begin(envelope.TenantId);
            var unitOfWork = scope.ServiceProvider.GetRequiredService<SqlUnitOfWork>();
            var connection = scope.ServiceProvider.GetRequiredService<UnitOfWorkConnection>();
            var handler = scope.ServiceProvider.GetRequiredService(handlerType);
            var handlerName = handlerType.FullName ?? handlerType.Name;

            var result = await unitOfWork.ExecuteConsumerTransactionAsync(
                async token =>
                {
                    var transaction = connection.CurrentTransaction ?? throw new InvalidOperationException("No transaction is in progress.");
                    if (await InboxReader.TryRecordAsync(connection.Connection, transaction, envelope.MessageId, handlerName, timeProvider.GetUtcNow().UtcDateTime, token).ConfigureAwait(false))
                    {
                        await invoke(handler, integrationEvent, context, token).ConfigureAwait(false);
                    }

                    return Result.Success(true);
                },
                cancellationToken).ConfigureAwait(false);

            if (result.IsFailure)
            {
                throw new InvalidOperationException("The transaction of an integration event handler did not commit.");
            }
        }
    }

    private static Task InvokeAsync<TEvent>(object handler, object integrationEvent, IntegrationEventContext context, CancellationToken cancellationToken)
        where TEvent : class =>
        ((IIntegrationEventConsumer<TEvent>)handler).HandleAsync((TEvent)integrationEvent, context, cancellationToken);
}

/// <summary>The message names an integration event that this worker does not know: no handler consumes it and no module declared it without consumer.</summary>
public sealed class UnknownIntegrationEventException : Exception
{
    /// <summary>Creates the exception (the message carries no data of the event).</summary>
    public UnknownIntegrationEventException()
        : base("The outbox message names an integration event that this worker does not know: no handler consumes it and no module declared it without consumer.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public UnknownIntegrationEventException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and an inner exception.</summary>
    public UnknownIntegrationEventException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
