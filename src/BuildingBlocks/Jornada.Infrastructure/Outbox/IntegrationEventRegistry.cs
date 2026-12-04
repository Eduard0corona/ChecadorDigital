using System.Text.Json;

namespace Jornada.Infrastructure.Outbox;

/// <summary>
/// The integration events the worker consumes and the handlers subscribed to each one (filled by <c>AddIntegrationEventConsumer</c>). The name of an event
/// on the wire is the name of its record (<c>PunchRecordedV1</c>): two records with the same name in different modules fail at startup.
/// </summary>
public sealed class IntegrationEventRegistry
{
    private readonly Dictionary<string, Type> _events = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, List<Type>> _handlers = [];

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
        var name = NameOf(eventType);
        if (_events.TryGetValue(name, out var existing) && existing != eventType)
        {
            throw new InvalidOperationException(
                $"Two integration events share the wire name {name} ({existing.FullName} and {eventType.FullName}): the outbox stores the name of the record, so it must be unique.");
        }

        _events[name] = eventType;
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

    /// <summary>The event type of a wire name, when a handler consumes it.</summary>
    internal bool TryResolve(string name, out Type eventType) => _events.TryGetValue(name, out eventType!);

    /// <summary>The handlers subscribed to an event type.</summary>
    internal IReadOnlyList<Type> HandlersOf(Type eventType) => _handlers.TryGetValue(eventType, out var handlers) ? handlers : [];
}
