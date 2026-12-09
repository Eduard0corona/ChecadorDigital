using System.Text.Json;

namespace Jornada.Infrastructure.Outbox;

/// <summary>
/// The integration events the worker knows: those it consumes, with the handlers subscribed to each one (<c>AddIntegrationEventConsumer</c>), and those a
/// module publishes that no module of this version consumes yet (<c>AddIntegrationEventWithoutConsumer</c>, ADR-IMP-008). The name of an event on the wire
/// is the name of its record (<c>PunchRecordedV1</c>): two records with the same name in different modules fail at startup.
/// </summary>
public sealed class IntegrationEventRegistry
{
    private readonly Dictionary<string, Type> _events = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, List<Type>> _handlers = [];
    private readonly HashSet<Type> _withoutConsumer = [];

    /// <summary>
    /// The serialization of the payloads: web defaults (camelCase); the strongly typed ids carry their own converter, and the days and instants that the
    /// architecture rule 7 lets an event carry go as ISO 8601 text.
    /// </summary>
    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new LocalDateJsonConverter(), new InstantJsonConverter() },
    };

    /// <summary>The wire name of an event type.</summary>
    internal static string NameOf(Type eventType) => eventType.Name;

    /// <summary>Subscribes a handler type to an event type.</summary>
    /// <exception cref="InvalidOperationException">Another event type already has the same wire name.</exception>
    internal void Register(Type eventType, Type handlerType)
    {
        Know(eventType);
        if (!_handlers.TryGetValue(eventType, out var handlers))
        {
            handlers = [];
            _handlers[eventType] = handlers;
        }

        if (!handlers.Contains(handlerType))
        {
            handlers.Add(handlerType);
        }
    }

    /// <summary>
    /// Declares an event type that a module publishes and no module of this version consumes yet (ADR-IMP-008): the worker knows it, so its messages are
    /// marked processed instead of being retried as the event of a newer version.
    /// </summary>
    /// <exception cref="InvalidOperationException">Another event type already has the same wire name.</exception>
    internal void DeclareWithoutConsumer(Type eventType)
    {
        Know(eventType);
        _withoutConsumer.Add(eventType);
    }

    /// <summary>The event type of a wire name, when the worker knows it: a handler consumes it, or it was declared without consumer.</summary>
    internal bool TryResolve(string name, out Type eventType) => _events.TryGetValue(name, out eventType!);

    /// <summary>The handlers subscribed to an event type.</summary>
    internal IReadOnlyList<Type> HandlersOf(Type eventType) => _handlers.TryGetValue(eventType, out var handlers) ? handlers : [];

    /// <summary>The event types declared without consumer, in no particular order.</summary>
    internal IReadOnlyCollection<Type> DeclaredWithoutConsumer => _withoutConsumer;

    private void Know(Type eventType)
    {
        var name = NameOf(eventType);
        if (_events.TryGetValue(name, out var existing) && existing != eventType)
        {
            throw new InvalidOperationException(
                $"Two integration events share the wire name {name} ({existing.FullName} and {eventType.FullName}): the outbox stores the name of the record, so it must be unique.");
        }

        _events[name] = eventType;
    }
}
